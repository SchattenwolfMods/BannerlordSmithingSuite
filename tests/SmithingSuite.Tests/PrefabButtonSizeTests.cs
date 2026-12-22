using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// T-0739 button rule: every button keeps the native proportions of its brush sprite, buttons of one kind have
    /// one size and neighbours have an even gap. Sizes come from the game's sprite data and vanilla prefabs.
    /// </summary>
    public class PrefabButtonSizeTests
    {
        private const string Overview = "SmithingSuiteOverview.xml";
        private const string Advisor = "AdvisorPopup.xml";

        [Theory]
        // Popup.Cancel/Done.Button.NineGrid: every text button of the overview window is one kind, 300x64
        // (CampaignStartingOptionsAdvancedOptions.xml); single footer button 400x64 (FaceGen.xml), otherwise the
        // sprite size 251x64 (StdAssets\Popup\button_default, done_button).
        [InlineData(Overview, "ReplanButton", 300, 64)]
        [InlineData(Overview, "CloseButton", 300, 64)]
        [InlineData(Overview, "ExecuteButton", 300, 64)]
        [InlineData(Overview, "ExecuteWrapper", 300, 64)]
        [InlineData(Overview, "BlockedToggle", 300, 64)]
        [InlineData(Advisor, "AdvisorFooterCloseButton", 400, 64)]
        [InlineData("SmithingSuiteOverviewButton.xml", "SmithingSuiteOverviewButton", 251, 64)]
        [InlineData("SmithingSuiteOverviewButton.xml", "SmithingSuiteOverviewButtonWrapper", 251, 64)]
        // Crafting.Order.CraftingModeButton: Crafting\order_mode_button_default is 269x41.
        [InlineData(Advisor, "AdvisorSuggestButton", 269, 41)]
        [InlineData(Advisor, "AdvisorContextButton", 269, 41)]
        [InlineData(Advisor, "AdvisorApplyButton", 269, 41)]
        [InlineData(Advisor, "AdvisorSuggestWrapper", 269, 41)]
        [InlineData(Advisor, "AdvisorContextWrapper", 269, 41)]
        [InlineData(Advisor, "AdvisorApplyWrapper", 269, 41)]
        [InlineData("DesignMissingPanel.xml", "SmithingSuiteRefineMissingButton", 251, 64)]
        [InlineData("DesignMissingPanel.xml", "SmithingSuiteRefineMissingWrapper", 251, 64)]
        // Popup.CloseButton: the sprite size, StdAssets\close_button 84x84.
        [InlineData(Overview, "CornerCloseButton", 84, 84)]
        [InlineData(Advisor, "AdvisorCloseButton", 84, 84)]
        // StdAssets\checkbox_empty is 40x40.
        [InlineData(Overview, "StackToggle", 40, 40)]
        // standart_slider_knob is 38x64; the brush extends a 14x38 widget to exactly that.
        [InlineData(Overview, "SliderHandle", 14, 38)]
        // Crafting\reset_angle_default is 58x69.
        [InlineData("AdvisorTriggerButton.xml", "SmithingSuiteAdvisorButton", 58, 69)]
        public void Button_has_the_native_size(string file, string id, int width, int height)
        {
            XElement element = ById(file, id);

            Assert.Equal("Fixed", (string)element.Attribute("WidthSizePolicy"));
            Assert.Equal("Fixed", (string)element.Attribute("HeightSizePolicy"));
            Assert.Equal(width.ToString(), (string)element.Attribute("SuggestedWidth"));
            Assert.Equal(height.ToString(), (string)element.Attribute("SuggestedHeight"));
        }

        [Fact]
        public void No_button_is_left_out_of_the_size_list()
        {
            HashSet<string> listed = new HashSet<string>(typeof(PrefabButtonSizeTests)
                .GetMethod(nameof(Button_has_the_native_size))
                .GetCustomAttributesData()
                .Where(a => a.AttributeType == typeof(InlineDataAttribute))
                .Select(a => (string)((IReadOnlyList<System.Reflection.CustomAttributeTypedArgument>)a.ConstructorArguments[0].Value)[1].Value));

            // Not covered: SmithRow is a selectable list card, not a push button (see Smith_card_background_scales_cleanly).
            List<string> missing = Directory.GetFiles(PrefabFolder(), "*.xml")
                .SelectMany(f => XDocument.Load(f).Descendants())
                .Where(e => e.Name.LocalName == "ButtonWidget")
                .Select(e => (string)e.Attribute("Id"))
                .Where(id => id != "SmithRow" && !listed.Contains(id))
                .ToList();

            Assert.Empty(missing);
        }

        [Fact]
        public void Smith_card_background_scales_cleanly()
        {
            // Vanilla nine-grid card brush (order_popup_card_*_9): the frame keeps its borders at any size.
            XElement card = Directory.GetFiles(PrefabFolder(), "*.xml")
                .SelectMany(f => XDocument.Load(f).Descendants())
                .Single(e => (string)e.Attribute("Id") == "SmithRow");

            Assert.Equal("Crafting.Order.Card", (string)card.Attribute("Brush"));
        }

        [Fact]
        public void Neighbouring_buttons_have_an_even_gap()
        {
            Assert.Equal("8", (string)ById(Advisor, "AdvisorSuggestWrapper").Attribute("MarginBottom"));
            Assert.Equal("8", (string)ById(Advisor, "AdvisorApplyWrapper").Attribute("MarginTop"));
            Assert.Equal("VerticalTopToBottom", (string)ById(Advisor, "AdvisorButtonsTopRow").Attribute("StackLayout.LayoutMethod"));
            // The three footer buttons are one centred group with the same gap.
            Assert.Equal("50", (string)ById(Overview, "ReplanButton").Attribute("MarginRight"));
            Assert.Equal("50", (string)ById(Overview, "CloseButton").Attribute("MarginRight"));
            Assert.Equal("Center", (string)ById(Overview, "Footer").Attribute("HorizontalAlignment"));
            Assert.Equal(new[] { "ReplanButton", "CloseButton", "ExecuteWrapper" },
                ById(Overview, "Footer").Element("Children").Elements().Select(e => (string)e.Attribute("Id")));
        }

        private static XElement ById(string file, string id)
        {
            return XDocument.Load(Path.Combine(PrefabFolder(), file)).Descendants().Single(e => (string)e.Attribute("Id") == id);
        }

        private static string PrefabFolder()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI", "Prefabs")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return Path.Combine(dir.FullName, "src", "UI", "Prefabs");
        }
    }
}
