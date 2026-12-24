using System.Collections.Generic;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>Slice 18 (AC1): hold threshold, repeat rate, stop reasons, vanilla release suppression, the confirmation rule, the HOLD line.</summary>
    public class HoldRepeatTests
    {
        private const int Frame = 16;

        /// <summary>A stepper with a finite supply, as in the Slice 16 tests.</summary>
        private sealed class Supply : IBulkStepper
        {
            private readonly BulkStop _whenEmpty;
            private readonly bool _stepProgresses;

            public Supply(int units, BulkStop whenEmpty = BulkStop.Materials, bool stepProgresses = true)
            {
                Units = units;
                _whenEmpty = whenEmpty;
                _stepProgresses = stepProgresses;
            }

            public int Units { get; private set; }

            public int Steps { get; private set; }

            public BulkStop? WhyBlocked()
            {
                return Units > 0 ? (BulkStop?)null : _whenEmpty;
            }

            public bool Step()
            {
                Steps++;
                if (_stepProgresses)
                {
                    Units--;
                }

                return _stepProgresses;
            }
        }

        /// <summary>The caller's side of a tick, as HoldEnterMixin does it, recorded per tick.</summary>
        private sealed class Driver
        {
            public readonly HoldRepeat Repeat = new HoldRepeat();
            public readonly List<long> StepTimes = new List<long>();
            public readonly List<bool> Suppressed = new List<bool>();
            public HoldRun Run;
            public long Now;
            public int Settled;

            public Driver(IBulkStepper stepper)
            {
                Stepper = stepper;
                Tick(false); // arm: the key is seen up once
            }

            public IBulkStepper Stepper { get; }

            public HoldSignal Tick(bool keyDown, bool canStart = true, int frameMs = Frame)
            {
                Now += frameMs;
                HoldSignal signal = Repeat.Tick(Now, keyDown, canStart);
                switch (signal)
                {
                    case HoldSignal.Begin:
                        Run = new HoldRun(HoldAction.Refine, Stepper);
                        Advance();
                        break;
                    case HoldSignal.Step:
                        Advance();
                        break;
                    case HoldSignal.Released:
                        Run?.Release();
                        break;
                    case HoldSignal.Settled:
                        Settled++;
                        break;
                }

                Suppressed.Add(Repeat.SuppressesVanillaConfirm);
                return signal;
            }

            public void Hold(int ms)
            {
                long end = Now + ms;
                while (Now < end)
                {
                    Tick(true);
                }
            }

            private void Advance()
            {
                if (Run.Advance())
                {
                    StepTimes.Add(Now);
                }
                else
                {
                    Repeat.Stop();
                }
            }
        }

        [Fact]
        public void A_press_shorter_than_the_threshold_does_nothing_and_never_suppresses_vanilla()
        {
            var driver = new Driver(new Supply(10));
            driver.Hold(HoldRepeat.ThresholdMs - Frame - 1);
            driver.Tick(false);
            driver.Tick(false);
            driver.Tick(false);

            Assert.Null(driver.Run);
            Assert.Empty(driver.StepTimes);
            Assert.DoesNotContain(true, driver.Suppressed);
            Assert.Equal(HoldPhase.Idle, driver.Repeat.Phase);
        }

        [Fact]
        public void The_first_repeat_comes_when_the_threshold_is_reached()
        {
            var driver = new Driver(new Supply(10));
            driver.Tick(true);
            long pressedAt = driver.Now;
            while (driver.Run == null && driver.Now < pressedAt + 2000)
            {
                driver.Tick(true);
            }

            Assert.Single(driver.StepTimes);
            long firstAfter = driver.StepTimes[0] - pressedAt;
            Assert.InRange(firstAfter, HoldRepeat.ThresholdMs, HoldRepeat.ThresholdMs + Frame);
        }

        [Fact]
        public void Repeats_run_about_three_per_second()
        {
            var driver = new Driver(new Supply(100));
            driver.Hold(HoldRepeat.ThresholdMs + 3000);

            // One at the threshold, then one per 333 ms: 1 + 3000 / 333 = 10 (the frame grid may shift the last one).
            Assert.InRange(driver.StepTimes.Count, 9, 10);
            for (int i = 1; i < driver.StepTimes.Count; i++)
            {
                long gap = driver.StepTimes[i] - driver.StepTimes[i - 1];
                Assert.InRange(gap, HoldRepeat.IntervalMs - Frame, HoldRepeat.IntervalMs + Frame);
            }
        }

        [Fact]
        public void A_lag_spike_gives_one_step_not_a_burst()
        {
            var driver = new Driver(new Supply(100));
            driver.Hold(HoldRepeat.ThresholdMs + Frame);
            int before = driver.StepTimes.Count;

            driver.Tick(true, frameMs: 2000);
            Assert.Equal(before + 1, driver.StepTimes.Count);
            driver.Tick(true);
            Assert.Equal(before + 1, driver.StepTimes.Count);

            driver.Hold(HoldRepeat.IntervalMs);
            Assert.Equal(before + 2, driver.StepTimes.Count);
        }

        [Fact]
        public void Releasing_stops_the_run_with_release_and_suppresses_vanilla_for_the_settle_ticks()
        {
            var driver = new Driver(new Supply(100));
            driver.Hold(HoldRepeat.ThresholdMs + 1000);
            int steps = driver.StepTimes.Count;
            Assert.True(driver.Repeat.SuppressesVanillaConfirm);

            Assert.Equal(HoldSignal.Released, driver.Tick(false));
            Assert.Equal(BulkStop.Release, driver.Run.Stop);
            Assert.Equal(steps, driver.Run.Done);

            // Suppressed on the release tick and on the following ones until Settled, then vanilla again.
            Assert.True(driver.Repeat.SuppressesVanillaConfirm);
            HoldSignal signal = HoldSignal.None;
            int ticks = 0;
            while (signal != HoldSignal.Settled && ticks < 10)
            {
                signal = driver.Tick(false);
                ticks++;
            }

            Assert.Equal(HoldRepeat.SettleTicks, ticks);
            Assert.False(driver.Repeat.SuppressesVanillaConfirm);
            Assert.Equal(steps, driver.StepTimes.Count);
        }

        [Fact]
        public void A_blocked_step_ends_the_run_with_its_reason_and_no_more_steps_while_held()
        {
            var driver = new Driver(new Supply(3, BulkStop.Stamina));
            driver.Hold(HoldRepeat.ThresholdMs + 3000);

            Assert.Equal(3, driver.Run.Done);
            Assert.Equal(BulkStop.Stamina, driver.Run.Stop);
            Assert.Equal(HoldPhase.Stopped, driver.Repeat.Phase);
            Assert.True(driver.Repeat.SuppressesVanillaConfirm);

            // The release keeps the first reason.
            driver.Tick(false);
            Assert.Equal(BulkStop.Stamina, driver.Run.Stop);
            Assert.Equal(3, driver.StepTimes.Count);
        }

        [Theory]
        [InlineData(BulkStop.Materials)]
        [InlineData(BulkStop.Reserve)]
        [InlineData(BulkStop.Items)]
        [InlineData(BulkStop.Order)]
        [InlineData(BulkStop.Blocked)]
        public void Every_stepper_reason_ends_the_run(BulkStop reason)
        {
            var run = new HoldRun(HoldAction.Craft, new Supply(2, reason));
            Assert.True(run.Advance());
            Assert.True(run.Advance());
            Assert.False(run.Advance());
            Assert.Equal(reason, run.Stop);
            Assert.Equal(2, run.Done);
            Assert.False(run.Advance());
        }

        [Fact]
        public void A_step_that_changes_nothing_ends_the_run_as_noprogress()
        {
            var stepper = new Supply(5, stepProgresses: false);
            var run = new HoldRun(HoldAction.Smelt, stepper);
            Assert.False(run.Advance());
            Assert.Equal(BulkStop.NoProgress, run.Stop);
            Assert.Equal(0, run.Done);
            Assert.Equal(1, stepper.Steps);
        }

        [Fact]
        public void The_ceiling_ends_a_run_that_never_blocks()
        {
            var run = new HoldRun(HoldAction.Refine, new Supply(int.MaxValue), ceiling: 4);
            int done = 0;
            while (run.Advance())
            {
                done++;
            }

            Assert.Equal(4, done);
            Assert.Equal(BulkStop.Cap, run.Stop);
        }

        [Fact]
        public void Fail_keeps_the_count_and_marks_error_only_when_still_running()
        {
            var run = new HoldRun(HoldAction.Refine, new Supply(5));
            run.Advance();
            run.Fail();
            Assert.Equal(BulkStop.Error, run.Stop);
            Assert.Equal(1, run.Done);

            var released = new HoldRun(HoldAction.Refine, new Supply(5));
            released.Release();
            released.Fail();
            Assert.Equal(BulkStop.Release, released.Stop);
        }

        [Fact]
        public void When_a_hold_cannot_start_the_key_stays_with_vanilla()
        {
            var driver = new Driver(new Supply(10));
            for (int i = 0; i < 60; i++)
            {
                driver.Tick(true, canStart: false);
            }

            Assert.Equal(HoldPhase.Ignored, driver.Repeat.Phase);
            Assert.Null(driver.Run);
            driver.Tick(false);
            Assert.DoesNotContain(true, driver.Suppressed);
            Assert.Equal(HoldPhase.Idle, driver.Repeat.Phase);
        }

        [Fact]
        public void A_key_already_held_at_attach_is_ignored_until_it_is_seen_up()
        {
            var repeat = new HoldRepeat();
            long now = 0;
            for (int i = 0; i < 100; i++)
            {
                now += Frame;
                Assert.Equal(HoldSignal.None, repeat.Tick(now, true, true));
            }

            Assert.Equal(HoldPhase.Unarmed, repeat.Phase);
            Assert.False(repeat.SuppressesVanillaConfirm);
            repeat.Tick(now += Frame, false, true);
            Assert.Equal(HoldPhase.Idle, repeat.Phase);
        }

        [Fact]
        public void A_new_press_during_the_settle_window_must_be_seen_up_before_it_counts()
        {
            var driver = new Driver(new Supply(100));
            driver.Hold(HoldRepeat.ThresholdMs + 100);
            driver.Tick(false);
            for (int i = 0; i < HoldRepeat.SettleTicks; i++)
            {
                driver.Tick(true);
            }

            Assert.Equal(HoldPhase.Unarmed, driver.Repeat.Phase);
            int steps = driver.StepTimes.Count;
            driver.Hold(2000);
            Assert.Equal(steps, driver.StepTimes.Count);
        }

        [Fact]
        public void Stop_also_serves_a_question_the_hold_ends_without_steps_and_vanilla_stays_suppressed_until_settled()
        {
            var repeat = new HoldRepeat();
            long now = 0;
            repeat.Tick(now += Frame, false, true);
            HoldSignal signal = HoldSignal.None;
            while (signal != HoldSignal.Begin)
            {
                signal = repeat.Tick(now += Frame, true, true);
            }

            // The caller asks instead of stepping.
            repeat.Stop();
            Assert.Equal(HoldSignal.None, repeat.Tick(now += 1000, true, true));
            Assert.True(repeat.SuppressesVanillaConfirm);
            Assert.Equal(HoldSignal.Released, repeat.Tick(now += Frame, false, true));
            Assert.Equal(HoldSignal.None, repeat.Tick(now += Frame, false, true));
            Assert.Equal(HoldSignal.Settled, repeat.Tick(now += Frame, false, true));
            Assert.False(repeat.SuppressesVanillaConfirm);
        }

        [Theory]
        [InlineData(HoldAction.Craft, true)]
        [InlineData(HoldAction.Smelt, false)]
        [InlineData(HoldAction.Refine, false)]
        public void Only_forging_repeats_while_Enter_is_held(HoldAction action, bool repeats)
        {
            Assert.Equal(repeats, HoldPolicy.MayRepeat(action));
        }

        [Fact]
        public void Reset_returns_to_unarmed()
        {
            var driver = new Driver(new Supply(10));
            driver.Hold(HoldRepeat.ThresholdMs + 100);
            driver.Repeat.Reset();
            Assert.Equal(HoldPhase.Unarmed, driver.Repeat.Phase);
            Assert.False(driver.Repeat.SuppressesVanillaConfirm);
        }

        [Fact]
        public void Crafting_asks_once_per_session_smelting_follows_the_slice16_flag_refining_never_asks()
        {
            bool craftConfirmed = false;
            Assert.True(HoldPolicy.NeedsConfirmation(HoldAction.Craft, false, craftConfirmed));

            // "No" leaves the flag unset: the next hold asks again.
            Assert.True(HoldPolicy.NeedsConfirmation(HoldAction.Craft, false, craftConfirmed));

            // "Yes" arms it for the rest of the session.
            craftConfirmed = true;
            Assert.False(HoldPolicy.NeedsConfirmation(HoldAction.Craft, false, craftConfirmed));
            Assert.False(HoldPolicy.NeedsConfirmation(HoldAction.Craft, false, craftConfirmed));

            // The craft flag does not answer the smelt question and vice versa.
            Assert.True(HoldPolicy.NeedsConfirmation(HoldAction.Smelt, false, true));
            Assert.False(HoldPolicy.NeedsConfirmation(HoldAction.Smelt, true, false));
            Assert.True(HoldPolicy.NeedsConfirmation(HoldAction.Craft, true, false));

            Assert.False(HoldPolicy.NeedsConfirmation(HoldAction.Refine, false, false));
        }

        /// <summary>
        /// Like the Slice 16 steppers: blocked as "materials" while the main-action flag is false. The caller forces the flag
        /// false after every tick (release suppression), only vanilla's refresh sets it back.
        /// </summary>
        private sealed class FlagReadingStepper : IBulkStepper
        {
            public bool MainActionEnabled = true;
            public int Units = 10;

            public BulkStop? WhyBlocked()
            {
                return Units <= 0 ? BulkStop.Materials : MainActionEnabled ? (BulkStop?)null : BulkStop.Materials;
            }

            public bool Step()
            {
                Units--;
                return true;
            }
        }

        private static int RunWithSuppression(FlagReadingStepper stepper, HoldRun run, int ticks)
        {
            for (int i = 0; i < ticks && !run.IsOver; i++)
            {
                run.Advance();
                stepper.MainActionEnabled = false; // the suppression at the end of the tick
            }

            return run.Done;
        }

        [Fact]
        public void Without_a_refresh_before_the_check_the_suppression_blocks_every_step_after_the_first()
        {
            // Fail-before mirror of rig SMHOLD 20261221-182943-c5d9: smelt/refine done=1 stop=materials.
            var stepper = new FlagReadingStepper();
            var run = new HoldRun(HoldAction.Smelt, stepper);
            Assert.Equal(1, RunWithSuppression(stepper, run, 5));
            Assert.Equal(BulkStop.Materials, run.Stop);
        }

        [Fact]
        public void The_refresh_before_each_check_restores_the_real_state_so_the_suppression_never_decides()
        {
            var stepper = new FlagReadingStepper();
            int refreshes = 0;
            var run = new HoldRun(HoldAction.Refine, stepper, beforeCheck: () =>
            {
                refreshes++;
                stepper.MainActionEnabled = true; // vanilla's UpdateAll recomputes the real state
            });

            Assert.Equal(5, RunWithSuppression(stepper, run, 5));
            Assert.False(run.IsOver);
            Assert.Equal(5, refreshes);

            // The real reason still ends it: the stock runs out.
            RunWithSuppression(stepper, run, 20);
            Assert.Equal(10, run.Done);
            Assert.Equal(BulkStop.Materials, run.Stop);
        }

        [Theory]
        [InlineData(true, false, false, false, true)]
        [InlineData(false, false, false, false, false)]
        [InlineData(true, true, false, false, false)]
        [InlineData(true, false, true, false, false)]
        [InlineData(true, false, false, true, false)]
        public void A_question_is_shown_only_after_the_suppression_with_the_physical_key_up_and_no_other_inquiry(
            bool pending, bool suppressing, bool rawKeyDown, bool inquiryOpen, bool expected)
        {
            Assert.Equal(expected, HoldPolicy.MayAsk(pending, suppressing, rawKeyDown, inquiryOpen));
        }

        [Fact]
        public void A_quick_second_press_in_the_settle_window_keeps_the_question_pending_until_the_key_is_up()
        {
            var repeat = new HoldRepeat();
            long now = 0;
            repeat.Tick(now += Frame, false, true);
            while (repeat.Tick(now += Frame, true, true) != HoldSignal.Begin)
            {
            }

            repeat.Stop(); // the hold asks instead of running
            repeat.Tick(now += Frame, false, true); // released
            bool asked = false;
            for (int i = 0; i < 10; i++)
            {
                bool rawDown = i < 6; // pressed again at once, held through the settle window and beyond
                repeat.Tick(now += Frame, rawDown, true);
                if (HoldPolicy.MayAsk(true, repeat.SuppressesVanillaConfirm, rawDown, false))
                {
                    asked = true;
                    Assert.False(rawDown);
                    break;
                }
            }

            Assert.True(asked);
        }

        [Theory]
        [InlineData(HoldAction.Craft, HoldAction.Craft, 0, true)]
        [InlineData(HoldAction.Craft, HoldAction.Craft, HoldPolicy.QuestionTimeoutMs, true)]
        [InlineData(HoldAction.Craft, HoldAction.Craft, HoldPolicy.QuestionTimeoutMs + 1, false)]
        [InlineData(HoldAction.Craft, HoldAction.Smelt, 100, false)]
        [InlineData(HoldAction.Smelt, HoldAction.Refine, 100, false)]
        [InlineData(HoldAction.Smelt, HoldAction.Smelt, 2000, true)]
        public void A_pending_question_is_dropped_when_the_tab_changed_or_it_waited_too_long(
            HoldAction raisedFor, HoldAction currentTab, long waitedMs, bool expected)
        {
            Assert.Equal(expected, HoldPolicy.KeepQuestion(raisedFor, currentTab, 5000, 5000 + waitedMs));
        }

        [Theory]
        [InlineData(false, true, true, false)]
        [InlineData(true, true, true, true)]
        [InlineData(true, false, true, false)]
        [InlineData(true, true, false, false)]
        public void The_key_counts_only_with_the_toggle_on_the_key_down_and_the_screen_ready(bool toggle, bool down, bool ready, bool expected)
        {
            Assert.Equal(expected, HoldPolicy.KeyCounts(toggle, () => down, () => ready));
        }

        [Fact]
        public void With_the_toggle_off_neither_the_key_nor_the_screen_is_read()
        {
            int keyReads = 0;
            int screenReads = 0;
            Assert.False(HoldPolicy.KeyCounts(false, () => { keyReads++; return true; }, () => { screenReads++; return true; }));
            Assert.Equal(0, keyReads);
            Assert.Equal(0, screenReads);
        }

        [Fact]
        public void With_the_toggle_off_a_long_hold_never_arms_never_suppresses_and_never_asks()
        {
            // AC3: the physical key is held for 3 s; the controller feeds the timing only what KeyCounts lets through.
            var driver = new Driver(new Supply(100));
            for (int i = 0; i < 3000 / Frame; i++)
            {
                bool keyDown = HoldPolicy.KeyCounts(false, () => true, () => true);
                driver.Tick(keyDown);
                Assert.Equal(HoldPhase.Idle, driver.Repeat.Phase);
                Assert.False(HoldPolicy.MayAsk(false, driver.Repeat.SuppressesVanillaConfirm, true, false));
            }

            // The release: still nothing of the mod's; vanilla's release action is the one action.
            driver.Tick(HoldPolicy.KeyCounts(false, () => false, () => true));
            Assert.Null(driver.Run);
            Assert.Empty(driver.StepTimes);
            Assert.DoesNotContain(true, driver.Suppressed);
            Assert.Equal(0, driver.Settled);
        }

        [Fact]
        public void Hold_stop_codes_are_lower_case()
        {
            Assert.Equal("release", BulkRepeat.StopCode(BulkStop.Release));
            Assert.Equal("order", BulkRepeat.StopCode(BulkStop.Order));
            Assert.Equal("blocked", BulkRepeat.StopCode(BulkStop.Blocked));
            Assert.Equal("noprogress", BulkRepeat.StopCode(BulkStop.NoProgress));
        }

        [Fact]
        public void Hold_proof_line_has_action_subject_done_stop_and_stamina()
        {
            Assert.Equal(
                "[08:00:00.000] [PROOF] HOLD action=craft design=\"Crafted Sword\" done=3 stop=materials stamina=90->45",
                ProofFormat.Hold("08:00:00.000", HoldAction.Craft, "Crafted Sword", 3, BulkStop.Materials, 90, 45));
            Assert.Equal(
                "[08:00:00.000] [PROOF] HOLD action=smelt item=Falchion done=4 stop=release stamina=100->60",
                ProofFormat.Hold("08:00:00.000", HoldAction.Smelt, "Falchion", 4, BulkStop.Release, 100, 60));
            Assert.Equal(
                "[08:00:00.000] [PROOF] HOLD action=refine recipe=\"Wood 2 -> Charcoal 3\" done=0 stop=reserve stamina=50->50",
                ProofFormat.Hold("08:00:00.000", HoldAction.Refine, "Wood 2 -> Charcoal 3", 0, BulkStop.Reserve, 50, 50));
        }

        [Fact]
        public void Confirm_key_override_wins_over_the_source_and_null_reads_up()
        {
            IConfirmKey sourceBefore = ConfirmKey.Source;
            IConfirmKey overrideBefore = ConfirmKey.Override;
            try
            {
                ConfirmKey.Source = null;
                ConfirmKey.Override = null;
                Assert.False(ConfirmKey.IsDown());

                ConfirmKey.Source = new SimulatedConfirmKey { IsDown = true };
                Assert.True(ConfirmKey.IsDown());

                var simulated = new SimulatedConfirmKey();
                ConfirmKey.Override = simulated;
                Assert.False(ConfirmKey.IsDown());
                simulated.IsDown = true;
                Assert.True(ConfirmKey.IsDown());
            }
            finally
            {
                ConfirmKey.Source = sourceBefore;
                ConfirmKey.Override = overrideBefore;
            }
        }
    }
}
