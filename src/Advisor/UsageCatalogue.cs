using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Advisor
{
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
