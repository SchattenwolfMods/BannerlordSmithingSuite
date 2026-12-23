using System.Collections.Generic;
using System.Text;

namespace SmithingSuite.Logic
{
    /// <summary>One smeltable stack of the smelting list as the bulk logic sees it.</summary>
    public sealed class BulkSmeltStack
    {
        /// <param name="candidate">The stack as the automation describes it; <see cref="SmeltGuard"/> judges it.</param>
        /// <param name="name">The name the smelting list shows (with the quality, e.g. "Fine Falchion").</param>
        public BulkSmeltStack(SmeltCandidate candidate, string name, SmeltGuardRules rules)
        {
            Key = candidate.StackKey;
            ItemId = candidate.ItemId;
            Name = name;
            Count = candidate.Count;
            BlockReason = SmeltGuard.Evaluate(candidate, rules);
        }

        /// <summary>Item id plus modifier id (the inventory lock key).</summary>
        public string Key { get; }

        public string ItemId { get; }

        public string Name { get; }

        public int Count { get; }

        /// <summary>Why the automation's guard refuses this stack; bulk and hold Enter follow it.</summary>
        public SmeltBlockReason BlockReason { get; }

        /// <summary>Locked, player-crafted, Fine or better, or at or above Max Smelt Value.</summary>
        public bool IsProtected => BlockReason != SmeltBlockReason.None;

        public bool IsEligible => !IsProtected && Count > 0;
    }

    /// <summary>
    /// Which stacks a bulk smelt may take (Slice 16, D3): the SAME item kind as the selected stack, never a protected one
    /// (<see cref="SmeltGuard"/>, the automation's rules; a plain click stays vanilla)
    /// (worn gear is not in the party item roster the smelting list shows, so it cannot appear). Engine-free; the engine side only fills <see cref="BulkSmeltStack"/>.
    /// </summary>
    public static class BulkSmeltSelection
    {
        /// <summary>
        /// Whether the player marked the stack to keep: locked in the inventory, or unticked in the Smithy overview
        /// (<paramref name="leftOut"/>, stack keys). Bulk and hold Enter treat both as locked.
        /// </summary>
        public static bool IsKeptByPlayer(bool isLocked, string stackKey, ICollection<string> leftOut)
        {
            return isLocked || (leftOut != null && leftOut.Contains(stackKey));
        }

        /// <summary>Eligible stacks of the item kind, in list order.</summary>
        public static List<BulkSmeltStack> Eligible(IEnumerable<BulkSmeltStack> stacks, string itemId)
        {
            var result = new List<BulkSmeltStack>();
            foreach (BulkSmeltStack stack in stacks ?? new BulkSmeltStack[0])
            {
                if (stack != null && stack.ItemId == itemId && stack.IsEligible)
                {
                    result.Add(stack);
                }
            }

            return result;
        }

        public static int Total(IEnumerable<BulkSmeltStack> eligible)
        {
            int total = 0;
            foreach (BulkSmeltStack stack in eligible ?? new BulkSmeltStack[0])
            {
                total += stack.Count;
            }

            return total;
        }

        /// <summary>The first eligible stack of the kind, or null when none is left (the loop's "items" stop).</summary>
        public static BulkSmeltStack First(IEnumerable<BulkSmeltStack> stacks, string itemId)
        {
            List<BulkSmeltStack> eligible = Eligible(stacks, itemId);
            return eligible.Count == 0 ? null : eligible[0];
        }

        /// <summary>How many pieces a bulk smelt asks for: Shift's cap or all of them for Ctrl, never more than there are.</summary>
        public static int Planned(IEnumerable<BulkSmeltStack> eligible, BulkModifier modifier)
        {
            return Planned(eligible, modifier, int.MaxValue);
        }

        /// <summary>
        /// Same, but at most <paramref name="reserveSteps"/> pieces: what the charcoal reserve lets through
        /// (<see cref="BulkReserve.StepsAllowed"/>), so the question never names pieces that will not be smelted.
        /// </summary>
        public static int Planned(IEnumerable<BulkSmeltStack> eligible, BulkModifier modifier, int reserveSteps)
        {
            int total = Total(eligible);
            int wanted = modifier == BulkModifier.Ctrl ? total : System.Math.Min(total, BulkRepeat.Cap(modifier));
            return System.Math.Min(wanted, System.Math.Max(0, reserveSteps));
        }

        /// <summary>"3x Falchion, 4x Fine Falchion": the first <paramref name="planned"/> pieces by stack, in list order.</summary>
        public static string Summary(IEnumerable<BulkSmeltStack> eligible, int planned)
        {
            var text = new StringBuilder();
            int left = planned;
            foreach (BulkSmeltStack stack in eligible ?? new BulkSmeltStack[0])
            {
                if (left <= 0)
                {
                    break;
                }

                int take = System.Math.Min(left, stack.Count);
                if (text.Length > 0)
                {
                    text.Append(", ");
                }

                text.Append(take).Append("x ").Append(stack.Name);
                left -= take;
            }

            return text.ToString();
        }
    }
}
