using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>Guards the docked, non-modal advisor panel (T-0739): no scrim, its width and place, hidden outside forging.</summary>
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
            return XDocument.Parse(Read("src", "UI", "Prefabs", "AdvisorPopup.xml")).Root;
        }

        private static string Value(XElement e, string name)
        {
            return (string)e.Attribute(name);
        }

        [Fact]
        public void HasNoScrim()
        {
            Assert.DoesNotContain(Root().DescendantsAndSelf(), e => Value(e, "Sprite") == "BlankWhiteSquare_9");
        }

        [Fact]
        public void IsAFixedPanelLeftOfThePartTabs()
        {
            XElement root = Root();
            Assert.Equal("Fixed", Value(root, "WidthSizePolicy"));
            Assert.Equal("Fixed", Value(root, "HeightSizePolicy"));
            Assert.Equal("520", Value(root, "SuggestedWidth"));
            Assert.Equal("Right", Value(root, "HorizontalAlignment"));
            Assert.Equal("Center", Value(root, "VerticalAlignment"));
            // Vanilla's part tab box ends 660 and starts 800 reference units from the right edge.
            Assert.True(int.Parse(Value(root, "MarginRight")) >= 800);
            Assert.Equal("true", Value(root, "DoNotUseCustomScaleAndChildren"));
        }

        [Fact]
        public void HidesOutsideForgingAndBlocksClicksOnItsOwnAreaOnly()
        {
            XElement root = Root();
            Assert.Equal("@IsInCraftingMode", Value(root, "IsVisible"));
            XElement popup = root.Descendants("Widget").Single(e => Value(e, "Id") == "SmithingSuiteAdvisorPopup");
            Assert.Equal("{WeaponDesign}", Value(popup, "DataSource"));
            XElement container = popup.Descendants("Widget").Single(e => Value(e, "Id") == "AdvisorPopupContainer");
            Assert.Null(Value(popup, "DoNotAcceptEvents"));
            Assert.Null(Value(container, "DoNotAcceptEvents"));
        }

        [Fact]
        public void IsInsertedBelowTheVanillaPopups()
        {
            string source = Read("src", "UI", "AdvisorPrefabExtensions.cs");
            int start = source.IndexOf("class AdvisorPopupPrefab", StringComparison.Ordinal);
            int end = source.IndexOf("PopupFileName", start, StringComparison.Ordinal);
            Assert.Contains("Index => 0;", source.Substring(start, end - start));
        }
    }
}
