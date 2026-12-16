using System.Collections.Generic;
using System.Globalization;

namespace SmithingSuite.Logic
{
    public enum RefineWhyKind
    {
        /// <summary>Highest-tier goal: refined because it is the highest tier reachable.</summary>
        Highest,

        /// <summary>Balanced goal: raises a tier that is (or is needed for one that is) below target.</summary>
        Fill,

        /// <summary>Balanced goal: every reachable tier is at target; refined upward from the surplus.</summary>
        Surplus,

        /// <summary>Wood to charcoal (reserve and/or what planned steps need).</summary>
        Charcoal,

        /// <summary>Refined to cover what one weapon design is missing (SPEC-SLICE17).</summary>
        Design
    }

    /// <summary>
    /// The planner's reason for one refine action, as written to the proof log
    /// (SPEC-SLICE15 AC4): "why=fill tier=Iron2 have=3 target=10", "why=surplus", "why=highest",
    /// "why=charcoal reserve=5".
    /// </summary>
    public sealed class RefineWhy
    {
        public RefineWhyKind Kind { get; }

        /// <summary>Iron tier ordinal (1..6) for <see cref="RefineWhyKind.Fill"/>.</summary>
        public int Tier { get; }

        /// <summary>Stock of <see cref="Tier"/> before the action (Fill).</summary>
        public int Have { get; }

        /// <summary>Target of the tier (Fill) or the charcoal reserve (Charcoal).</summary>
        public int Target { get; }

        private RefineWhy(RefineWhyKind kind, int tier, int have, int target)
        {
            Kind = kind;
            Tier = tier;
            Have = have;
            Target = target;
        }

        public static readonly RefineWhy Highest = new RefineWhy(RefineWhyKind.Highest, 0, 0, 0);
        public static readonly RefineWhy Surplus = new RefineWhy(RefineWhyKind.Surplus, 0, 0, 0);

        public static RefineWhy Fill(int tier, int have, int target)
        {
            return new RefineWhy(RefineWhyKind.Fill, tier, have, target);
        }

        /// <summary>Design refine: <paramref name="material"/> is the design's missing material the step serves, <paramref name="missing"/> how many were missing.</summary>
        public static RefineWhy Design(int material, int missing)
        {
            return new RefineWhy(RefineWhyKind.Design, material, 0, missing);
        }

        public static RefineWhy Charcoal(int reserve)
        {
            return new RefineWhy(RefineWhyKind.Charcoal, 0, 0, reserve);
        }

        /// <summary>Identity for folding consecutive log lines: have changes with every action, so it is not part of it.</summary>
        public string FoldKey => Kind + ":" + Tier + ":" + (Kind == RefineWhyKind.Charcoal ? Target : 0);

        /// <summary>The key/value pairs after "why=" for <see cref="ProofFormat.Line"/>.</summary>
        internal void AppendTo(List<string> kv)
        {
            kv.Add("why");
            switch (Kind)
            {
                case RefineWhyKind.Fill:
                    kv.Add("fill");
                    kv.Add("tier");
                    kv.Add(MaterialNames.Name(Tier));
                    kv.Add("have");
                    kv.Add(Int(Have));
                    kv.Add("target");
                    kv.Add(Int(Target));
                    break;
                case RefineWhyKind.Charcoal:
                    kv.Add("charcoal");
                    kv.Add("reserve");
                    kv.Add(Int(Target));
                    break;
                case RefineWhyKind.Design:
                    kv.Add("design");
                    kv.Add("need");
                    kv.Add(MaterialNames.Name(Tier) + ":" + Int(Target));
                    break;
                case RefineWhyKind.Surplus:
                    kv.Add("surplus");
                    break;
                default:
                    kv.Add("highest");
                    break;
            }
        }

        private static string Int(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
