using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    public class WaitMenuToggleTests
    {
        private sealed class FakeStore : IWaitToggleStore
        {
            public bool Smithing { get; set; }

            public bool AlsoSmelt { get; set; }

            public int Saves { get; private set; }

            public bool Save()
            {
                Saves++;
                return true;
            }
        }

        [Theory]
        [InlineData(WaitToggle.Smithing, true, true, false, true)]
        [InlineData(WaitToggle.Smithing, true, true, true, true)]
        [InlineData(WaitToggle.AlsoSmelt, true, true, false, false)]
        [InlineData(WaitToggle.AlsoSmelt, true, true, true, true)]
        [InlineData(WaitToggle.Smithing, true, false, true, false)]
        [InlineData(WaitToggle.AlsoSmelt, true, false, true, false)]
        [InlineData(WaitToggle.Smithing, false, true, true, false)]
        public void EntriesShowOnlyInTownsAndSmeltOnlyWhileSmithingIsOn(
            WaitToggle which, bool hasSettings, bool inTown, bool smithingOn, bool expected)
        {
            Assert.Equal(expected, WaitMenuToggles.IsVisible(which, hasSettings, inTown, smithingOn));
        }

        [Theory]
        [InlineData(WaitToggle.Smithing, true, false)]
        [InlineData(WaitToggle.AlsoSmelt, false, true)]
        public void AClickFlipsOnlyItsOwnSwitchAndSavesIt(WaitToggle which, bool smithing, bool smelt)
        {
            var store = new FakeStore();

            Assert.True(WaitMenuToggles.Flip(store, which));
            Assert.Equal(smithing, store.Smithing);
            Assert.Equal(smelt, store.AlsoSmelt);

            WaitMenuToggles.Flip(store, which);
            Assert.False(store.Smithing);
            Assert.False(store.AlsoSmelt);
            Assert.Equal(2, store.Saves);
        }

        [Fact]
        public void SwitchingSmithingOnLeavesAStoredSmeltSwitchOff()
        {
            var store = new FakeStore { AlsoSmelt = true };

            WaitMenuToggles.Flip(store, WaitToggle.Smithing);

            Assert.True(store.Smithing);
            Assert.False(store.AlsoSmelt);
        }

        [Fact]
        public void SwitchingSmithingOffKeepsTheSmeltSwitch()
        {
            var store = new FakeStore { Smithing = true, AlsoSmelt = true };

            WaitMenuToggles.Flip(store, WaitToggle.Smithing);

            Assert.False(store.Smithing);
            Assert.True(store.AlsoSmelt);
        }

        [Theory]
        [InlineData(WaitToggle.Smithing)]
        [InlineData(WaitToggle.AlsoSmelt)]
        public void TooltipHasEnglishAndGermanEntries(WaitToggle which)
        {
            AssertMatchesXml(WaitMenuToggles.Tooltip(which));
        }

        [Theory]
        [InlineData(WaitToggle.Smithing, false)]
        [InlineData(WaitToggle.Smithing, true)]
        [InlineData(WaitToggle.AlsoSmelt, false)]
        [InlineData(WaitToggle.AlsoSmelt, true)]
        public void LabelHasEnglishAndGermanEntries(WaitToggle which, bool on)
        {
            string id = AssertMatchesXml(WaitMenuToggles.Label(which, on));
            Assert.NotEqual(Text("DE/std_smithingsuite_strings_de.xml", id), Text("std_smithingsuite_strings.xml", id));
        }

        [Fact]
        public void SmeltTooltipSaysItCannotBeUndone()
        {
            Assert.Contains("cannot be undone", WaitMenuToggles.Tooltip(WaitToggle.AlsoSmelt));
        }

        [Theory]
        [InlineData(WaitToggle.Smithing)]
        [InlineData(WaitToggle.AlsoSmelt)]
        public void TooltipNamesTheTownMenuOption(WaitToggle which)
        {
            string id = AssertMatchesXml(WaitMenuToggles.Tooltip(which));

            foreach (string file in new[] { "std_smithingsuite_strings.xml", "DE/std_smithingsuite_strings_de.xml" })
            {
                Assert.Contains("'" + Text(file, "SmithingSuite_Auto_MenuOption") + "'", Text(file, id));
            }
        }

        // "{=id}Fallback": the English XML text for id is the fallback and German has an entry. Returns the id.
        private static string AssertMatchesXml(string raw)
        {
            int end = raw.IndexOf('}');
            string id = raw.Substring(2, end - 2);
            Assert.Equal(raw.Substring(end + 1), Text("std_smithingsuite_strings.xml", id));
            Assert.False(string.IsNullOrWhiteSpace(Text("DE/std_smithingsuite_strings_de.xml", id)));
            return id;
        }

        private static string Text(string file, string id)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "ModuleData", "Languages")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            var xml = XDocument.Load(Path.Combine(dir.FullName, "src", "ModuleData", "Languages", file));
            return (string)xml.Descendants("string").Single(e => (string)e.Attribute("id") == id).Attribute("text");
        }
    }
}
