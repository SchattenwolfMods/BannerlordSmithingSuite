using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Gauntlet (v1.5.7, verified by decompile of Widget.OnMeasure, DefaultLayout and StackLayout.MeasureLinear) measures
    /// the children of a CoverChildren widget with the space offered to that widget, and a StretchToParent child takes
    /// all of it. A CoverChildren widget with a stretching child (typically a HintWidget tooltip overlay) therefore grows
    /// to the whole offered space on that axis instead of wrapping its content. The classic symptom: the parent inflates and a
    /// StackLayout gives the remaining rows no height, so they are drawn below or beside the popup frame.
    /// A missing WidthSizePolicy/HeightSizePolicy attribute is Fixed, not StretchToParent: verified by decompiling
    /// TaleWorlds.GauntletUI.BaseTypes.Widget (1.5.7): the fields _widthSizePolicy/_heightSizePolicy have no initializer and the
    /// constructor never assigns them, so they hold default(SizePolicy) = Fixed (enum order Fixed, StretchToParent, CoverChildren).
    /// The checker therefore reads only explicit attributes.
    /// Rule: on each axis, a CoverChildren widget without a Max size must not have a child that stretches on that axis,
    /// directly or through a CoverChildren child that does.
    /// </summary>
    public class PrefabCoverStretchTests
    {
        private static readonly string[] Axes = { "Width", "Height" };

        internal static List<string> FindCoverStretch(string file, string xml)
        {
            var problems = new List<string>();
            XDocument doc = XDocument.Parse(xml, LoadOptions.SetLineInfo);
            foreach (string axis in Axes)
            {
                // Standalone movies are wrapped in Prefab/Window; the insertion fragments are the widget itself.
                IEnumerable<XElement> tops = doc.Root.Name.LocalName == "Prefab" ? WidgetChildren(doc.Root) : new[] { doc.Root };
                foreach (XElement top in tops)
                {
                    Fills(file, top, axis, problems);
                }
            }

            return problems;
        }

        /// <summary>True when the widget ends up as large as the space offered to it on the axis.</summary>
        private static bool Fills(string file, XElement widget, string axis, List<string> problems)
        {
            string policy = (string)widget.Attribute(axis + "SizePolicy");
            var stretching = new List<XElement>();
            foreach (XElement child in WidgetChildren(widget))
            {
                if (Fills(file, child, axis, problems))
                {
                    stretching.Add(child);
                }
            }

            if (policy == "StretchToParent")
            {
                return true;
            }

            if (policy == "CoverChildren" && widget.Attribute("Max" + axis) == null && stretching.Count > 0)
            {
                problems.Add(file + ": " + Describe(widget) + " covers its children on " + axis + " but "
                    + string.Join(", ", stretching.Select(Describe)) + " takes the whole offered " + axis
                    + ", so this widget grows to it as well (give the child or this widget a Fixed " + axis + ")");
                return true;
            }

            return false;
        }

        /// <summary>Widget elements below the element, looking through Children/ItemTemplate and the Prefab/Window shell.</summary>
        private static IEnumerable<XElement> WidgetChildren(XElement parent)
        {
            foreach (XElement child in parent.Elements())
            {
                string tag = child.Name.LocalName;
                if (tag == "Constants" || tag == "Parameters" || tag == "Variables" || tag == "VisualDefinitions")
                {
                    continue;
                }

                if (tag == "Children" || tag == "ItemTemplate" || tag == "Window")
                {
                    foreach (XElement inner in WidgetChildren(child))
                    {
                        yield return inner;
                    }

                    continue;
                }

                yield return child;
            }
        }

        private static string Describe(XElement widget)
        {
            string name = (string)widget.Attribute("Id") ?? (string)widget.Attribute("DataSource") ?? (string)widget.Attribute("Text");
            return widget.Name.LocalName + (name == null ? string.Empty : " " + name)
                + " (line " + ((System.Xml.IXmlLineInfo)widget).LineNumber + ")";
        }

        // Justified exceptions: (file, text the problem line must contain) -> why it is safe. Empty unless a hit is proven harmless.
        private static readonly Dictionary<string, string> Allowlist = new Dictionary<string, string>();

        private static bool Allowed(string file, string problem)
        {
            return Allowlist.Any(a => a.Key.StartsWith(file + "|", StringComparison.Ordinal) && problem.Contains(a.Key.Substring(file.Length + 1)));
        }

        [Fact]
        public void No_prefab_widget_covers_a_child_that_stretches_on_the_same_axis()
        {
            string dir = Path.Combine(RepoRoot(), "src", "UI", "Prefabs");
            string[] files = Directory.GetFiles(dir, "*.xml", SearchOption.AllDirectories);
            Assert.NotEmpty(files);

            var problems = new List<string>();
            foreach (string f in files.OrderBy(x => x, StringComparer.Ordinal))
            {
                string name = Path.GetFileName(f);
                problems.AddRange(FindCoverStretch(name, File.ReadAllText(f)).Where(p => !Allowed(name, p)));
            }

            Assert.True(problems.Count == 0, "CoverChildren widgets blown up by a stretching child:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }

        // S1: an insertion fragment whose ROOT stretches takes the size of the vanilla parent it is inserted into. That is only
        // safe when the parent is fixed-size or a screen-sized backdrop, so every such root needs a reason here; a new stretching
        // root without an entry fails. Entries that no longer match (file gone or root no longer stretching) fail too.
        private static readonly Dictionary<string, string> StretchingRootAllowlist = new Dictionary<string, string>
        {
            { "SmithingSuiteBulkHint.xml", "inserted into MainActionButtonWidget, which stretches over MainActionParent, a Fixed 355x50 widget (Crafting.xml:568, 1.5.7)" },
            { "AdvisorPopup.xml", "full-screen dim backdrop appended to CraftingScreenWidget (screen root); its content sits in a Fixed 700x720 centered container" }
        };

        internal static bool RootStretches(string xml)
        {
            XElement root = XDocument.Parse(xml).Root;
            return root.Name.LocalName != "Prefab"
                && ((string)root.Attribute("WidthSizePolicy") == "StretchToParent" || (string)root.Attribute("HeightSizePolicy") == "StretchToParent");
        }

        [Fact]
        public void Every_insertion_fragment_with_a_stretching_root_is_justified_in_the_allowlist()
        {
            string dir = Path.Combine(RepoRoot(), "src", "UI", "Prefabs");
            var stretching = new List<string>();
            foreach (string f in Directory.GetFiles(dir, "*.xml"))
            {
                if (RootStretches(File.ReadAllText(f)))
                {
                    stretching.Add(Path.GetFileName(f));
                }
            }

            string[] unlisted = stretching.Where(n => !StretchingRootAllowlist.ContainsKey(n)).ToArray();
            string[] stale = StretchingRootAllowlist.Keys.Where(n => !stretching.Contains(n)).ToArray();
            Assert.True(unlisted.Length == 0, "Fragment roots that stretch to their vanilla parent without an allowlist reason: " + string.Join(", ", unlisted));
            Assert.True(stale.Length == 0, "Allowlist entries that no longer match a stretching fragment root: " + string.Join(", ", stale));
        }

        [Fact]
        public void Root_check_flags_a_stretching_fragment_and_ignores_fixed_ones_and_prefab_shells()
        {
            Assert.True(RootStretches("<HintWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"Fixed\" />"));
            Assert.False(RootStretches("<Widget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"Fixed\" />"));
            Assert.False(RootStretches("<Widget />"));
            Assert.False(RootStretches("<Prefab><Window><Widget WidthSizePolicy=\"StretchToParent\" /></Window></Prefab>"));
        }

        [Fact]
        public void A_missing_size_policy_is_fixed_so_a_stretching_child_of_it_is_no_cover_problem()
        {
            // Gauntlet default is Fixed (see class remarks): this must not be reported.
            Assert.Empty(FindCoverStretch("x.xml", "<Widget><Children><HintWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\" /></Children></Widget>"));
        }

        [Fact]
        public void Checker_flags_a_chain_of_cover_children_ending_in_a_stretching_widget()
        {
            // S3: CoverChildren > CoverChildren > Stretch - the inner widget grows, so the outer one does as well.
            const string chain = "<Widget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"Fixed\"><Children>"
                + "<ListPanel WidthSizePolicy=\"CoverChildren\" HeightSizePolicy=\"CoverChildren\"><Children>"
                + "<Widget WidthSizePolicy=\"CoverChildren\" HeightSizePolicy=\"CoverChildren\"><Children>"
                + "<HintWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\" />"
                + "</Children></Widget></Children></ListPanel></Children></Widget>";
            List<string> problems = FindCoverStretch("x.xml", chain);
            Assert.Equal(4, problems.Count); // 2 widgets x 2 axes
            Assert.Contains(problems, p => p.Contains("ListPanel") && p.Contains("on Width"));
            Assert.Contains(problems, p => p.Contains("ListPanel") && p.Contains("on Height"));
        }

        [Fact]
        public void Checker_handles_an_insertion_fragment_whose_root_is_the_widget()
        {
            const string fragment = "<ListPanel WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"CoverChildren\"><Children>"
                + "<HintWidget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"StretchToParent\" /></Children></ListPanel>";
            Assert.Single(FindCoverStretch("fragment.xml", fragment));
        }

        [Fact]
        public void Checker_flags_the_overlay_shapes_and_accepts_the_safe_shapes()
        {
            // Tooltip overlay stretching inside a CoverChildren block, directly and one level down.
            const string tallBlock = "<Prefab><Window><Widget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"CoverChildren\"><Children>"
                + "<TextWidget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"CoverChildren\" />"
                + "<HintWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\" />"
                + "</Children></Widget></Window></Prefab>";
            const string wideRow = "<Prefab><Window><ListPanel WidthSizePolicy=\"CoverChildren\" HeightSizePolicy=\"Fixed\"><Children>"
                + "<Widget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\"><Children>"
                + "<HintWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\" /></Children></Widget>"
                + "</Children></ListPanel></Window></Prefab>";

            // Safe: fixed-size parent, fixed overlay on the covered axis, bounded CoverChildren, item templates of fixed rows.
            const string safe = "<Prefab><Window><Widget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\"><Children>"
                + "<Widget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"Fixed\"><Children><HintWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\" /></Children></Widget>"
                + "<Widget WidthSizePolicy=\"CoverChildren\" HeightSizePolicy=\"Fixed\"><Children>"
                + "<HintWidget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"StretchToParent\" /></Children></Widget>"
                + "<Widget WidthSizePolicy=\"CoverChildren\" MaxWidth=\"300\" HeightSizePolicy=\"Fixed\"><Children>"
                + "<TextWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\" /></Children></Widget>"
                + "<ListPanel WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"CoverChildren\"><ItemTemplate>"
                + "<Widget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"Fixed\" /></ItemTemplate></ListPanel>"
                + "</Children></Widget></Window></Prefab>";

            List<string> tall = FindCoverStretch("x.xml", tallBlock);
            Assert.Single(tall);
            Assert.Contains("on Height", tall[0]);

            List<string> wide = FindCoverStretch("x.xml", wideRow);
            Assert.Single(wide);
            Assert.Contains("ListPanel", wide[0]);
            Assert.Contains("on Width", wide[0]);

            Assert.Empty(FindCoverStretch("x.xml", safe));
        }

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, "src", "UI", "Prefabs")))
                {
                    return dir;
                }

                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }

            throw new InvalidOperationException("repo root not found from " + AppContext.BaseDirectory);
        }
    }
}
