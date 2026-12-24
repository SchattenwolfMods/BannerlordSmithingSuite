using System;

namespace SmithingSuite.Logic
{
    /// <summary>The main action a hold run repeats (Slice 18, D1): the tab the smithing screen shows.</summary>
    public enum HoldAction
    {
        Smelt,
        Refine,
        Craft
    }

    /// <summary>Where the hold of the confirm key stands (<see cref="HoldRepeat"/>).</summary>
    public enum HoldPhase
    {
        /// <summary>The key has not been seen up since attach (or since the last settle); a held key is ignored.</summary>
        Unarmed,
        Idle,
        /// <summary>Down for less than the threshold: still a plain press that vanilla handles on release.</summary>
        Pressed,
        /// <summary>Held past the threshold while a hold could not start (popup, wrong state): vanilla keeps the key.</summary>
        Ignored,
        Running,
        /// <summary>The caller ended the run (or asked a question) while the key is still held.</summary>
        Stopped,
        /// <summary>The key was released after a hold; vanilla's release action stays suppressed for a few ticks.</summary>
        Settling
    }

    /// <summary>What the caller has to do on this tick.</summary>
    public enum HoldSignal
    {
        None,
        /// <summary>The threshold was reached: start the run (or ask) and do its first step now.</summary>
        Begin,
        /// <summary>The next repeat is due.</summary>
        Step,
        /// <summary>The key went up after a hold: end the run if it is still going.</summary>
        Released,
        /// <summary>The suppression window after the release is over: restore the vanilla state, show a pending question.</summary>
        Settled
    }

    /// <summary>
    /// The timing of "hold Enter to repeat" (Slice 18, D1/D2), engine-free: the caller feeds the time and the key state once
    /// per tick and acts on the returned <see cref="HoldSignal"/>.
    ///
    /// A press shorter than <see cref="ThresholdMs"/> never produces a signal, so vanilla's release action stays the only
    /// action. A hold produces <see cref="HoldSignal.Begin"/> at the threshold and then <see cref="HoldSignal.Step"/> every
    /// <see cref="IntervalMs"/>, at most one per tick (no burst after a lag spike). From the threshold until
    /// <see cref="SettleTicks"/> ticks after the release, <see cref="SuppressesVanillaConfirm"/> is true: the caller keeps
    /// vanilla's release action from adding one more, unchecked action.
    /// </summary>
    public sealed class HoldRepeat
    {
        /// <summary>How long the key must be held before the first repeat.</summary>
        public const int ThresholdMs = 400;

        /// <summary>Time between repeats: about 3 per second.</summary>
        public const int IntervalMs = 333;

        /// <summary>
        /// Ticks the suppression lasts after the release. Vanilla reads the release in its own screen tick, which may run
        /// before or after the mod's tick in the same frame; two ticks cover both orders with one frame to spare.
        /// </summary>
        public const int SettleTicks = 2;

        private long _pressedAt;
        private long _nextStepAt;
        private int _settleLeft;

        public HoldPhase Phase { get; private set; } = HoldPhase.Unarmed;

        /// <summary>True while vanilla's release action must not run (a hold is or was just active).</summary>
        public bool SuppressesVanillaConfirm =>
            Phase == HoldPhase.Running || Phase == HoldPhase.Stopped || Phase == HoldPhase.Settling;

        /// <summary>True while the next tick may cross the threshold, i.e. the only time the caller must say whether a hold can start.</summary>
        public bool IsPressed => Phase == HoldPhase.Pressed;

