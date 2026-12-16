using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.GauntletUI.BaseTypes;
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
