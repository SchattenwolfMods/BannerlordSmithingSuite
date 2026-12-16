using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>SPEC-SLICE10 AC-E6: the Craft gate helper's outcomes, shared by the town option and the crafting button.</summary>
    public class SmithyAccessTests
    {
        [Fact]
        public void CanDo_WithSettlement_IsAllowed_WithoutText()
        {
            SmithyAccessDecision decision = SmithyAccess.Decide(true, true, false, null);

            Assert.Equal(SmithyAccessKind.Allowed, decision.Kind);
            Assert.Equal(string.Empty, decision.DisabledText);
        }

        [Fact]
        public void CannotDo_ShownDisabled_IsDenied_WithTheGamesText()
        {
            SmithyAccessDecision decision = SmithyAccess.Decide(true, false, true, "The town is under siege.");

            Assert.Equal(SmithyAccessKind.Denied, decision.Kind);
            Assert.Equal("The town is under siege.", decision.DisabledText);
            Assert.True(decision.ShowDisabled);
        }

        [Fact]
        public void CannotDo_NotToBeDisabled_IsDenied_AndTheGameWantsItHidden()
        {
            SmithyAccessDecision decision = SmithyAccess.Decide(true, false, false, null);

            Assert.Equal(SmithyAccessKind.Denied, decision.Kind);
            Assert.False(decision.ShowDisabled);
            Assert.Equal(string.Empty, decision.DisabledText);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NoSettlement_WinsOverTheModelsAnswer(bool canDo)
        {
            SmithyAccessDecision decision = SmithyAccess.Decide(false, canDo, false, "ignored");

            Assert.Equal(SmithyAccessKind.NoSettlement, decision.Kind);
            Assert.Equal(string.Empty, decision.DisabledText);
        }
    }

    /// <summary>SPEC-SLICE10 AC-E7: the UIExtenderEx notice is chosen once, only on failure.</summary>
    public class UiExtenderNoticeTests
    {
        [Fact]
        public void Failure_NotYetShown_SelectsTheR_C3Sentence()
        {
            string notice = UiExtenderNotice.Select(true, false);

            Assert.Equal(UiExtenderNotice.Sentence, notice);
            Assert.Contains("Smithy overview window are off", notice);
            Assert.Contains("'Smelt and refine automatically' in the town menu still works.", notice);
        }

        [Fact]
        public void TheEnglishStringFileSaysExactlyTheSentence()
        {
            // The game shows the XML text under SmithingSuite_UiExtenderUnavailable (the code text is only its fallback).
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "ModuleData", "Languages", "std_smithingsuite_strings.xml")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            var text = XDocument.Load(Path.Combine(dir.FullName, "src", "ModuleData", "Languages", "std_smithingsuite_strings.xml"))
                .Descendants("string").Where(e => (string)e.Attribute("id") == "SmithingSuite_UiExtenderUnavailable")
                .Select(e => (string)e.Attribute("text")).SingleOrDefault();

            Assert.Equal(UiExtenderNotice.Sentence, text);
        }

        [Fact]
        public void Failure_AlreadyShown_SelectsNothing()
        {
            Assert.Null(UiExtenderNotice.Select(true, true));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NoFailure_SelectsNothing(bool alreadyShown)
        {
            Assert.Null(UiExtenderNotice.Select(false, alreadyShown));
        }
    }
}
