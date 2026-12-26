using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Xml.XPath;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Guards the advisor's two buttons: a third row under Undo/Redo on a plate that continues vanilla's part tab box.
    /// The plate only fits if the box keeps its place, size and sprite, so those are checked against the game file too.
    /// </summary>
    public class AdvisorPanelPrefabTests
    {
        private static string Read(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI", "Prefabs")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, Path.Combine(parts)));
        }

        private static XElement Root()
        {
            return XDocument.Parse(Read("src", "UI", "Prefabs", "AdvisorButtons.xml")).Root;
        }

        private static string Value(XElement e, string name)
        {
            return (string)e.Attribute(name);
        }

        private static int Number(XElement e, string name)
        {
            return e.Attribute(name) == null ? 0 : (int)e.Attribute(name);
        }

        private static XElement ById(string id)
        {
            return Root().DescendantsAndSelf().Single(e => Value(e, "Id") == id);
        }

        /// <summary>The XPath of the patch, read from its source so test and patch cannot drift apart.</summary>
        private static string PatchXPath()
        {
            string source = Read("src", "UI", "AdvisorPrefabExtensions.cs");
            int cls = source.IndexOf("class AdvisorButtonsPrefab", StringComparison.Ordinal);
            Assert.True(cls > 0, "AdvisorButtonsPrefab not found");
            const string marker = "[PrefabExtension(\"Crafting\", \"";
            int start = source.LastIndexOf(marker, cls, StringComparison.Ordinal) + marker.Length;
            return source.Substring(start, source.IndexOf('"', start) - start);
        }

        private static XElement VanillaBox()
        {
            string file = Path.Combine(GameAssets.GamePath(), "Modules", "SandBox", "GUI", "Prefabs", "Crafting", "Crafting.xml");
            return Assert.Single(XDocument.Load(file).XPathSelectElements(PatchXPath()));
        }

        [Fact]
        public void The_popup_is_gone()
        {
            string patches = Read("src", "UI", "AdvisorPrefabExtensions.cs");
            string project = Read("src", "SmithingSuite.csproj");

            Assert.DoesNotContain("AdvisorPopup", patches + project);
            Assert.DoesNotContain("AdvisorTriggerButton", patches + project);
            Assert.Contains("UI\\Prefabs\\AdvisorButtons.xml;", project);
            Assert.Contains("<Content Include=\"UI\\Prefabs\\AdvisorButtons.xml\">", project);
        }

        [GameInstallFact]
        public void The_patch_anchor_matches_exactly_the_part_tab_box()
        {
            Assert.Equal("Crafting\\left_panel_crafting", Value(VanillaBox(), "Sprite"));
        }

        [GameInstallFact]
        public void The_plate_continues_the_vanilla_box()
        {
            XElement box = VanillaBox();
            XElement plate = Root();
            XElement sprite = plate.Descendants("Widget").Single(e => Value(e, "Sprite") == Value(box, "Sprite"));

            foreach (string same in new[] { "HorizontalAlignment", "VerticalAlignment", "PositionXOffset", "SuggestedWidth", "IsVisible", "DoNotUseCustomScaleAndChildren" })
            {
                Assert.Equal(Value(box, same), Value(plate, same));
            }

            // The sprite keeps its size, so the visible part is not stretched.
            Assert.Equal(Value(box, "SuggestedWidth"), Value(sprite, "SuggestedWidth"));
            Assert.Equal(Value(box, "SuggestedHeight"), Value(sprite, "SuggestedHeight"));

            // Both are centred: top = centre + offset - height / 2.
            double boxBottom = Number(box, "PositionYOffset") + Number(box, "SuggestedHeight") / 2.0;
            double plateTop = Number(plate, "PositionYOffset") - Number(plate, "SuggestedHeight") / 2.0;
            double plateBottom = Number(plate, "PositionYOffset") + Number(plate, "SuggestedHeight") / 2.0;
            Assert.True(plateTop < boxBottom, "gap between the box and the plate");
            Assert.True(plateBottom > boxBottom, "the plate adds no height");
        }

        [GameInstallFact]
        public void The_buttons_line_up_with_the_vanilla_ones_and_keep_their_gap()
        {
            XElement box = VanillaBox();
            XElement vanillaRow = box.Descendants("Widget").Single(e => Value(e, "Id") == "ControlButtons");
            XElement[] vanilla = vanillaRow.Element("Children").Elements("ButtonWidget").ToArray();
            XElement left = ById("SmithingSuiteAdvisorSuggestWrapper");
            XElement right = ById("SmithingSuiteAdvisorContextButton");

            Assert.Equal(Value(vanillaRow, "MarginRight"), Value(ById("SmithingSuiteAdvisorButtons"), "MarginRight"));
            Assert.Contains(vanilla, b => Value(b, "HorizontalAlignment") == "Left" && Value(b, "MarginLeft") == Value(left, "MarginLeft"));
            Assert.Contains(vanilla, b => Value(b, "HorizontalAlignment") == "Right" && Value(b, "MarginRight") == Value(right, "MarginRight"));

            // Vanilla's rows are 50 apart (MarginBottom 85 and 35, height 40); the new row continues that.
            double boxBottom = Number(box, "PositionYOffset") + Number(box, "SuggestedHeight") / 2.0;
            double undoBottom = boxBottom - vanilla.Min(b => Number(b, "MarginBottom"));
            double plateBottom = Number(Root(), "PositionYOffset") + Number(Root(), "SuggestedHeight") / 2.0;
            foreach (XElement button in new[] { left, right })
            {
                Assert.Equal(10, plateBottom - Number(button, "MarginBottom") - Number(button, "SuggestedHeight") - undoBottom);
            }
        }

        [Fact]
        public void The_buttons_lie_inside_the_plate()
        {
            // Gauntlet looks for clicks only inside the parent's area: a button hanging out of the plate would be dead.
            foreach (XElement button in new[] { ById("SmithingSuiteAdvisorSuggestWrapper"), ById("SmithingSuiteAdvisorContextButton"), ById("SmithingSuiteAdvisorLimitToggle") })
            {
                Assert.True(Number(button, "MarginBottom") + Number(button, "SuggestedHeight") <= Number(Root(), "SuggestedHeight"));
                Assert.Null(button.Attribute("PositionXOffset"));
                Assert.Null(button.Attribute("PositionYOffset"));
            }
        }

        [Fact]
        public void The_background_and_hints_swallow_no_clicks()
        {
            XElement background = Root().Descendants("Widget").Single(e => Value(e, "ClipContents") == "true");

            Assert.All(background.DescendantsAndSelf("Widget"), e => Assert.Equal("true", Value(e, "DoNotAcceptEvents")));
            Assert.All(Root().Descendants("HintWidget"), e => Assert.Equal("true", Value(e, "DoNotAcceptEvents")));
        }

        [Fact]
        public void The_greyed_suggest_button_still_explains_itself()
        {
            // A disabled widget gets no hover, so the always enabled wrapper carries the same tooltip.
            XElement wrapper = ById("SmithingSuiteAdvisorSuggestWrapper");
            XElement button = ById("SmithingSuiteAdvisorSuggestButton");

            Assert.Null(wrapper.Attribute("IsEnabled"));
            Assert.Equal("@AdvisorCanSuggest", Value(button, "IsEnabled"));
            Assert.Equal(Value(wrapper, "Id"), Value(button.Parent.Parent, "Id"));
            foreach (XElement parent in new[] { wrapper, button })
            {
                XElement hint = Assert.Single(parent.Element("Children").Elements("HintWidget"));
                Assert.Equal("{AdvisorSuggestHint}", Value(hint, "DataSource"));
            }
        }

        [Fact]
        public void The_buttons_carry_icons_and_no_text()
        {
            Assert.DoesNotContain(Root().DescendantsAndSelf(), e => Value(e, "Text") != null && !Value(e, "Text").StartsWith("@"));

            Dictionary<string, string[]> toggles = Root().Descendants("Widget")
                .Where(e => e.Attribute("IsVisible") != null || e.Attribute("IsHidden") != null)
                .GroupBy(e => Value(e, "IsVisible") ?? Value(e, "IsHidden"))
                .ToDictionary(g => g.Key, g => g.Select(e => e.Attribute("IsVisible") != null ? "visible" : "hidden").OrderBy(x => x).ToArray());
            // One of each pair always shows: foot or horse, bright or dimmed star.
            Assert.Equal(new[] { "hidden", "visible" }, toggles["@AdvisorIsMounted"]);
            Assert.Equal(new[] { "hidden", "visible" }, toggles["@AdvisorCanSuggest"]);
        }

        [Fact]
        public void The_search_progress_sits_under_the_buttons_only_while_searching()
        {
            XElement progress = ById("SmithingSuiteAdvisorProgress");

            Assert.Equal("@AdvisorIsSearching", Value(progress, "IsVisible"));
            Assert.All(progress.DescendantsAndSelf().Where(e => e.Name != "Children"), e => Assert.Equal("true", Value(e, "DoNotAcceptEvents")));
            Assert.Equal(new[] { "@AdvisorProgressLine" }, progress.Descendants("TextWidget").Select(e => Value(e, "Text")));
            // Below the button row, inside the plate and above its drawn lower rim: the sprite's rim and the
            // transparent strip under it take the lowest 22 units (measured on a rig screenshot).
            Assert.Equal("Bottom", Value(progress, "VerticalAlignment"));
            Assert.True(Number(progress, "MarginBottom") >= 22, "the progress line lies on the frame's rim");
            Assert.True(Number(progress, "SuggestedHeight") >= 16, "no room for a line of text");
            Assert.True(Number(progress, "MarginBottom") + Number(progress, "SuggestedHeight")
                <= Number(ById("SmithingSuiteAdvisorContextButton"), "MarginBottom"));
        }

        [Fact]
        public void The_active_mode_is_written_where_the_progress_is_whenever_no_search_runs()
        {
            XElement mode = ById("SmithingSuiteAdvisorModeLine");
            XElement progress = ById("SmithingSuiteAdvisorProgress");

            Assert.Equal("@AdvisorIsSearching", Value(mode, "IsHidden"));
            Assert.All(mode.DescendantsAndSelf().Where(e => e.Name != "Children"), e => Assert.Equal("true", Value(e, "DoNotAcceptEvents")));
            Assert.Equal(new[] { "@AdvisorModeLine" }, mode.Descendants("TextWidget").Select(e => Value(e, "Text")));
            foreach (string place in new[] { "DataSource", "WidthSizePolicy", "HeightSizePolicy", "SuggestedHeight", "VerticalAlignment", "MarginBottom" })
            {
                Assert.Equal(Value(progress, place), Value(mode, place));
            }
        }

        [Fact]
        public void The_craftable_only_switch_is_a_checkbox_with_a_label_between_the_rim_and_the_mode_line()
        {
            XElement toggle = ById("SmithingSuiteAdvisorLimitToggle");

            Assert.Equal("ExecuteToggleOnlyCraftable", Value(toggle, "Command.Click"));
            Assert.Equal("{WeaponDesign}", Value(ById("SmithingSuiteAdvisorButtons"), "DataSource"));
            Assert.Equal(Value(ById("SmithingSuiteAdvisorButtons"), "Id"), Value(toggle.Parent.Parent, "Id"));
            XElement box = toggle.Descendants("BrushWidget").Single(e => Value(e, "Brush") == "Crafting.Checkbox.Empty.Button");
            XElement tick = Assert.Single(box.Descendants("ImageWidget"));
            Assert.Equal("Crafting.Checkbox.Full.Button", Value(tick, "Brush"));
            Assert.Equal("@AdvisorOnlyCraftable", Value(tick, "IsVisible"));
            Assert.Equal(new[] { "@AdvisorOnlyCraftableText" }, toggle.Descendants("TextWidget").Select(e => Value(e, "Text")));
            Assert.Equal("{AdvisorLimitHint}", Value(Assert.Single(toggle.Descendants("HintWidget")), "DataSource"));
            Assert.True(Number(toggle, "MarginBottom") >= 22, "the switch lies on the frame's rim");
            Assert.True(Number(toggle, "MarginBottom") + Number(toggle, "SuggestedHeight")
                <= Number(ById("SmithingSuiteAdvisorModeLine"), "MarginBottom"), "the switch overlaps the mode line");
            Assert.Equal("2", Value(toggle, "GamepadNavigationIndex"));
        }

        [Fact]
        public void The_gamepad_reaches_both_buttons()
        {
            XElement scope = Assert.Single(Root().Descendants("NavigationScopeTargeter"));

            Assert.Equal("..\\SmithingSuiteAdvisorButtons", Value(scope, "ScopeParent"));
            Assert.Equal("Horizontal", Value(scope, "ScopeMovements"));
            Assert.Equal("0", Value(ById("SmithingSuiteAdvisorSuggestButton"), "GamepadNavigationIndex"));
            Assert.Equal("1", Value(ById("SmithingSuiteAdvisorContextButton"), "GamepadNavigationIndex"));
        }
    }
}
