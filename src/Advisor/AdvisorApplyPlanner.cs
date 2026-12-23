using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Advisor
{
    /// <summary>Whether a found design can and needs to be set.</summary>
    public enum ApplyAvailability
    {
        Available = 0,

        /// <summary>The design on screen already equals the found one - nothing to set.</summary>
        AlreadyCurrent = 1,

        /// <summary>The found design cannot be expressed as piece operations (unknown slot, duplicate slot, empty id).</summary>
        Invalid = 2
    }

    /// <summary>One step of setting a design: put <see cref="PieceId"/> in its slot, then size it to <see cref="ScalePercentage"/>.</summary>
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

    /// <summary>The outcome of planning: an availability key and, only when available, the ordered operations.</summary>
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
    /// Engine-free part of setting a found design (SPEC-SLICE8-UI.md Part 2 (b), D7): maps it to the ordered
    /// piece/scale operations the UI layer replays through the vanilla public path
    /// (<c>WeaponDesignVM.SwitchToPiece</c> then <c>Crafting.ScaleThePiece</c> per slot). Lives here so it is
    /// unit-tested on the host SDK.
    /// </summary>
    public static class AdvisorApplyPlanner
    {
        /// <summary>Vanilla's size slider spans 100 +- 10 (SPEC-SLICE8-UI.md "Scale range"); anything outside is clamped.</summary>
        public const int MinScalePercentage = 90;
        public const int MaxScalePercentage = 110;

        private const int SlotCount = 4;

        /// <param name="found">The design the search returned.</param>
        /// <param name="current">The design on screen (same piece-id/scale identity).</param>
        public static ApplyPlan Plan(DesignCandidate found, DesignCandidate current)
        {
            var seenSlots = new HashSet<int>();
            foreach (DesignPiece piece in found.Pieces)
            {
                if (piece == null || string.IsNullOrEmpty(piece.PieceId) || piece.PieceType < 0 || piece.PieceType >= SlotCount
                    || !seenSlots.Add(piece.PieceType))
                {
                    return new ApplyPlan(ApplyAvailability.Invalid, null);
                }
            }

            if (seenSlots.Count == 0)
            {
                return new ApplyPlan(ApplyAvailability.Invalid, null);
            }

            List<ApplyOperation> operations = found.Pieces
                .OrderBy(p => p.PieceType)
                .Select(p => new ApplyOperation(p.PieceId, p.PieceType, Clamp(p.ScalePercentage)))
                .ToList();

            return SameDesign(operations, current)
                ? new ApplyPlan(ApplyAvailability.AlreadyCurrent, null)
                : new ApplyPlan(ApplyAvailability.Available, operations);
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
