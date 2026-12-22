using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>T-0739 S8 (PRINZIPIEN 11): data rows of the smithy overview are at least 36 high, no explain paragraph in the header.</summary>
    public class PrefabOverviewLayoutTests
    {
        [Theory]
        [InlineData("SmithRow", 36)]
        [InlineData("PhaseRow", 36)]
        [InlineData("ActionRow", 36)]
        [InlineData("MaterialHeaderRow", 36)]
        [InlineData("MaterialRow", 36)]
        [InlineData("BlockedRow", 36)]
        [InlineData("BlockedToggle", 40)]
        public void Data_rows_are_high_enough(string id, int minimum)
        {
            List<XElement> rows = Prefab().Descendants().Where(e => (string)e.Attribute("Id") == id).ToList();

            XElement row = Assert.Single(rows);
            // A Fixed row declares its height, a row that grows with wrapped text declares a floor.
            string attribute = (string)row.Attribute("HeightSizePolicy") == "Fixed" ? "SuggestedHeight" : "MinHeight";
            Assert.True(row.Attribute(attribute) != null, id + " has no " + attribute);
            Assert.True(float.Parse((string)row.Attribute(attribute), CultureInfo.InvariantCulture) >= minimum, id + " is lower than " + minimum);
        }

        [Fact]
        public void The_explanation_is_a_hint_not_a_header_paragraph()
        {
            XDocument prefab = Prefab();

            Assert.DoesNotContain(prefab.Descendants(), e => (string)e.Attribute("Id") == "OverviewExplain" || (string)e.Attribute("Text") == "@ExplainText");
            Assert.Single(prefab.Descendants("HintWidget"), e => (string)e.Attribute("DataSource") == "{ExplainHint}");
        }

        [Theory]
        [InlineData("SmithingSuiteOverview.xml", "HeaderPanel")]
        [InlineData("SmithingSuiteOverview.xml", "SmithSection")]
        [InlineData("SmithingSuiteOverview.xml", "ActionSection")]
        [InlineData("SmithingSuiteOverview.xml", "MaterialPanel")]
        [InlineData("SmithingSuiteOverview.xml", "BlockedPanel")]
        [InlineData("SmithingSuiteOverview.xml", "StatusPanel")]
        [InlineData("AdvisorPopup.xml", "AdvisorStatPanel")]
        [InlineData("AdvisorPopup.xml", "AdvisorExplanationPanel")]
        public void Sections_are_framed_panels(string file, string id)
        {
            XElement panel = Assert.Single(Prefab(file).Descendants(), e => (string)e.Attribute("Id") == id);

            Assert.Equal("Frame1_canvas", (string)panel.Attribute("Sprite"));
            XElement frame = Assert.Single(panel.Element("Children").Elements(), e => (string)e.Attribute("Sprite") == "frame_small_9");
            Assert.Equal("true", (string)frame.Attribute("DoNotAcceptEvents"));
        }

        [Theory]
        [InlineData("SmithingSuiteOverview.xml", "ActionPlate", 1)]
        [InlineData("SmithingSuiteOverview.xml", "MaterialPlate", 1)]
        [InlineData("AdvisorPopup.xml", "AdvisorRowPlate", 1)]
        [InlineData("DesignMissingPanel.xml", "SmithingSuiteDesignMissingPlate", 1)]
        public void Entries_sit_on_the_vanilla_row_plate(string file, string id, int count)
        {
            List<XElement> plates = Prefab(file).Descendants().Where(e => (string)e.Attribute("Id") == id).ToList();

            Assert.Equal(count, plates.Count);
            Assert.All(plates, plate =>
            {
                Assert.Equal("BrushWidget", plate.Name.LocalName);
                Assert.Equal("Crafting.History.Tuple", (string)plate.Attribute("Brush"));
                Assert.Equal("true", (string)plate.Attribute("DoNotAcceptEvents"));
            });
        }

        [Fact]
        public void Protected_rows_sit_on_the_vanilla_row_plate()
        {
            XElement row = Prefab().Descendants().Single(e => (string)e.Attribute("Id") == "BlockedRow");

            XElement plate = row.Parent.Parent;
            Assert.Equal("Crafting.History.Tuple", (string)plate.Attribute("Brush"));
            Assert.Equal("true", (string)plate.Attribute("DoNotAcceptEvents"));
        }

        [Theory]
        [InlineData("MaterialHeaderRow")]
        [InlineData("PhaseRow")]
        public void Header_rows_have_a_solid_header_plate(string id)
        {
            XElement header = Prefab().Descendants().Single(e => (string)e.Attribute("Id") == id);

            Assert.Equal("BlankWhiteSquare_9", (string)header.Attribute("Sprite"));
            Assert.Single(header.Element("Children").Elements(), e => (string)e.Attribute("Sprite") == "WhiteFrame_9");
        }

        [Fact]
        public void The_smith_card_shows_a_portrait_in_the_rendered_ratio()
        {
            XElement card = Prefab().Descendants().Single(e => (string)e.Attribute("Id") == "SmithRow");
            XElement portrait = Assert.Single(card.Descendants("ImageIdentifierWidget"));

            float width = float.Parse((string)portrait.Attribute("SuggestedWidth"), CultureInfo.InvariantCulture);
            float height = float.Parse((string)portrait.Attribute("SuggestedHeight"), CultureInfo.InvariantCulture);
            Assert.InRange(width / height, 1.36f, 1.50f);
            Assert.Equal("{Portrait}", (string)portrait.Attribute("DataSource"));
        }

        private static XDocument Prefab(string name = "SmithingSuiteOverview.xml")
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                string file = Path.Combine(dir, "src", "UI", "Prefabs", name);
                if (File.Exists(file))
                {
                    return XDocument.Load(file);
                }

                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }

            throw new InvalidOperationException("repo root not found from " + AppContext.BaseDirectory);
        }
    }
}
