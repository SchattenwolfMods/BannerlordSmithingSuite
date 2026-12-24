using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// T-0771: the smithy overview keeps eight elements (share slider, smith cards, plan list, material table,
    /// protected count, one status line, Close, Execute), clips none of them, and no text names a setting in a
    /// place where it no longer is. The UI layer is not compiled here, so this reads the prefab and the sources.
    /// </summary>
    public sealed class OverviewThinningTests
    {
        private const string English = "std_smithingsuite_strings.xml";
        private const string German = "std_smithingsuite_strings_de.xml";

        [Theory]
        [InlineData("SmeltShareSlider")]
        [InlineData("SmithList")]
        [InlineData("ActionList")]
        [InlineData("MaterialRows")]
        [InlineData("ProtectedText")]
        [InlineData("StatusText")]
        [InlineData("CloseButton")]
        [InlineData("ExecuteButton")]
        public void The_window_keeps_its_eight_elements(string id)
        {
            Assert.Single(Prefab().Descendants(), e => (string)e.Attribute("Id") == id);
        }

        [Theory]
        [InlineData("Id", "ReplanButton")]
        [InlineData("Id", "CornerCloseButton")]
        [InlineData("Id", "BlockedToggle")]
        [InlineData("Id", "BlockedList")]
        [InlineData("Id", "PlanStamina")]
        [InlineData("Id", "ReasonList")]
        [InlineData("Text", "@CostText")]
        [InlineData("Text", "@ReasonText")]
        public void The_window_has_dropped_the_other_elements(string attribute, string value)
        {
            Assert.DoesNotContain(Prefab().Descendants(), e => (string)e.Attribute(attribute) == value);
        }

        [Fact]
        public void No_fixed_field_shows_less_of_its_scroll_list_than_its_own_height()
        {
            IEnumerable<XElement> fields = Prefab().Descendants()
                .Where(e => (string)e.Attribute("HeightSizePolicy") == "Fixed" && e.Element("Children") != null)
                .Where(e => e.Element("Children").Elements().All(c => c.Name.LocalName == "ScrollablePanel" || c.Name.LocalName == "ScrollbarWidget"));

            List<string> clipped = fields
                .SelectMany(f => f.Element("Children").Elements("ScrollablePanel")
                    .Where(s => (string)s.Attribute("HeightSizePolicy") == "StretchToParent" && Number(s, "MarginTop") + Number(s, "MarginBottom") > 0)
                    .Select(s => (string)f.Attribute("Id")))
                .ToList();

            Assert.Empty(clipped);
        }

        [Fact]
        public void The_sidebar_holds_its_panels_without_clipping()
        {
            XElement sidebar = Prefab().Descendants().Single(e => (string)e.Attribute("Id") == "Sidebar");

            float used = sidebar.Element("Children").Elements()
                .Sum(c => float.Parse((string)c.Attribute("SuggestedHeight"), CultureInfo.InvariantCulture) + Number(c, "MarginTop") + Number(c, "MarginBottom"));

            Assert.True(used <= Number(sidebar, "SuggestedHeight"), "the sidebar's panels need " + used);
        }

        [Fact]
        public void The_run_button_runs_the_shown_plan_without_a_question()
        {
            Assert.DoesNotContain("ShowInquiry", Source("UI", "Overview", "SmithyOverviewVM.cs"));
        }

        [Theory]
        [InlineData(null, "why", false, "why")]
        [InlineData("", "why", true, "why")]
        [InlineData("done", "why", true, "done")]
        [InlineData("", null, true, "nothing")]
        [InlineData("", null, false, "")]
        public void The_status_is_one_line_the_run_result_before_the_most_important_reason(
            string runStatus, string topReason, bool planIsEmpty, string expected)
        {
            Assert.Equal(expected, OverviewFormat.StatusLine(runStatus, topReason, planIsEmpty, "nothing"));
        }

        [Theory]
        [InlineData("SmithingSuite_Bulk_StoppedReserve")]
        [InlineData("SmithingSuite_Bulk_StoppedReserveWood")]
        [InlineData("SmithingSuite_Bulk_StoppedReserveOre")]
        [InlineData("SmithingSuite_Overview_Gap_ReserveNote")]
        [InlineData("SmithingSuite_Overview_Gap_HardwoodReserveNote")]
        [InlineData("SmithingSuite_DesignMissing_HintIgnored")]
        public void Reserve_texts_point_to_the_settings_file_in_both_languages(string id)
        {
            Assert.Contains("settings file", Text(id, English));
            Assert.Contains("Einstellungsdatei", Text(id, German));
        }

        [Theory]
        [InlineData("SmithingSuite_Overview_SmeltShareHint")]
        [InlineData("SmithingSuite_Overview_Gap_ShareZero")]
        public void The_share_texts_name_no_second_place_to_set_it(string id)
        {
            Assert.DoesNotContain("mod option", Text(id, English));
            Assert.DoesNotContain("Mod-Option", Text(id, German));
        }

        [Fact]
        public void The_all_protected_line_points_to_no_list()
        {
            Assert.DoesNotContain("Protected stacks", Text("SmithingSuite_Overview_Gap_AllProtected", English));
            Assert.DoesNotContain("Geschützte Stapel", Text("SmithingSuite_Overview_Gap_AllProtected", German));
        }

        [Theory]
        [InlineData("SmithingSuite_Bulk_StoppedReserve")]
        [InlineData("SmithingSuite_Bulk_StoppedReserveWood")]
        [InlineData("SmithingSuite_Bulk_StoppedReserveOre")]
        [InlineData("SmithingSuite_Overview_Gap_ReserveNote")]
        [InlineData("SmithingSuite_Overview_Gap_HardwoodReserveNote")]
        [InlineData("SmithingSuite_Overview_Gap_ShareZero")]
        [InlineData("SmithingSuite_Overview_Gap_AllProtected")]
        [InlineData("SmithingSuite_Overview_SmeltShareHint")]
        [InlineData("SmithingSuite_Overview_BlockedHint")]
        [InlineData("SmithingSuite_Overview_SectionBlocked")]
        [InlineData("SmithingSuite_Overview_ExecuteHint")]
        [InlineData("SmithingSuite_DesignMissing_HintIgnored")]
        public void The_english_file_says_what_the_code_falls_back_to(string id)
        {
            string sources = string.Concat(
                Source("UI", "BulkActionMixin.cs"),
                Source("UI", "DesignMissingMixin.cs"),
                Source("UI", "Overview", "OverviewTextRenderer.cs"));

            Assert.Contains("\"{=" + id + "}" + Text(id, English) + "\"", sources);
        }

        [Theory]
        [InlineData("Replan")]
        [InlineData("ReplanHint")]
        [InlineData("ConfirmTitle")]
        [InlineData("ConfirmText")]
        [InlineData("PlanStamina")]
        [InlineData("PlanStaminaHint")]
        [InlineData("Cost")]
        [InlineData("ReasonCharcoal")]
        [InlineData("ReasonUnknown")]
        [InlineData("BlockedShow")]
        [InlineData("BlockedHide")]
        [InlineData("BlockedToggleHint")]
        [InlineData("BlockLocked")]
        [InlineData("BlockValue")]
        [InlineData("NoBlocked")]
        public void Texts_of_removed_elements_are_gone_from_both_languages(string name)
        {
            string id = "id=\"SmithingSuite_Overview_" + name + "\"";

            Assert.DoesNotContain(id, Source("ModuleData", "Languages", English));
            Assert.DoesNotContain(id, Source("ModuleData", "Languages", "DE", German));
        }

        private static float Number(XElement element, string attribute)
        {
            string value = (string)element.Attribute(attribute);
            return value == null ? 0f : float.Parse(value, CultureInfo.InvariantCulture);
        }

        private static XDocument Prefab()
        {
            return XDocument.Parse(Source("UI", "Prefabs", "SmithingSuiteOverview.xml"));
        }

        private static string Text(string id, string language)
        {
            string xml = language == German
                ? Source("ModuleData", "Languages", "DE", German)
                : Source("ModuleData", "Languages", English);
            return XDocument.Parse(xml).Descendants("string")
                .Where(e => (string)e.Attribute("id") == id)
                .Select(e => (string)e.Attribute("text")).Single();
        }

        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, "src", Path.Combine(parts)));
        }
    }
}
