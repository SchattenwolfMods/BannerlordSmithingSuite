using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// One stack of smeltable items in the party inventory, captured at planning time.
    /// Engine-free: the connector is responsible for excluding items that are not smeltable
    /// weapons before this type is ever constructed. Protected stacks (locked,
    /// not sold by merchants, above the value limit) are NOT excluded by the connector - they stay in the
    /// candidate list so <see cref="SmeltGuard"/> is the single place that decides, and the trace
    /// (and later the UI) can show what was blocked and why.
    /// </summary>
    public sealed class SmeltCandidate
    {
        /// <summary>
        /// Vanilla's per-smelt charcoal change for a normal weapon: <c>AddSmeltingReductions</c>
        /// ends with <c>quantities[8]--</c>. The legacy constructors default to this value on
        /// purpose - a default of 0 would silently reintroduce the "smelting is free of charcoal"
        /// bug (SPEC-SLICE7 problem 1) in any caller that forgets to pass the real value.
        /// </summary>
        public const int VanillaCharcoalDelta = -1;

        private const int CharcoalOrdinal = 8;
        private const int MaterialCount = 9;

        public string ItemId { get; }

        /// <summary>
        /// Identifies the exact roster stack (item id + item modifier id) - the same key the
        /// inventory lock uses. Two stacks of the same item with different modifiers (e.g. a
        /// plain and a <c>Fine</c> sword) are two candidates with the same <see cref="ItemId"/>
        /// but different stack keys; <see cref="SmeltAction"/> and the connector use this key so
        /// the exact stack that passed the guards is the one smelted. Never null - defaults to
        /// <see cref="ItemId"/> when not given (a stack without a modifier).
        /// </summary>
        public string StackKey { get; }

        public string Name { get; }
        public int Count { get; }

        /// <summary>
        /// True if the player marked this stack as "keep this" via the inventory lock UI
        /// (the same lock source AutoTrader uses). The planner must never assign smelts
        /// against a locked candidate - this is the player's explicit protection signal.
        /// </summary>
        public bool IsLocked { get; }

        /// <summary>
        /// The item's gold value. Vanilla's crafting research gain scales with the value of the
        /// item consumed, so this is what lets the planner prefer high-value items when it wants
        /// to maximize research progress per smelt. Also the value the optional
        /// <see cref="SmeltGuardRules.MaxSmeltValue"/> limit is compared against.
        /// </summary>
        public int Value { get; }

        /// <summary>
        /// Id of the crafting template this item's research points feed into. Never null -
        /// defaults to "" when unknown, so callers can compare/group without a null check.
        /// </summary>
        public string TemplateId { get; }

        /// <summary>
        /// True if <see cref="TemplateId"/> still has unopened parts. Research points accrue per
        /// template, so this is what lets the planner prefer items that advance a template still
        /// being explored over one that is already fully unlocked.
        /// </summary>
        public bool TemplateHasUnopenedParts { get; }

        /// <summary>
        /// Change in charcoal one smelt of this item causes, read per item from the game's
        /// smelting output (ordinal 8) rather than assumed, so a modded piece that yields charcoal
        /// stays correct. Normally <see cref="VanillaCharcoalDelta"/> (-1): the smelt consumes one
        /// charcoal, and the planner only plans it while the simulated charcoal stays &gt;= 0.
        /// A value &gt;= 0 needs no charcoal; a positive value adds charcoal to the simulation.
        /// </summary>
        public int CharcoalDelta => Output[CharcoalOrdinal];

        /// <summary>
        /// The full per-material change of one smelt, as the game's <c>GetSmeltingOutputForItem</c>
        /// reports it (ordinals 0..8 as <see cref="MaterialStock"/>; negative = consumed). Exists so
        /// a simulated run (<see cref="RunState"/>) moves every material a smelt moves - wood and
        /// iron included - exactly like the live game does, not just charcoal. Always 9 long.
        /// </summary>
        public IReadOnlyList<int> Output { get; }

        /// <summary>
        /// True for items the player smithed (<c>ItemObject.IsCraftedByPlayer</c>). The smelt rule does not read it:
        /// own weapons are treated like any other. Deliberately not <c>IsCraftedWeapon</c>, which is true for most
        /// vanilla weapons because they are built from pieces.
        /// </summary>
        public bool IsPlayerCrafted { get; }

        /// <summary>
        /// Quality of this stack's item modifier; <see cref="ItemQualityLevel.Common"/> when the
        /// stack has no modifier. Shown in the smithy overview; the smelt rule does not read it.
        /// </summary>
        public ItemQualityLevel Quality { get; }

        /// <summary>
        /// True for items merchants never sell (<c>ItemObject.NotMerchandise</c>: tournament prizes, noble and
        /// special weapons) - never smelted, because a destroyed one cannot be bought back.
        /// </summary>
        public bool IsNotMerchandise { get; }

        public SmeltCandidate(string itemId, string name, int count, bool isLocked)
            : this(itemId, name, count, isLocked, value: 0, templateId: "", templateHasUnopenedParts: false)
        {
        }

        public SmeltCandidate(
            string itemId,
            string name,
            int count,
            bool isLocked,
            int value,
            string templateId,
            bool templateHasUnopenedParts)
            : this(
                itemId,
                name,
                count,
                isLocked,
                value,
                templateId,
                templateHasUnopenedParts,
                stackKey: null,
                charcoalDelta: VanillaCharcoalDelta,
                isPlayerCrafted: false,
                quality: ItemQualityLevel.Common,
                isNotMerchandise: false)
        {
        }

        /// <summary>
        /// Compatibility constructor for callers that only know the charcoal change: the other
        /// eight material changes are 0.
        /// </summary>
        public SmeltCandidate(
            string itemId,
            string name,
            int count,
            bool isLocked,
            int value,
            string templateId,
            bool templateHasUnopenedParts,
            string stackKey,
            int charcoalDelta,
            bool isPlayerCrafted,
            ItemQualityLevel quality,
            bool isNotMerchandise)
            : this(
                itemId,
                name,
                count,
                isLocked,
                value,
                templateId,
                templateHasUnopenedParts,
                stackKey,
                OutputWithCharcoal(charcoalDelta),
                isPlayerCrafted,
                quality,
                isNotMerchandise)
        {
        }

        public SmeltCandidate(
            string itemId,
            string name,
            int count,
            bool isLocked,
            int value,
            string templateId,
            bool templateHasUnopenedParts,
            string stackKey,
            int[] output,
            bool isPlayerCrafted,
            ItemQualityLevel quality,
            bool isNotMerchandise)
        {
            ItemId = itemId;
            Name = name;
            Count = count;
            IsLocked = isLocked;
            Value = value;
            // TemplateId must never surface as null - callers (planner routing) compare and
            // group by it without a null check.
            TemplateId = templateId ?? "";
            TemplateHasUnopenedParts = templateHasUnopenedParts;
            // Same never-null contract for the stack key: a stack without a modifier is keyed by
            // its item id alone.
            StackKey = stackKey ?? itemId;
            // Defensive copy, padded/truncated to 9: a short array from a modded model must not
            // read out of range later. A missing charcoal slot defaults to the vanilla -1, since
            // assuming "free" would reopen the charcoal bug (SPEC-SLICE7 problem 1).
            var copy = new int[MaterialCount];
            if (output != null)
            {
                Array.Copy(output, copy, Math.Min(output.Length, MaterialCount));
            }

            if (output == null || output.Length <= CharcoalOrdinal)
            {
                copy[CharcoalOrdinal] = VanillaCharcoalDelta;
            }

            // ReadOnlyCollection, not the array itself: an IReadOnlyList<int> that is an int[]
            // could be cast back and mutated by any caller.
            Output = new ReadOnlyCollection<int>(copy);
            IsPlayerCrafted = isPlayerCrafted;
            Quality = quality;
            IsNotMerchandise = isNotMerchandise;
        }

        private static int[] OutputWithCharcoal(int charcoalDelta)
        {
            var output = new int[MaterialCount];
            output[CharcoalOrdinal] = charcoalDelta;
            return output;
        }
    }
}
