using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Advisor
{
    /// <summary>Why the Apply button is (not) available. Keys, not sentences: the UI layer words them.</summary>
    public enum ApplyAvailability
    {
        Available = 0,

        /// <summary>Nothing has been searched yet.</summary>
        NoSuggestion = 1,

        /// <summary>The suggestion was made for another weapon template than the one on screen.</summary>
        TemplateMismatch = 2,

        /// <summary>The design on screen already equals the suggestion - nothing to apply.</summary>
        AlreadyCurrent = 3,

        /// <summary>The suggestion cannot be expressed as piece operations (unknown slot, duplicate slot, empty id).</summary>
        Invalid = 4,

        /// <summary>The suggestion was computed for another smith than the one crafting now (skill cap and difficulty differ).</summary>
        OtherSmith = 5,

        /// <summary>The crafting logic of the screen could not be read, so nothing can be applied to it.</summary>
        NoCrafting = 6,

        /// <summary>Vanilla's design history cannot be read, so Apply could not guarantee that one Undo restores the previous design.</summary>
        UndoUnavailable = 7,

        /// <summary>There was a suggestion, but it was dropped.</summary>
        SuggestionDiscarded = 8,

        /// <summary>The last search found no design.</summary>
        NothingFound = 9
    }

    /// <summary>Why there is no suggestion.</summary>
    public enum SuggestionAbsence
    {
        NeverSearched = 0,
        Discarded = 1,
        NothingFound = 2
    }

    /// <summary>One step of applying a suggestion: put <see cref="PieceId"/> in its slot, then size it to <see cref="ScalePercentage"/>.</summary>
    public sealed class ApplyOperation
    {
        public string PieceId { get; }
        public int PieceType { get; }
        public int ScalePercentage { get; }

        public ApplyOperation(string pieceId, int pieceType, int scalePercentage)
        {
            PieceId = pieceId;
            PieceType = pieceType;
            ScalePercentage = scalePercentage;
        }
    }

    /// <summary>The outcome of planning an Apply: an availability key and, only when available, the ordered operations.</summary>
    public sealed class ApplyPlan
    {
        public ApplyAvailability Availability { get; }
        public IReadOnlyList<ApplyOperation> Operations { get; }

        public ApplyPlan(ApplyAvailability availability, IReadOnlyList<ApplyOperation> operations)
        {
            Availability = availability;
            Operations = operations ?? new ApplyOperation[0];
        }
    }

    /// <summary>
    /// Engine-free decision for the advisor's Apply button (SPEC-SLICE8-UI.md Part 2 (b), D7): maps the
    /// last suggestion to the ordered piece/scale operations the UI layer replays through the vanilla
    /// public path (<c>WeaponDesignVM.SwitchToPiece</c> then <c>Crafting.ScaleThePiece</c> per slot), and
    /// decides whether Apply is enabled. Lives here so it is unit-tested on the host SDK.
    /// </summary>
    public static class AdvisorApplyPlanner
    {
        /// <summary>Vanilla's size slider spans 100 +- 10 (SPEC-SLICE8-UI.md "Scale range"); anything outside is clamped.</summary>
        public const int MinScalePercentage = 90;
        public const int MaxScalePercentage = 110;

        private const int SlotCount = 4;

        /// <param name="suggestion">The last legal suggestion, or null.</param>
        /// <param name="current">The design on screen, as candidate (same piece-id/scale identity).</param>
        /// <param name="currentTemplateId">The template id of the crafting screen.</param>
        /// <param name="suggestionSmithId">Id of the smith the suggestion was computed for; null/empty = unknown (no check).</param>
        /// <param name="currentSmithId">Id of the smith crafting now; null/empty = unknown (no check).</param>
        /// <param name="craftingAvailable">False when the screen's crafting logic could not be resolved.</param>
        /// <param name="undoAvailable">False when the design history needed for the one-Undo guarantee cannot be read.</param>
        /// <param name="absence">Why <paramref name="suggestion"/> is null; ignored otherwise.</param>
        public static ApplyPlan Plan(DesignCandidate suggestion, DesignCandidate current, string currentTemplateId,
            string suggestionSmithId = null, string currentSmithId = null, bool craftingAvailable = true, bool undoAvailable = true,
            SuggestionAbsence absence = SuggestionAbsence.NeverSearched)
        {
            if (suggestion == null || suggestion.Pieces.Count == 0)
            {
                return new ApplyPlan(Without(absence), null);
            }

            if (!craftingAvailable)
            {
                return new ApplyPlan(ApplyAvailability.NoCrafting, null);
            }

            if (!undoAvailable)
            {
                return new ApplyPlan(ApplyAvailability.UndoUnavailable, null);
            }

            if (suggestion.TemplateId != currentTemplateId)
            {
                return new ApplyPlan(ApplyAvailability.TemplateMismatch, null);
            }

            if (!string.IsNullOrEmpty(suggestionSmithId) && !string.IsNullOrEmpty(currentSmithId) && suggestionSmithId != currentSmithId)
            {
                return new ApplyPlan(ApplyAvailability.OtherSmith, null);
            }

            var seenSlots = new HashSet<int>();
            foreach (DesignPiece piece in suggestion.Pieces)
            {
                if (piece == null || string.IsNullOrEmpty(piece.PieceId) || piece.PieceType < 0 || piece.PieceType >= SlotCount
                    || !seenSlots.Add(piece.PieceType))
                {
                    return new ApplyPlan(ApplyAvailability.Invalid, null);
                }
            }

            List<ApplyOperation> operations = suggestion.Pieces
                .OrderBy(p => p.PieceType)
                .Select(p => new ApplyOperation(p.PieceId, p.PieceType, Clamp(p.ScalePercentage)))
                .ToList();

            if (current != null && SameDesign(operations, current))
            {
                return new ApplyPlan(ApplyAvailability.AlreadyCurrent, null);
            }

            return new ApplyPlan(ApplyAvailability.Available, operations);
        }

        private static ApplyAvailability Without(SuggestionAbsence absence)
        {
            switch (absence)
            {
                case SuggestionAbsence.Discarded:
                    return ApplyAvailability.SuggestionDiscarded;
                case SuggestionAbsence.NothingFound:
                    return ApplyAvailability.NothingFound;
                default:
                    return ApplyAvailability.NoSuggestion;
            }
        }

        public static int Clamp(int scalePercentage)
        {
            return scalePercentage < MinScalePercentage ? MinScalePercentage
                : scalePercentage > MaxScalePercentage ? MaxScalePercentage
                : scalePercentage;
        }

        private static bool SameDesign(List<ApplyOperation> operations, DesignCandidate current)
        {
            if (current.Pieces.Count != operations.Count)
            {
                return false;
            }

            foreach (ApplyOperation op in operations)
            {
                DesignPiece match = current.Pieces.FirstOrDefault(p => p != null && p.PieceType == op.PieceType);
                if (match == null || match.PieceId != op.PieceId || match.ScalePercentage != op.ScalePercentage)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
