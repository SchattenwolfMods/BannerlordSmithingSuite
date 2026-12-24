using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// Checks a "{=id}English" chat text of the code against the two language files.
    internal static class ChatNoticeTexts
    {
        public static void AssertInBothLanguages(string marked)
        {
            Assert.NotNull(marked);
            Match match = Regex.Match(marked, @"^\{=(\w+)\}(.+)$");
            Assert.True(match.Success, "no {=id} marker: " + marked);
            string id = match.Groups[1].Value;
            Assert.Equal(match.Groups[2].Value, Text(Path.Combine("std_smithingsuite_strings.xml"), id));
            string german = Text(Path.Combine("DE", "std_smithingsuite_strings_de.xml"), id);
            Assert.False(string.IsNullOrWhiteSpace(german));
            Assert.NotEqual(match.Groups[2].Value, german);
        }

        private static string Text(string file, string id)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "ModuleData", "Languages")))
                dir = dir.Parent;

            Assert.NotNull(dir);
            XDocument xml = XDocument.Load(Path.Combine(dir.FullName, "src", "ModuleData", "Languages", file));
            XElement entry = xml.Descendants("string").SingleOrDefault(e => (string)e.Attribute("id") == id);
            Assert.True(entry != null, id + " is missing in " + file);
            return (string)entry.Attribute("text");
        }
    }
}
