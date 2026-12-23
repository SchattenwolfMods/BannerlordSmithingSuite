using System;
using System.Collections.Generic;

namespace SmithingSuite.Advisor
{
    /// <summary>
    /// One slot of the live design: which piece sits in it and at what size. The default value is an
    /// empty slot. A value type, so reading the design on every UI refresh allocates nothing.
    /// </summary>
    public struct SlotPiece : IEquatable<SlotPiece>
    {
        /// <summary>Null for an empty (or unused) slot.</summary>
        public string PieceId { get; }

        public int PieceTier { get; }

        public int ScalePercentage { get; }

        public SlotPiece(string pieceId, int pieceTier, int scalePercentage)
        {
            PieceId = pieceId;
            PieceTier = pieceTier;
            ScalePercentage = scalePercentage;
        }

        public bool IsEmpty
        {
            get { return string.IsNullOrEmpty(PieceId); }
        }

        public bool Equals(SlotPiece other)
        {
            return PieceId == other.PieceId && PieceTier == other.PieceTier && ScalePercentage == other.ScalePercentage;
        }

        public override bool Equals(object obj)
        {
            return obj is SlotPiece && Equals((SlotPiece)obj);
        }

        public override int GetHashCode()
        {
            return ((PieceId == null ? 0 : PieceId.GetHashCode()) * 397) ^ (ScalePercentage * 31) ^ PieceTier;
        }

        /// <summary>"id@scale", or "-" for an empty slot - the proof log's notation.</summary>
        public override string ToString()
        {
            return IsEmpty ? "-" : PieceId + "@" + ScalePercentage;
        }
    }

    /// <summary>
    /// Engine-free identity of the live design: template, the four slots (indexed like vanilla's
    /// <c>PieceTypes</c>: blade, guard, handle, pommel) with their sizes, and the smith's skill. The one
    /// reading of the design behind change detection, the optimizer's seed and Apply's comparison.
    /// </summary>
    public struct DesignFingerprint : IEquatable<DesignFingerprint>
    {
        public string TemplateId { get; }

        public int Skill { get; }

        public SlotPiece Blade { get; }

        public SlotPiece Guard { get; }

        public SlotPiece Handle { get; }

        public SlotPiece Pommel { get; }

        /// <summary>The usage selected in the forging panel (<see cref="UsageSelection"/>); null = unknown.</summary>
        public string UsageId { get; }

        /// <summary>Identity of the crafting order being filled; null = free crafting.</summary>
        public string OrderKey { get; }

        public DesignFingerprint(string templateId, int skill, SlotPiece blade, SlotPiece guard, SlotPiece handle, SlotPiece pommel,
            string usageId = null, string orderKey = null)
        {
            UsageId = usageId;
            OrderKey = orderKey;
            TemplateId = templateId;
            Skill = skill;
            Blade = blade;
            Guard = guard;
            Handle = handle;
            Pommel = pommel;
        }

        public bool Equals(DesignFingerprint other)
        {
            return Skill == other.Skill && TemplateId == other.TemplateId && UsageId == other.UsageId && OrderKey == other.OrderKey
                && Blade.Equals(other.Blade)
                && Guard.Equals(other.Guard) && Handle.Equals(other.Handle) && Pommel.Equals(other.Pommel);
        }

        public override bool Equals(object obj)
        {
            return obj is DesignFingerprint && Equals((DesignFingerprint)obj);
        }

        public override int GetHashCode()
        {
            int hash = TemplateId == null ? 0 : TemplateId.GetHashCode();
            hash = (hash * 397) ^ Skill;
            hash = (hash * 397) ^ (UsageId == null ? 0 : UsageId.GetHashCode());
            hash = (hash * 397) ^ (OrderKey == null ? 0 : OrderKey.GetHashCode());
            hash = (hash * 397) ^ Blade.GetHashCode();
            hash = (hash * 397) ^ Guard.GetHashCode();
            hash = (hash * 397) ^ Handle.GetHashCode();
            return (hash * 397) ^ Pommel.GetHashCode();
        }

        /// <summary>The filled slots as a candidate, at their real sizes. Allocates - never call it on an unchanged refresh.</summary>
        /// <param name="displayName">Player-facing name per slot index, asked for filled slots only; null = no names.</param>
        public DesignCandidate ToCandidate(Func<int, string> displayName = null)
        {
            var pieces = new List<DesignPiece>();
            SlotPiece[] slots = { Blade, Guard, Handle, Pommel };
            for (int slot = 0; slot < slots.Length; slot++)
            {
                if (!slots[slot].IsEmpty)
                {
                    pieces.Add(new DesignPiece(slots[slot].PieceId, slot, slots[slot].PieceTier, slots[slot].ScalePercentage,
                        displayName?.Invoke(slot)));
                }
            }

            return new DesignCandidate(TemplateId, pieces);
        }

        /// <summary>The four slots as "id@scale" in blade, guard, handle, pommel order.</summary>
        public string DescribePieces()
        {
            return Blade + "," + Guard + "," + Handle + "," + Pommel;
        }
    }
}