        /// <summary>
        /// One tick. <paramref name="canStart"/> is only read when the threshold is crossed: false leaves the key to vanilla
        /// until it is released.
        /// </summary>
        public HoldSignal Tick(long nowMs, bool keyDown, bool canStart)
        {
            switch (Phase)
            {
                case HoldPhase.Unarmed:
                    if (!keyDown)
                    {
                        Phase = HoldPhase.Idle;
                    }

                    return HoldSignal.None;

                case HoldPhase.Idle:
                    if (keyDown)
                    {
                        Phase = HoldPhase.Pressed;
                        _pressedAt = nowMs;
                    }

                    return HoldSignal.None;

                case HoldPhase.Pressed:
                    if (!keyDown)
                    {
                        // A short press: vanilla's release action does the one action.
                        Phase = HoldPhase.Idle;
                        return HoldSignal.None;
                    }

                    if (nowMs - _pressedAt < ThresholdMs)
                    {
                        return HoldSignal.None;
                    }

                    if (!canStart)
                    {
                        Phase = HoldPhase.Ignored;
                        return HoldSignal.None;
                    }

                    Phase = HoldPhase.Running;
                    _nextStepAt = nowMs + IntervalMs;
                    return HoldSignal.Begin;

                case HoldPhase.Ignored:
                    if (!keyDown)
                    {
                        Phase = HoldPhase.Idle;
                    }

                    return HoldSignal.None;

                case HoldPhase.Running:
                    if (!keyDown)
                    {
                        return Release();
                    }

                    if (nowMs < _nextStepAt)
                    {
                        return HoldSignal.None;
                    }

                    _nextStepAt += IntervalMs;
                    if (_nextStepAt <= nowMs)
                    {
                        // A lag spike: one step now and the next a full interval later, never a burst.
                        _nextStepAt = nowMs + IntervalMs;
                    }

                    return HoldSignal.Step;

                case HoldPhase.Stopped:
                    return keyDown ? HoldSignal.None : Release();

                case HoldPhase.Settling:
                    _settleLeft--;
                    if (_settleLeft > 0)
                    {
                        return HoldSignal.None;
                    }

                    // Pressed again already: it must be seen up first, so a new hold starts from a fresh press.
                    Phase = keyDown ? HoldPhase.Unarmed : HoldPhase.Idle;
                    return HoldSignal.Settled;

                default:
                    throw new InvalidOperationException("unknown phase " + Phase);
            }
        }

        /// <summary>The run ended (or a question replaces it) while the key is held: no more steps, still suppressed until the release.</summary>
        public void Stop()
        {
            if (Phase == HoldPhase.Running)
            {
                Phase = HoldPhase.Stopped;
            }
        }

        /// <summary>Back to the start state (screen gone, feature switched off); a held key must be seen up again.</summary>
        public void Reset()
        {
            Phase = HoldPhase.Unarmed;
        }

        private HoldSignal Release()
        {
            Phase = HoldPhase.Settling;
            _settleLeft = SettleTicks;
            return HoldSignal.Released;
        }
    }

    /// <summary>
    /// One hold run (Slice 18, D3/D6): every step is checked first through the Slice 16 <see cref="IBulkStepper"/>, the first
    /// impossible step ends it, and the release ends it if nothing else did.
    ///
    /// <c>beforeCheck</c> runs before every check. The caller keeps vanilla's main-action state forced off between steps
    /// (release suppression, D2) and the Slice 16 steppers read that state, so the caller must restore the real state here
    /// first; otherwise every step after the first would see "not possible".
    /// </summary>
    public sealed class HoldRun
    {
        private readonly IBulkStepper _stepper;
        private readonly int _ceiling;
        private readonly System.Action _beforeCheck;

        public HoldRun(HoldAction action, IBulkStepper stepper, int ceiling = BulkRepeat.CtrlCeiling, System.Action beforeCheck = null)
        {
            _stepper = stepper ?? throw new ArgumentNullException(nameof(stepper));
            _ceiling = ceiling;
            _beforeCheck = beforeCheck;
            Action = action;
        }

        public HoldAction Action { get; }

        public int Done { get; private set; }

        /// <summary>Null while the run may continue.</summary>
        public BulkStop? Stop { get; private set; }

        public bool IsOver => Stop.HasValue;

        /// <summary>One repeat: true when it ran; false when the run is over (see <see cref="Stop"/>).</summary>
        public bool Advance()
        {
            if (IsOver)
            {
                return false;
            }

            if (Done >= _ceiling)
            {
                Stop = BulkStop.Cap;
                return false;
            }

            _beforeCheck?.Invoke();
            BulkStop? blocked = _stepper.WhyBlocked();
            if (blocked.HasValue)
            {
                Stop = blocked.Value;
                return false;
            }

            if (!_stepper.Step())
            {
                Stop = BulkStop.NoProgress;
                return false;
            }

            Done++;
            return true;
        }

        /// <summary>The key went up: the run ends with <see cref="BulkStop.Release"/> unless it had already stopped.</summary>
        public void Release()
        {
            End(BulkStop.Release);
        }

        /// <summary>An exception ended the run; <see cref="Done"/> keeps what happened until then.</summary>
        public void Fail()
        {
            End(BulkStop.Error);
        }

