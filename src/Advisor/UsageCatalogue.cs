using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Advisor
{
    /// <summary>One entry of the game's piece lists, as far as the search catalogue needs it.</summary>
    public sealed class ListedPiece
    {
        public string PieceId { get; }

        public int PieceType { get; }

        public int PieceTier { get; }

        public bool Unlocked { get; }

        /// <summary>False for the game's "no guard" and "no pommel" pieces.</summary>
        public bool HasMesh { get; }

        public ListedPiece(string pieceId, int pieceType, int pieceTier, bool unlocked, bool hasMesh)
        {
            PieceId = pieceId;
            PieceType = pieceType;
            PieceTier = pieceTier;
            Unlocked = unlocked;
            HasMesh = hasMesh;
        }
    }

    /// <summary>The unlocked pieces that fit one usage, and the slots left without any.</summary>
    public sealed class UsageCatalogueResult
    {
        public PieceCatalogue Catalogue { get; }

        public IReadOnlyList<AdvisorPieceKind> MissingSlots { get; }

        public UsageCatalogueResult(PieceCatalogue catalogue, IReadOnlyList<AdvisorPieceKind> missingSlots)
        {
            Catalogue = catalogue;
            MissingSlots = missingSlots;
        }
    }

    /// <summary>
    /// A crafted item only gets a usage when every one of its pieces belongs to that usage, so the
    /// search does not have to try the others.
    /// </summary>
    public static class UsageCatalogue
    {
        /// <summary>
        /// The search catalogue of a template: its unlocked pieces, at the default size. A piece without a mesh
        /// counts too: "no guard" and "no pommel" are the only ones the pike takes.
        /// </summary>
        public static PieceCatalogue Unlocked(string templateId, IEnumerable<ListedPiece> listed, IReadOnlyList<int> scaleSteps)
        {
            var pieces = listed
                .Where(p => p.Unlocked && !string.IsNullOrEmpty(p.PieceId))
                .Select(p => new DesignPiece(p.PieceId, p.PieceType, p.PieceTier, AdvisorSearchPolicy.DefaultScalePercentage))
                .ToList();

            return new PieceCatalogue(templateId, pieces, scaleSteps);
        }

        /// <param name="catalogue">The unlocked pieces of the template.</param>
        /// <param name="usagePieceIds">The piece ids of the usage; null = unknown, nothing is filtered.</param>
        /// <param name="usedSlots">The piece types (vanilla ordinals) the template uses.</param>
        public static UsageCatalogueResult Restrict(PieceCatalogue catalogue, IEnumerable<string> usagePieceIds, IEnumerable<int> usedSlots)
        {
            if (usagePieceIds == null)
            {
                return new UsageCatalogueResult(catalogue, new AdvisorPieceKind[0]);
            }

            var fitting = new HashSet<string>(usagePieceIds);
            var pieces = catalogue.AvailablePieces.Where(p => fitting.Contains(p.PieceId)).ToList();
            var missing = usedSlots
                .Where(slot => pieces.All(p => p.PieceType != slot))
                .Select(AdvisorPresentation.PieceKindFor)
                .ToList();

            return new UsageCatalogueResult(new PieceCatalogue(catalogue.TemplateId, pieces, catalogue.ScaleSteps), missing);
        }
    }
}
