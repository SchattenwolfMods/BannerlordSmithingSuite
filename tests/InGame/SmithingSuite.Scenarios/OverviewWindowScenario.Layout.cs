using System.Collections.Generic;
using System.Linq;
using SmithingSuite.UI.Overview;
using TaleWorlds.GauntletUI.BaseTypes;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    // T-0739 S8 (PRINZIPIEN 11): measured row heights and panel rectangles of the live window.
    public sealed partial class OverviewWindowScenario
    {
        private const float MinRowHeight = 36f;
        private const float MinToggleHeight = 40f;
        private const string ToggleId = "StackToggle";

        private static readonly string[] DataRowIds = { "SmithRow", "PhaseRow", "ActionRow", "MaterialHeaderRow", "MaterialRow" };
        private static readonly string[] UpperPanelIds = { "HeaderPanel", "SmithSection", "ActionSection", "MaterialPanel", "ProtectedPanel" };
        private static readonly string[] LowerIds = { "StatusPanel", "CloseButton", "ExecuteWrapper" };

        // The explanation is a hint on the title; no paragraph in the header any more.
        private static void CheckExplainHint(IScenarioContext ctx, Widget root, SmithyOverviewVM vm)
        {
            Widget hint = root.FindChild("OverviewTitleHint", true);
            bool ok = hint != null && hint.IsRecursivelyVisible() && hint.Size.X > 0 && vm.ExplainHint != null
                && root.FindChild("OverviewExplain", true) == null;
            ctx.Check("texts.explain", ok, "the title carries the explanation as a hint and there is no explain paragraph",
                "hint " + (hint != null) + ", vm hint " + (vm.ExplainHint != null) + ", paragraph " + (root.FindChild("OverviewExplain", true) != null));
        }

        // Heights are compared in reference units (1920x1080): the measured size divided by the UI scale.
        private static void CheckLayout(IScenarioContext ctx, string prefix, Widget root)
        {
            var rows = new List<Widget>();
            CollectVisible(root, rows);
            var low = new List<string>();
            var measured = new Dictionary<string, float>();
            foreach (Widget row in rows)
            {
                float height = row.Size.Y / row.Context.CustomScale;
                float required = row.Id == ToggleId ? MinToggleHeight : MinRowHeight;
                float known;
                if (!measured.TryGetValue(row.Id, out known) || height < known)
                {
                    measured[row.Id] = height;
                }

                if (height < required - 0.5f)
                {
                    low.Add(row.Id + " " + height.ToString("0.0"));
                }
            }

            ctx.Check(prefix + ".row-heights", low.Count == 0 && measured.ContainsKey("MaterialRow") && measured.ContainsKey("SmithRow"),
                "visible data rows are at least " + MinRowHeight + " and the stack toggles at least " + MinToggleHeight + " reference units",
                (low.Count == 0 ? "ok" : "too low: " + string.Join(", ", low.Take(5))) + "; smallest "
                + string.Join(", ", measured.Select(m => m.Key + " " + m.Value.ToString("0.0"))));

            var overlaps = new List<string>();
            List<Widget> upper = UpperPanelIds.Select(id => root.FindChild(id, true)).Where(w => w != null).ToList();
            List<Widget> lower = LowerIds.Select(id => root.FindChild(id, true)).Where(w => w != null).ToList();
            for (int i = 0; i < upper.Count; i++)
            {
                overlaps.AddRange(lower.Concat(upper.Skip(i + 1)).Where(other => Overlap(upper[i], other)).Select(other => upper[i].Id + "/" + other.Id));
            }

            overlaps.AddRange(lower.Skip(1).Where(button => Overlap(lower[0], button)).Select(button => lower[0].Id + "/" + button.Id));
            ctx.Check(prefix + ".no-overlap", upper.Count == UpperPanelIds.Length && lower.Count == LowerIds.Length && overlaps.Count == 0,
                "panels, status block and footer buttons do not overlap", overlaps.Count == 0 ? upper.Count + "+" + lower.Count + " widgets" : string.Join(", ", overlaps));

            CheckPortraits(ctx, prefix, root);
            GeometryChecks.CheckWithin(ctx, prefix + ".close-inside-window", root.FindChild("CloseButton", true), root.FindChild("OverviewContainer", true));
            GeometryChecks.CheckInside(ctx, prefix + ".materials-inside", root.FindChild("MaterialPanel", true));
            GeometryChecks.CheckInside(ctx, prefix + ".protected-inside", root.FindChild("ProtectedPanel", true));
            Widget status = root.FindChild("StatusPanel", true);
            if (status != null && status.IsVisible)
            {
                GeometryChecks.CheckInside(ctx, prefix + ".status-inside", status);
            }
        }

        // PRINZIPIEN 11: the hero portraits keep the rendered ratio and have a picture.
        private static void CheckPortraits(IScenarioContext ctx, string prefix, Widget root)
        {
            var portraits = new List<Widget>();
            CollectById(root, "SmithPortrait", portraits);
            List<float> ratios = portraits.Select(p => p.Size.Y > 0 ? p.Size.X / p.Size.Y : 0f).ToList();
            // The widget type lives in an assembly this project does not reference.
            bool filled = portraits.All(p => !string.IsNullOrEmpty(p.GetType().GetProperty("ImageId")?.GetValue(p) as string));
            ctx.Check(prefix + ".portraits", portraits.Count > 0 && filled && ratios.All(r => r >= 1.36f && r <= 1.50f),
                "every smith card shows a portrait with width/height 1.36-1.50",
                portraits.Count + " portraits, filled " + filled + ", ratios " + string.Join(", ", ratios.Select(r => r.ToString("0.00"))));
        }

        private static void CollectById(Widget widget, string id, List<Widget> found)
        {
            if (!widget.IsVisible)
            {
                return;
            }

            if (widget.Id == id)
            {
                found.Add(widget);
            }

            for (int i = 0; i < widget.ChildCount; i++)
            {
                CollectById(widget.GetChild(i), id, found);
            }
        }

        private static void CollectVisible(Widget widget, List<Widget> found)
        {
            if (!widget.IsVisible)
            {
                return;
            }

            if (widget.Id == ToggleId || DataRowIds.Contains(widget.Id))
            {
                found.Add(widget);
            }

            for (int i = 0; i < widget.ChildCount; i++)
            {
                CollectVisible(widget.GetChild(i), found);
            }
        }

        private static bool Overlap(Widget a, Widget b)
        {
            if (!a.IsRecursivelyVisible() || !b.IsRecursivelyVisible())
            {
                return false;
            }

            float slack = GeometryChecks.Tolerance;
            return a.GlobalPosition.X + a.Size.X > b.GlobalPosition.X + slack && b.GlobalPosition.X + b.Size.X > a.GlobalPosition.X + slack
                && a.GlobalPosition.Y + a.Size.Y > b.GlobalPosition.Y + slack && b.GlobalPosition.Y + b.Size.Y > a.GlobalPosition.Y + slack;
        }
    }
}