        /// <summary>Ends the run from outside (tab changed, screen closed) unless it had already stopped; the first reason wins.</summary>
        public void End(BulkStop reason)
        {
            if (!IsOver)
            {
                Stop = reason;
            }
        }
    }

    /// <summary>The fixed rules of a hold run that are not about time (Slice 18, D5/D10).</summary>
    /// <summary>What the crafting screen showed when a hold run began.</summary>
    public readonly struct HoldContext
    {
        private readonly object _smith;
        private readonly bool _orderMode;
        private readonly object _recipe;
        private readonly bool _popupOpen;

        public HoldContext(object smith, bool orderMode, object recipe, bool popupOpen)
        {
            _smith = smith;
            _orderMode = orderMode;
            _recipe = recipe;
            _popupOpen = popupOpen;
        }

        /// <summary>
        /// Whether the run has to end because the screen shows <paramref name="now"/>: a popup opened, or the smith, the
        /// order mode or the refine recipe changed. A cleared recipe is not a change: vanilla clears it when the materials
        /// run out, and the stepper reports that as such.
        /// </summary>
        public bool EndsHold(HoldContext now)
        {
            return now._popupOpen
                || now._smith == null || !ReferenceEquals(now._smith, _smith)
                || now._orderMode != _orderMode
                || (now._recipe != null && !ReferenceEquals(now._recipe, _recipe));
        }
    }

    public static class HoldPolicy
    {
        /// <summary>Holding Enter repeats forging only; smelting and refining stay one click (Shift / Ctrl for several).</summary>
        public static bool MayRepeat(HoldAction action) => action == HoldAction.Craft;

        /// <summary>
        /// Whether a hold of <paramref name="action"/> must ask first: smelting until the Slice 16 smelt confirmation was
        /// given in this session, crafting until the hold-craft confirmation was given; refining never (nothing is destroyed,
        /// nothing is created that needs a name).
        /// </summary>
        public static bool NeedsConfirmation(HoldAction action, bool smeltConfirmed, bool craftConfirmed)
        {
            switch (action)
            {
                case HoldAction.Smelt:
                    return !smeltConfirmed;
                case HoldAction.Craft:
                    return !craftConfirmed;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Whether the confirm key counts as held for the hold timing this tick (D9, AC3): only with the MCM toggle on, the key
        /// down and the crafting screen ready. Evaluated left to right and lazily, so with the toggle off neither the key nor
        /// the screen is read, the timing never leaves Idle, nothing is suppressed and nothing is asked: Enter is vanilla.
        /// </summary>
        public static bool KeyCounts(bool toggleOn, Func<bool> keyDown, Func<bool> screenReady)
        {
            return toggleOn && keyDown() && screenReady();
        }

        /// <summary>
        /// Whether a pending question may be shown now (D5): only after the suppression window and only while the physical
        /// key is up, read without any screen gating. An open inquiry accepts on the Confirm release, so a question shown while
        /// Enter is down would be answered "Yes" by that release.
        /// </summary>
        public static bool MayAsk(bool questionPending, bool suppressingVanilla, bool rawKeyDown, bool inquiryOpen)
        {
            return questionPending && !suppressingVanilla && !rawKeyDown && !inquiryOpen;
        }

        /// <summary>How long a pending question may wait for the key to come up before it is dropped.</summary>
        public const int QuestionTimeoutMs = 3000;

        /// <summary>
        /// Whether a pending question still fits (D5): the tab still shows the action that raised it, and it was raised at most
        /// <see cref="QuestionTimeoutMs"/> ago. Otherwise it is dropped, so a craft question never shows on another tab or
        /// long after the hold.
        /// </summary>
        public static bool KeepQuestion(HoldAction raisedFor, HoldAction currentTab, long raisedAtMs, long nowMs)
        {
            return raisedFor == currentTab && nowMs - raisedAtMs <= QuestionTimeoutMs;
        }

        /// <summary>The proof line's "action=" value.</summary>
        public static string ActionText(HoldAction action)
        {
            return action.ToString().ToLowerInvariant();
        }

        /// <summary>The proof line's key for what was repeated: the item kind, the recipe or the weapon design.</summary>
        public static string SubjectKey(HoldAction action)
        {
            switch (action)
            {
                case HoldAction.Smelt:
                    return "item";
                case HoldAction.Refine:
                    return "recipe";
                default:
                    return "design";
            }
        }
    }
}
