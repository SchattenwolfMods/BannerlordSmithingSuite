using System;

namespace SmithingSuite.Logic
{
    /// <summary>The modifier keys held while the main action button is clicked (Slice 16, D1).</summary>
    public enum BulkModifier
    {
        None,
        Shift,
        Ctrl
    }

    /// <summary>Why a bulk action ended. The proof line carries the lower-case name (<see cref="BulkRepeat.StopCode"/>).</summary>
    public enum BulkStop
    {
        /// <summary>The requested count was reached (Shift: 5; Ctrl: the safety ceiling).</summary>
        Cap,
        Stamina,
        Materials,
        /// <summary>Charcoal would drop below the reserve (Slice 15 seam, D2).</summary>
        Reserve,
        /// <summary>No item of the selected kind is left to smelt (all gone, locked or equipped).</summary>
        Items,
        /// <summary>A step ran but changed nothing; stopping avoids an endless Ctrl loop.</summary>
        NoProgress,
        /// <summary>An exception ended the run; "done" is what had happened until then.</summary>
        Error,
        /// <summary>Hold Enter (Slice 18): the player let go of the key.</summary>
        Release,
        /// <summary>Hold Enter (Slice 18), crafting in order mode: the order was completed, so the design changes.</summary>
        Order,
        /// <summary>
        /// Hold Enter (Slice 18), crafting: vanilla would refuse for another reason (pieces not unlocked, order cannot be
        /// completed, a result popup that cannot be confirmed, the tab changed).
        /// </summary>
        Blocked,
        /// <summary>Hardwood would drop below the Hardwood reserve (Slice 19); the charcoal reserve is <see cref="Reserve"/>.</summary>
        ReserveWood,
        /// <summary>Iron ore would drop below the ore reserve (Slice 20).</summary>
        ReserveOre
    }

    /// <summary>One repeatable vanilla action. The loop asks <see cref="WhyBlocked"/> before every step.</summary>
    public interface IBulkStepper
    {
        /// <summary>Null when one more step is possible, else the reason it is not.</summary>
        BulkStop? WhyBlocked();

        /// <summary>Runs one step through the vanilla path; false when it did not change anything.</summary>
        bool Step();
    }

    public sealed class BulkResult
    {
        public BulkResult(int done, BulkStop stop)
        {
            Done = done;
            Stop = stop;
        }

        public int Done { get; }

        public BulkStop Stop { get; }
    }

    /// <summary>
    /// The repeat count logic of Shift / Ctrl on the smelt and refine button (Slice 16, D1-D2): Shift repeats up to 5 times,
    /// Ctrl as long as the next step is possible, every step is checked before it runs, and the first impossible step ends it.
    /// </summary>
    public static class BulkRepeat
    {
        public const int ShiftCap = 5;

        /// <summary>
        /// Ctrl has no count of its own; this ceiling only keeps a misbehaving stepper (one that always claims
        /// "possible") from running forever. Far above anything a smithy holds (stamina alone limits to a few dozen).
        /// </summary>
        public const int CtrlCeiling = 500;

        /// <summary>Which modifier wins when both are held: Ctrl (it asks for more).</summary>
        public static BulkModifier Resolve(bool shiftDown, bool ctrlDown)
        {
            return ctrlDown ? BulkModifier.Ctrl : shiftDown ? BulkModifier.Shift : BulkModifier.None;
        }

        /// <summary>
        /// Whether an early end is announced on screen: the stops the player did not cause himself (stamina, materials,
        /// reserves). Not the reached count, the released key or the last item gone.
        /// </summary>
        public static bool TellsThePlayer(BulkStop stop)
        {
            return stop == BulkStop.Stamina || stop == BulkStop.Materials
                || stop == BulkStop.Reserve || stop == BulkStop.ReserveWood || stop == BulkStop.ReserveOre;
        }

        /// <summary>The most steps the modifier may run; a plain click is one step.</summary>
        public static int Cap(BulkModifier modifier)
        {
            switch (modifier)
            {
                case BulkModifier.Shift:
                    return ShiftCap;
                case BulkModifier.Ctrl:
                    return CtrlCeiling;
                default:
                    return 1;
            }
        }

        public static BulkResult Run(BulkModifier modifier, IBulkStepper stepper)
        {
            if (stepper == null)
            {
                throw new ArgumentNullException(nameof(stepper));
            }

            int cap = Cap(modifier);
            int done = 0;
            while (done < cap)
            {
                BulkStop? blocked = stepper.WhyBlocked();
                if (blocked.HasValue)
                {
                    return new BulkResult(done, blocked.Value);
                }

                if (!stepper.Step())
                {
                    return new BulkResult(done, BulkStop.NoProgress);
                }

                done++;
            }

            return new BulkResult(done, BulkStop.Cap);
        }

        /// <summary>The proof line's "asked=" value: the count for Shift, "all" for Ctrl, "1" for a plain click.</summary>
        public static string AskedText(BulkModifier modifier)
        {
            return modifier == BulkModifier.Ctrl ? "all" : Cap(modifier).ToString();
        }

        public static string ModeText(BulkModifier modifier)
        {
            return modifier == BulkModifier.Ctrl ? "ctrl" : modifier == BulkModifier.Shift ? "shift" : "plain";
        }

        public static string StopCode(BulkStop stop)
        {
            return stop.ToString().ToLowerInvariant();
        }
    }
}
