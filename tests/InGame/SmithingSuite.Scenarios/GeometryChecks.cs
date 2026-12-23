using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.GauntletUI.BaseTypes;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Resolution-independent layout checks (Slice 16 follow-up): the rig renders at one resolution only, but a player at 32:9
    /// has seen popups fall apart (content at the screen edge outside the frame). These checks compare rectangles, never
    /// pixels, so a widget whose position depends on the screen instead of its panel fails at any resolution.
    /// </summary>
    internal static class GeometryChecks
    {
        /// <summary>Slack for rounding of the layout (pixels).</summary>
        public const float Tolerance = 1f;

        private const int ReportLimit = 5;

        // src/UI/Prefabs/AdvisorButtons.xml
        public const string AdvisorPlateId = "SmithingSuiteAdvisorPanel";
        public const string AdvisorSuggestWrapperId = "SmithingSuiteAdvisorSuggestWrapper";
        public const string AdvisorSuggestId = "SmithingSuiteAdvisorSuggestButton";
        public const string AdvisorContextId = "SmithingSuiteAdvisorContextButton";

        /// <summary>
        /// Every visible descendant of <paramref name="from"/> (default: the panel's own descendants) must lie inside the global
        /// rectangle of <paramref name="panel"/>. Skipped on purpose: invisible and zero-size widgets; widgets with a negative
        /// margin (decorative frames and dividers that overhang their parent by design, as vanilla's frame_9); and everything below a
        /// widget that clips its contents (scroll lists: rows outside the viewport are scrolled away, the clip widget itself is checked).
        /// </summary>
        public static List<string> Offenders(Widget panel, Widget from = null)
        {
            var offenders = new List<string>();
            Widget start = from ?? panel;
            Walk(panel, start, ReferenceEquals(start, panel), offenders);
            return offenders;
        }

        private static void Walk(Widget panel, Widget widget, bool skipSelf, List<string> offenders)
        {
            if (!skipSelf)
            {
                if (!widget.IsVisible || widget.Size.X <= 0 || widget.Size.Y <= 0)
                {
                    return;
                }

                bool overhangsByDesign = widget.MarginLeft < 0 || widget.MarginTop < 0 || widget.MarginRight < 0 || widget.MarginBottom < 0;
                if (!overhangsByDesign && !Contains(panel, widget))
                {
                    offenders.Add(Name(widget) + " " + Rect(widget) + " outside " + Name(panel) + " " + Rect(panel));
                }

                if (widget.ClipContents)
                {
                    return;
                }
            }

            for (int i = 0; i < widget.ChildCount; i++)
            {
                Walk(panel, widget.GetChild(i), false, offenders);
            }
        }

        public static bool Contains(Widget outer, Widget inner)
        {
            float ol = outer.GlobalPosition.X, ot = outer.GlobalPosition.Y;
            float il = inner.GlobalPosition.X, it = inner.GlobalPosition.Y;
            return il >= ol - Tolerance && it >= ot - Tolerance
                && il + inner.Size.X <= ol + outer.Size.X + Tolerance
                && it + inner.Size.Y <= ot + outer.Size.Y + Tolerance;
        }

        /// <summary>One check "geometry.&lt;name&gt;": all visible descendants of <paramref name="panel"/> (or of <paramref name="from"/>) lie inside it.</summary>
        public static void CheckInside(IScenarioContext ctx, string checkId, Widget panel, Widget from = null)
        {
            if (panel == null)
            {
                ctx.Check(checkId, false, "the panel exists", "panel not found");
                return;
            }

            List<string> offenders = Offenders(panel, from);
            ctx.Check(checkId, offenders.Count == 0, "every visible element lies inside " + Name(panel) + " " + Rect(panel),
                offenders.Count == 0 ? "ok" : offenders.Count + " outside, first: " + string.Join("; ", offenders.Take(ReportLimit)));
        }

        /// <summary>One check: the single widget <paramref name="inner"/> lies inside <paramref name="outer"/>.</summary>
        public static void CheckWithin(IScenarioContext ctx, string checkId, Widget inner, Widget outer)
        {
            bool ok = inner != null && outer != null && Contains(outer, inner);
            ctx.Check(checkId, ok, (inner == null ? "widget" : Name(inner)) + " lies inside " + (outer == null ? "its panel" : Name(outer)),
                inner == null || outer == null ? "widget missing" : Name(inner) + " " + Rect(inner) + " vs " + Name(outer) + " " + Rect(outer));
        }

        /// <summary>
        /// Two checks on the advisor's buttons: their plate continues vanilla's part tab box downwards without a gap, and
        /// neither button overlaps any other visible button of the screen.
        /// <paramref name="root"/> is the crafting screen's root widget or any ancestor of it. A missing widget fails.
        /// </summary>
        public static void CheckAdvisorButtons(IScenarioContext ctx, string checkId, Widget root)
        {
            Widget plate = root.FindChild(AdvisorPlateId, true);
            Widget box = root.FindChild("ControlButtons", true)?.ParentWidget;
            if (plate == null || box == null)
            {
                ctx.Check(checkId, false, "the advisor plate and vanilla's part tab box exist",
                    "plate " + (plate != null) + ", box " + (box != null));
                return;
            }

            float boxBottom = box.GlobalPosition.Y + box.Size.Y;
            bool continues = Math.Abs(plate.GlobalPosition.X - box.GlobalPosition.X) <= Tolerance && Math.Abs(plate.Size.X - box.Size.X) <= Tolerance
                && plate.GlobalPosition.Y < boxBottom && plate.GlobalPosition.Y + plate.Size.Y > boxBottom;
            ctx.Check(checkId + "-continues-box", continues, "the plate has the box's left edge and width and extends it downwards",
                "plate " + Rect(plate) + ", box " + Rect(box));

            var problems = new List<string>();
            foreach (string id in new[] { AdvisorSuggestId, AdvisorContextId })
            {
                Widget button = root.FindChild(id, true);
                if (button == null)
                {
                    problems.Add(id + " missing");
                    continue;
                }

                problems.AddRange(root.GetAllChildrenRecursive()
                    .Where(w => w is ButtonWidget && w != button && w.IsRecursivelyVisible() && Intersects(button, w))
                    .Select(w => id + " " + Rect(button) + " on " + Name(w) + " " + Rect(w)));
            }

            ctx.Check(checkId + "-clear-of-buttons", problems.Count == 0, "the advisor buttons overlap no other button",
                problems.Count == 0 ? "ok" : string.Join("; ", problems.Take(ReportLimit)));
        }

        /// <summary>One check: a mouse press on the middle of the widget reaches it, by the engine's own hit test.</summary>
        public static void CheckHit(IScenarioContext ctx, string checkId, Widget target)
        {
            Widget hit = target == null ? null : UiClick.HitAt(target, UiClick.PointIn(target));
            ctx.Check(checkId, target != null && ReferenceEquals(hit, target), "a mouse press on " + (target == null ? "the widget" : Name(target)) + " reaches it",
                target == null ? "widget missing" : "hit " + UiClick.Describe(hit));
        }

        private static bool Intersects(Widget a, Widget b)
        {
            return a.GlobalPosition.X + a.Size.X > b.GlobalPosition.X + Tolerance && b.GlobalPosition.X + b.Size.X > a.GlobalPosition.X + Tolerance
                && a.GlobalPosition.Y + a.Size.Y > b.GlobalPosition.Y + Tolerance && b.GlobalPosition.Y + b.Size.Y > a.GlobalPosition.Y + Tolerance;
        }

        private static string Name(Widget w)
        {
            return string.IsNullOrEmpty(w.Id) ? w.GetType().Name : w.Id + "(" + w.GetType().Name + ")";
        }

        private static string Rect(Widget w)
        {
            return "[" + (int)w.GlobalPosition.X + "," + (int)w.GlobalPosition.Y + "," + (int)(w.GlobalPosition.X + w.Size.X) + "," + (int)(w.GlobalPosition.Y + w.Size.Y) + "]";
        }
    }
}
