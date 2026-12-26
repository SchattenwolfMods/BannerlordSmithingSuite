using System.Linq;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>B1: the advisor searches and rates the usage selected in the forging panel.</summary>
    public class AdvisorUsageTests
    {
        private static readonly string[] WeaponIds = { "TwoHandedPolearm", "TwoHandedPolearm_Bracing", "OneHandedPolearm" };

        [Theory]
        [InlineData(1, "TwoHandedPolearm_Bracing")]
        [InlineData(2, "OneHandedPolearm")]
        [InlineData(3, "TwoHandedPolearm")]
        [InlineData(-1, "TwoHandedPolearm")]
        public void SelectedId_IsTheSelectedUsageElseThePrimaryOne(int usageIndex, string expected)
        {
            Assert.Equal(expected, UsageSelection.SelectedId(WeaponIds, usageIndex));
        }

        [Fact]
        public void SelectedId_WithoutSelectionOrWeapons()
        {
            Assert.Equal("TwoHandedPolearm", UsageSelection.SelectedId(WeaponIds, null));
            Assert.Null(UsageSelection.SelectedId(new string[0], 0));
            Assert.Null(UsageSelection.SelectedId(null, 0));
        }

        [Fact]
        public void IndexFor_MatchesByIdAndRejectsAWeaponWithoutTheUsage()
        {
            Assert.Equal(2, UsageSelection.IndexFor(WeaponIds, "OneHandedPolearm"));
            Assert.Equal(-1, UsageSelection.IndexFor(WeaponIds, "OneHandedSword"));
            Assert.Equal(0, UsageSelection.IndexFor(WeaponIds, null));
            Assert.Equal(-1, UsageSelection.IndexFor(new string[0], null));
        }

        [Fact]
        public void SelectorPositionFor_FindsTheUsageByIdNotByPosition()
        {
            // The panel lists only visible usages: here weapon 1 is hidden.
            var shownUsageIndices = new[] { 0, 2 };

            Assert.Equal(1, UsageSelection.SelectorPositionFor(shownUsageIndices, WeaponIds, "OneHandedPolearm"));
            Assert.Equal(-1, UsageSelection.SelectorPositionFor(shownUsageIndices, WeaponIds, "TwoHandedPolearm_Bracing"));
            Assert.Equal(-1, UsageSelection.SelectorPositionFor(shownUsageIndices, WeaponIds, null));
        }

        private static PieceCatalogue Catalogue() => new PieceCatalogue(
            "polearm",
            new[]
            {
                new DesignPiece("blade-a", 0, 1, 100),
                new DesignPiece("blade-b", 0, 1, 100),
                new DesignPiece("guard-a", 1, 1, 100),
                new DesignPiece("handle-a", 2, 1, 100),
                new DesignPiece("pommel-a", 3, 1, 100),
            },
            new[] { 100 });

        [Fact]
        public void Restrict_KeepsOnlyThePiecesOfTheUsage()
        {
            var restricted = UsageCatalogue.Restrict(Catalogue(), new[] { "blade-b", "guard-a", "handle-a", "pommel-a" }, new[] { 0, 1, 2, 3 });

            Assert.Empty(restricted.MissingSlots);
            Assert.Equal(new[] { "blade-b", "guard-a", "handle-a", "pommel-a" }, restricted.Catalogue.AvailablePieces.Select(p => p.PieceId));
            Assert.Equal(new[] { 100 }, restricted.Catalogue.ScaleSteps);
            Assert.Equal("polearm", restricted.Catalogue.TemplateId);
        }

        [Fact]
        public void Restrict_NamesEverySlotWithoutAnUnlockedPieceForTheUsage()
        {
            var restricted = UsageCatalogue.Restrict(Catalogue(), new[] { "blade-a", "handle-a" }, new[] { 0, 1, 2, 3 });

            Assert.Equal(new[] { AdvisorPieceKind.Guard, AdvisorPieceKind.Pommel }, restricted.MissingSlots);
        }

        [Fact]
        public void Unlocked_CountsThePiecesWithoutAMesh()
        {
            // The pike: its only guard and pommel are the game's "no guard" and "no pommel".
            var listed = new[]
            {
                new ListedPiece("blade", 0, 2, unlocked: true, hasMesh: true),
                new ListedPiece("no-guard", 1, 1, unlocked: true, hasMesh: false),
                new ListedPiece("handle", 2, 2, unlocked: true, hasMesh: true),
                new ListedPiece("no-pommel", 3, 1, unlocked: true, hasMesh: false),
                new ListedPiece("locked-pommel", 3, 3, unlocked: false, hasMesh: true)
            };

            var catalogue = UsageCatalogue.Unlocked("polearm", listed, AdvisorSearchPolicy.ScaleSteps);
            var restricted = UsageCatalogue.Restrict(catalogue, listed.Select(p => p.PieceId), new[] { 0, 1, 2, 3 });

            Assert.Empty(restricted.MissingSlots);
            Assert.Equal(new[] { "blade", "no-guard", "handle", "no-pommel" },
                catalogue.AvailablePieces.Select(p => p.PieceId));
        }

        [Fact]
        public void Restrict_IgnoresSlotsTheTemplateDoesNotUse()
        {
            var restricted = UsageCatalogue.Restrict(Catalogue(), new[] { "blade-a", "handle-a" }, new[] { 0, 2 });

            Assert.Empty(restricted.MissingSlots);
        }

        [Fact]
        public void Restrict_WithoutUsageInformationKeepsTheCatalogue()
        {
            var catalogue = Catalogue();

            var restricted = UsageCatalogue.Restrict(catalogue, null, new[] { 0, 1, 2, 3 });

            Assert.Same(catalogue, restricted.Catalogue);
            Assert.Empty(restricted.MissingSlots);
        }

        private static DesignFingerprint Fingerprint(string usageId)
            => new DesignFingerprint("polearm", 100, new SlotPiece("blade-a", 1, 100), default(SlotPiece),
                new SlotPiece("handle-a", 1, 100), default(SlotPiece), usageId);

        [Fact]
        public void Fingerprint_DiffersByUsage()
        {
            Assert.NotEqual(Fingerprint("TwoHandedPolearm"), Fingerprint("OneHandedPolearm"));
            Assert.Equal(Fingerprint("OneHandedPolearm"), Fingerprint("OneHandedPolearm"));
        }
    }
}
