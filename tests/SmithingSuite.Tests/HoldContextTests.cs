using System;
using System.IO;
using System.Text.RegularExpressions;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// A hold runs on for seconds while the mouse stays usable. It has to end as soon as the screen no longer shows what
    /// it was started on: smith, order mode, refine recipe, or an open popup.
    /// </summary>
    public sealed class HoldContextTests
    {
        private static readonly object Smith = new object();
        private static readonly object OtherSmith = new object();
        private static readonly object Recipe = new object();
        private static readonly object OtherRecipe = new object();

        private static readonly HoldContext Start = new HoldContext(Smith, orderMode: false, recipe: Recipe, popupOpen: false);

        [Fact]
        public void AnUnchangedScreenKeepsTheHoldRunning()
        {
            Assert.False(Start.EndsHold(new HoldContext(Smith, false, Recipe, false)));
        }

        [Fact]
        public void AnotherSmithEndsTheHold()
        {
            Assert.True(Start.EndsHold(new HoldContext(OtherSmith, false, Recipe, false)));
        }

        [Fact]
        public void NoSmithEndsTheHold()
        {
            Assert.True(Start.EndsHold(new HoldContext(null, false, Recipe, false)));
        }

        [Fact]
        public void SwitchingTheOrderModeEndsTheHold()
        {
            Assert.True(Start.EndsHold(new HoldContext(Smith, true, Recipe, false)));
        }

        [Fact]
        public void AnotherRecipeEndsTheHold()
        {
            Assert.True(Start.EndsHold(new HoldContext(Smith, false, OtherRecipe, false)));
        }

        [Fact]
        public void AnOpenPopupEndsTheHold()
        {
            Assert.True(Start.EndsHold(new HoldContext(Smith, false, Recipe, true)));
        }

        [Fact]
        public void ARecipeClearedByVanillaIsLeftToTheMaterialsStop()
        {
            Assert.False(Start.EndsHold(new HoldContext(Smith, false, null, false)));
        }

        // Source-text guards: the UI layer is not compiled here.

        [Fact]
        public void TheControllerTakesTheContextWhenTheRunBegins()
        {
            Assert.Matches(new Regex(@"_context = CurrentContext\(action\);"), Controller());
        }

        [Fact]
        public void TheControllerChecksTheContextBeforeEachRepeat()
        {
            Assert.Matches(
                new Regex(@"_context\.EndsHold\(CurrentContext\(_run\.Action\)\)\)\s*\{\s*_run\.End\(BulkStop\.Blocked\);[\s\S]*_run\.Advance\(\);"),
                Controller());
        }

        private static string Controller()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, "src", "UI", "HoldEnterController.cs"));
        }
    }
}
