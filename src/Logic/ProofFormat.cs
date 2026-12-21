using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Engine-free formatting of the proof log: one line per decision or result,
    /// "[HH:mm:ss.fff] [PROOF] TAG key=value ...". Values containing whitespace or quotes are put in
    /// double quotes (inner quotes become apostrophes, line breaks become spaces), so every line stays
    /// one line and is easy to split. Lines carry game data only - no paths, no user or machine names.
    /// </summary>
    public static class ProofFormat
    {
        public const string ProofTag = "[PROOF]";

        /// <summary>"[ts] [PROOF] TAG k=v ..." from alternating keys and values; a trailing key without value is dropped.</summary>
        public static string Line(string timestamp, string tag, params string[] keyValues)
        {
            var text = new StringBuilder();
            text.Append('[').Append(timestamp).Append("] ").Append(ProofTag).Append(' ').Append(tag);
            for (int i = 0; keyValues != null && i + 1 < keyValues.Length; i += 2)
            {
                text.Append(' ').Append(keyValues[i]).Append('=').Append(Value(keyValues[i + 1]));
            }

            return text.ToString();
        }

        /// <summary>The value as it appears in a line: quoted when empty or when it holds whitespace or a quote.</summary>
        public static string Value(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "\"\"";
            }

            bool needsQuotes = false;
            var clean = new StringBuilder(value.Length + 2);
            foreach (char c in value)
            {
                if (c == '\r' || c == '\n' || c == '\t')
                {
                    clean.Append(' ');
                    needsQuotes = true;
                }
                else if (c == '"')
                {
                    clean.Append('\'');
                    needsQuotes = true;
                }
                else
                {
                    clean.Append(c);
                    needsQuotes = needsQuotes || char.IsWhiteSpace(c);
                }
            }

            return needsQuotes ? "\"" + clean + "\"" : clean.ToString();
        }

        /// <summary>Invariant rendering (no locale comma) for floats in a line.</summary>
        public static string Number(float value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        public static string OnOff(bool value)
        {
            return value ? "on" : "off";
        }

        /// <summary>"RUN source=menu-auto settlement=Epicrotea share=50 smiths="Arya 80/100, Bo 12/90" leftout=2 goal=balanced target=10 reserve=5".</summary>
        public static string RunStart(string timestamp, string source, string settlement, int sharePercent,
            IEnumerable<SmithSnapshot> smiths, int leftOutStacks, RefinePolicy policy = null, string need = null, int? reserve = null)
        {
            var list = new List<string>();
            foreach (SmithSnapshot smith in smiths ?? new SmithSnapshot[0])
            {
                list.Add(smith.Name + " " + Int(smith.Stamina) + "/" + Int(smith.MaxStamina));
            }

            var kv = new List<string>
            {
                "source", source, "settlement", settlement,
                "share", Int(sharePercent),
                "smiths", string.Join(", ", list),
                "leftout", Int(leftOutStacks),
            };

            if (policy != null)
            {
                kv.Add("goal");
                kv.Add(policy.Goal == RefineGoal.Balanced ? "balanced" : "highest");
                kv.Add("target");
                kv.Add(Int(policy.TargetPerTier));
                kv.Add("reserve");
                kv.Add(Int(policy.CharcoalReserve));
                kv.Add("curve");
                kv.Add(Int(policy.TierCurvePercent));
                kv.Add("woodres");
                kv.Add(Int(policy.HardwoodReserve));
                if (policy.OreReserve > 0)
                {
                    kv.Add("orereserve");
                    kv.Add(Int(policy.OreReserve));
                }

                kv.Add("targets");
                kv.Add(string.Join("/", Enumerable.Range(RefinePolicy.FirstIronTier, RefinePolicy.LastIronTier - RefinePolicy.FirstIronTier + 1).Select(tier => Int(policy.TargetFor(tier)))));
            }

            if (!string.IsNullOrEmpty(need))
            {
                kv.Add("need");
                kv.Add(need);
            }

            if (reserve.HasValue)
            {
                kv.Add("reserve");
                kv.Add(Int(reserve.Value));
            }

            return Line(timestamp, "RUN", kv.ToArray());
        }

        /// <summary>One grouped action line: "SMELT hero=Arya item="Iron Sword" x=3 stamina=80-&gt;65" (tag SMELT or REFINE).</summary>
        public static string ActionGroup(string timestamp, string tag, string hero, string what, int count, int staminaBefore, int staminaAfter,
            RefineWhy why = null)
        {
            var kv = new List<string>
            {
                "hero", hero, tag == "SMELT" ? "item" : "recipe", what,
                "x", Int(count),
                "stamina", Int(staminaBefore) + "->" + Int(staminaAfter),
            };

            if (why != null)
            {
                why.AppendTo(kv);
            }

            return Line(timestamp, tag, kv.ToArray());
        }

        /// <summary>
        /// One bulk action (Slice 16, D6): "BULK action=refine recipe="Wood 2 -> Charcoal 3" mode=ctrl asked=all done=4
        /// stop=materials stamina=80-&gt;56". <paramref name="what"/> is the recipe (refine) or the item (smelt).
        /// </summary>
        public static string Bulk(string timestamp, string action, string what, BulkModifier modifier, int done, BulkStop stop,
            int staminaBefore, int staminaAfter)
        {
            return Line(timestamp, "BULK", "action", action, action == "smelt" ? "item" : "recipe", what,
                "mode", BulkRepeat.ModeText(modifier),
                "asked", BulkRepeat.AskedText(modifier),
                "done", Int(done),
                "stop", BulkRepeat.StopCode(stop),
                "stamina", Int(staminaBefore) + "->" + Int(staminaAfter));
        }

        /// <summary>
        /// One hold run (Slice 18, D10): "HOLD action=craft design="Crafted Sword" done=3 stop=materials stamina=90-&gt;45".
        /// <paramref name="what"/> is the item (smelt), the recipe (refine) or the weapon design (craft).
        /// </summary>
        public static string Hold(string timestamp, HoldAction action, string what, int done, BulkStop stop, int staminaBefore, int staminaAfter)
        {
            return Line(timestamp, "HOLD", "action", HoldPolicy.ActionText(action), HoldPolicy.SubjectKey(action), what,
                "done", Int(done),
                "stop", BulkRepeat.StopCode(stop),
                "stamina", Int(staminaBefore) + "->" + Int(staminaAfter));
        }

        /// <summary>Stable codes for RUN-END reason=.</summary>
        public const string ReasonStale = "stale";
        public const string ReasonNothing = "nothing";
        public const string ReasonLeftOut = "left-out";
        public const string ReasonRefused = "refused";
        public const string ReasonFailed = "failed";
        public const string ReasonAborted = "aborted";

        /// <summary>
        /// The stable reason code of a run that did not end with a normal result, or null when it did.
        /// A null <paramref name="outcome"/> is a run whose execution threw (aborted); <paramref name="failed"/> is a
        /// failure after the outcome was known (reporting threw).
        /// </summary>
        public static string RunEndReason(RunOutcome outcome, bool failed, bool allOpenStacksLeftOut)
        {
            if (outcome == null)
            {
                return ReasonAborted;
            }

            if (outcome.IsStale)
            {
                return ReasonStale;
            }

            if (failed)
            {
                return ReasonFailed;
            }

            if (outcome.Report.NothingHappened)
            {
                return outcome.Report.RefusedActions > 0 ? ReasonRefused
                    : allOpenStacksLeftOut ? ReasonLeftOut : ReasonNothing;
            }

            return null;
        }

        /// <summary>
        /// "RUN-END smelted=3 refined=2 spent=40 planned=5 refused=0 mats=Iron2:10-&gt;12,Charcoal:4-&gt;3 reason=... note=...".
        /// <paramref name="reason"/> (stable code) and <paramref name="note"/> (the text the player saw) are written only
        /// when given; mats only when a material changed.
        /// </summary>
        public static string RunEnd(string timestamp, int smelted, int refined, int staminaSpent, int planned, int refused,
            MaterialStock before, MaterialStock after, string reason, string note)
        {
            var kv = new List<string>
            {
                "smelted", Int(smelted),
                "refined", Int(refined),
                "spent", Int(staminaSpent),
                "planned", Int(planned),
                "refused", Int(refused),
            };

            AddTail(kv, before, after, reason, note);
            return Line(timestamp, "RUN-END", kv.ToArray());
        }

        /// <summary>
        /// RUN-END of a run whose execution threw: "RUN-END aborted=yes smelted=2 refined=0 spent=20 mats=... reason=aborted note=...".
        /// The counts and the stamina are those of the actions performed before the failure (as in the SMELT/REFINE lines); mats is the measured
        /// stock change (the real effect on the party), when both stocks could be read.
        /// </summary>
        public static string RunEndAborted(string timestamp, int smelted, int refined, int staminaSpent,
            MaterialStock before, MaterialStock after, string note)
        {
            var kv = new List<string>
            {
                "aborted", "yes",
                "smelted", Int(smelted),
                "refined", Int(refined),
                "spent", Int(staminaSpent),
            };

            AddTail(kv, before, after, ReasonAborted, note);
            return Line(timestamp, "RUN-END", kv.ToArray());
        }

        /// <summary>
        /// One wait tick that did something: "WAIT day=5 hour=14 settlement=Epicrotea scope=refine stamina=80-&gt;20 refined=10 smelted=0
        /// mats=Iron2:3-&gt;9 ms=4 stop=done". <paramref name="stop"/> is done, cap, stale or error; mats only when a material changed.
        /// </summary>
        public static string WaitTick(string timestamp, int day, int hour, string settlement, WaitScope scope, int staminaBefore, int staminaAfter,
            int refined, int smelted, MaterialStock before, MaterialStock after, long ms, string stop)
        {
            var kv = new List<string>
            {
                "day", Int(day),
                "hour", Int(hour),
                "settlement", settlement,
                "scope", scope == WaitScope.RefineAndSmelt ? "refine+smelt" : "refine",
                "stamina", Int(staminaBefore) + "->" + Int(staminaAfter),
                "refined", Int(refined),
                "smelted", Int(smelted),
            };

            string changes = MaterialChanges(before, after);
            if (changes.Length > 0)
            {
                kv.Add("mats");
                kv.Add(changes);
            }

            kv.Add("ms");
            kv.Add(ms.ToString(CultureInfo.InvariantCulture));
            kv.Add("stop");
            kv.Add(stop);
            return Line(timestamp, "WAIT", kv.ToArray());
        }

        /// <summary>The end of a wait: "WAIT-END settlement=Epicrotea ticks=8 refined=41 smelted=0 spent=480 skips=nothing:5".</summary>
        public static string WaitEnd(string timestamp, string settlement, int ticks, int refined, int smelted, int staminaSpent, string skips)
        {
            return Line(timestamp, "WAIT-END",
                "settlement", settlement,
                "ticks", Int(ticks),
                "refined", Int(refined),
                "smelted", Int(smelted),
                "spent", Int(staminaSpent),
                "skips", skips);
        }

        private static void AddTail(List<string> kv, MaterialStock before, MaterialStock after, string reason, string note)
        {
            string changes = MaterialChanges(before, after);
            if (changes.Length > 0)
            {
                kv.Add("mats");
                kv.Add(changes);
            }

            if (!string.IsNullOrEmpty(reason))
            {
                kv.Add("reason");
                kv.Add(reason);
            }

            if (!string.IsNullOrEmpty(note))
            {
                kv.Add("note");
                kv.Add(note);
            }
        }

        /// <summary>"Iron2:10-&gt;12,Charcoal:4-&gt;3" for every material whose count differs; empty when none does or a stock is missing.</summary>
        public static string MaterialChanges(MaterialStock before, MaterialStock after)
        {
            if (before == null || after == null)
            {
                return string.Empty;
            }

            var parts = new List<string>();
            for (int ordinal = 0; ordinal < MaterialNames.Count; ordinal++)
            {
                if (before.Get(ordinal) != after.Get(ordinal))
                {
                    parts.Add(MaterialNames.Name(ordinal) + ":" + Int(before.Get(ordinal)) + "->" + Int(after.Get(ordinal)));
                }
            }

            return string.Join(",", parts);
        }

        private static string Int(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
