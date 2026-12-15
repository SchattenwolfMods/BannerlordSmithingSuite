using System.Globalization;
using System.Linq;
using System.Text;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// A stable string over exactly the facts a preview depends on: per smith the id, stamina, both
    /// energy costs and every refine formula (plans address formulas by index, so a reshuffled
    /// list must count as changed); per stack its key, count, lock and full smelt output; and all
    /// nine material counts. <see cref="SmithingRun.Execute(ISmithingConnector, RunPreview, ISmithingTrace)"/>
    /// compares the live fingerprint with the preview's, so a plan is never executed against a
    /// world that is not the one it was computed for (D4). Smith order is intentionally
    /// significant (the planners break ties by roster order); stacks are sorted by key, so the
    /// roster's enumeration order cannot cause a false "changed".
    /// </summary>
    public static class RunFingerprint
    {
        public static string Of(RunState state)
        {
            var text = new StringBuilder();
            foreach (SmithSnapshot smith in state.Smiths)
            {
                text.Append("S|").Append(smith.HeroId).Append('|')
                    .Append(smith.Stamina.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(smith.SmeltEnergyCost.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(smith.RefineEnergyCost.ToString(CultureInfo.InvariantCulture));
                foreach (RefineFormulaSnapshot f in smith.RefineFormulas)
                {
                    text.Append("|F").Append(Join(f.FormulaIndex, f.Input1, f.Input1Count, f.Input2, f.Input2Count,
                        f.Output, f.OutputCount, f.Output2, f.Output2Count));
                }

                text.Append('\n');
            }

            foreach (SmeltCandidate stack in state.Candidates.OrderBy(c => c.StackKey, System.StringComparer.Ordinal))
            {
                text.Append("I|").Append(stack.StackKey).Append('|')
                    .Append(stack.Count.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(stack.IsLocked ? 'L' : '-').Append('|')
                    .Append(Join(stack.Output.ToArray())).Append('\n');
            }

            text.Append("M");
            for (int material = 0; material < 9; material++)
            {
                text.Append('|').Append(state.Stock.Get(material).ToString(CultureInfo.InvariantCulture));
            }

            return text.ToString();
        }

        private static string Join(params int[] values)
        {
            return string.Join(",", values.Select(v => v.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
