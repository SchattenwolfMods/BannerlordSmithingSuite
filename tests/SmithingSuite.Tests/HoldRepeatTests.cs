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
