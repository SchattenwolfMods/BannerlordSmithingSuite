using System;
using System.IO;
using System.Text.RegularExpressions;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// In order mode the search rates the order's usage, so Apply has to select that one, not the usage the panel
    /// showed before. The order key then identifies the suggestion; the usage may differ from the baseline.
    /// </summary>
    public sealed class OrderUsageApplyTests
    {
        private const int Blade = 0;
        private const int Handle = 2;

        private static readonly DesignCandidate Suggestion = new DesignCandidate("sword", new[]
        {
            new DesignPiece("blade-b", Blade, 1, 100),
            new DesignPiece("handle-a", Handle, 1, 100),
        });

        [Fact]
        public void AnAppliedOrderSuggestionUnderTheOrderUsageIsNotDiscarded()
        {
            Assert.Equal(SuggestionState.Applied, SuggestionValidity.Assess(Suggestion,
                Fingerprint("blade-a", "OneHandedSword", "lord/a"), Fingerprint("blade-b", "OneHandedBastardSword", "lord/a")));
        }

        [Fact]
        public void TheBaselineDesignOfAnOrderStaysApplicableUnderAnotherUsage()
        {
            Assert.Equal(SuggestionState.Applicable, SuggestionValidity.Assess(Suggestion,
                Fingerprint("blade-a", "OneHandedSword", "lord/a"), Fingerprint("blade-a", "OneHandedBastardSword", "lord/a")));
        }

        [Fact]
        public void InFreeCraftingAnotherUsageStillDiscardsTheSuggestion()
        {
            Assert.Equal(SuggestionState.Stale, SuggestionValidity.Assess(Suggestion,
                Fingerprint("blade-a", "OneHandedSword", null), Fingerprint("blade-b", "OneHandedBastardSword", null)));
        }

        // Source-text guard: the UI layer is not compiled here.
        [Fact]
        public void ApplySelectsTheOrderUsage()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            string source = File.ReadAllText(Path.Combine(dir.FullName, "src", "UI", "WeaponDesignAdvisorMixin.cs"));

            Assert.Matches(new Regex(
                @"string usageId = ActiveOrder\(vm\)\?\.GetStatWeapon\(\)\?\.WeaponDescriptionId \?\? SelectedUsageId\(crafting\);"), source);
        }

        private static DesignFingerprint Fingerprint(string blade, string usageId, string orderKey)
            => new DesignFingerprint("sword", 100, new SlotPiece(blade, 1, 100), default(SlotPiece),
                new SlotPiece("handle-a", 1, 100), default(SlotPiece), usageId, orderKey);
    }
}
