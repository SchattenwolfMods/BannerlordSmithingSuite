using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Two ways the advisor buttons could look dead. Loading from vanilla's Design History changes the pieces without
    /// a final RefreshItem, so the mixin has to re-score when that popup closes. And an exception while the found design
    /// is being applied has to reach the player, while one after a successful apply must not claim that it failed.
    /// Source-text guard: the UI layer is not compiled here.
    /// </summary>
    public sealed class AdvisorRefreshAndFailureGuardTests
    {
        [Fact]
        public void ClosingTheDesignHistoryRescoresTheDesign()
        {
            string source = MixinSource();

            Assert.Matches(@"_history\s*=\s*vm\.CraftingHistory;", source);
            Assert.Matches(@"_history\.PropertyChangedWithBoolValue\s*\+=\s*OnHistoryVisibilityChanged;", source);
            Assert.Matches(
                @"e\.PropertyName\s*==\s*nameof\(CraftingHistoryVM\.IsVisible\)\s*&&\s*!e\.Value\)\s*\{\s*RefreshFromCurrentItem\(force: false\);",
                source);
        }

        [Fact]
        public void TheDesignHistorySubscriptionEndsWithTheScreen()
        {
            Match finalize = Regex.Match(MixinSource(), @"override void OnFinalize\(\).*?base\.OnFinalize\(\);", RegexOptions.Singleline);

            Assert.True(finalize.Success);
            Assert.Matches(@"_history\.PropertyChangedWithBoolValue\s*-=\s*OnHistoryVisibilityChanged;", finalize.Value);
        }

        [Fact]
        public void AnExceptionWhileApplyingIsShownAsAFailedApply()
        {
            string source = MixinSource();

            Assert.Matches(@"applying\s*=\s*true;\s*bool\s+set\s*=\s*SetDesign\([^;]*\);\s*applying\s*=\s*false;", source);
            Assert.Matches(@"if \(applying\)\s*\{" + Gap + @"FailSet\(", source);
        }

        [Fact]
        public void TheReportOfASuccessfulApplyCannotTurnIntoAFailure()
        {
            Assert.Matches(
                @"try\s*\{" + Gap + @"RefreshFromCurrentItem\(force: false\);\s*ProofLog\.Event\(""ADVISOR"", ""action"", ""apply"", ""result"", ""ok""",
                MixinSource());
        }

        // A design set on the smelting or refining tab shows the weapon over it; under the result popup it changes
        // the design that was just crafted.
        [Fact]
        public void LeavingTheForgingTabOrTheCraftResultCancelsARunningSearch()
        {
            Match stale = Regex.Match(MixinSource(), @"string StaleReason\(PendingSearch run\).*?\n        \}", RegexOptions.Singleline);

            Assert.True(stale.Success);
            Assert.Matches(@"IsInCraftingMode", stale.Value);
            Assert.Matches(@"IsInFinalCraftingStage", stale.Value);
        }

        [Fact]
        public void TheOrderRequirementsArePartOfTheCachedAnswer()
        {
            Assert.Matches(@"new SearchFingerprint\([^;]*OrderRequirements\(order\)\)", MixinSource());
        }

        // Whitespace and line comments between a brace and the first statement.
        private const string Gap = @"(?:\s|//[^\n]*\n)*";

        private static string MixinSource()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, "src", "UI", "WeaponDesignAdvisorMixin.cs"));
        }
    }
}
