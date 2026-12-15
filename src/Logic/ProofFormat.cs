using System.Collections.Generic;
using System.Globalization;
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

        /// <summary>"RUN source=menu-auto settlement=Epicrotea share=50 smiths="Arya 80/100, Bo 12/90" leftout=2".</summary>
        public static string RunStart(string timestamp, string source, string settlement, int sharePercent,
            IEnumerable<SmithSnapshot> smiths, int leftOutStacks)
        {
            var list = new List<string>();
            foreach (SmithSnapshot smith in smiths ?? new SmithSnapshot[0])
            {
                list.Add(smith.Name + " " + smith.Stamina + "/" + smith.MaxStamina);
            }

            return Line(timestamp, "RUN", "source", source, "settlement", settlement,
                "share", sharePercent.ToString(CultureInfo.InvariantCulture),
                "smiths", string.Join(", ", list),
                "leftout", leftOutStacks.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>One grouped action line: "SMELT hero=Arya item="Iron Sword" x=3 stamina=80-&gt;65" (tag SMELT or REFINE).</summary>
        public static string ActionGroup(string timestamp, string tag, string hero, string what, int count, int staminaBefore, int staminaAfter)
        {
            return Line(timestamp, tag, "hero", hero, tag == "SMELT" ? "item" : "recipe", what,
                "x", count.ToString(CultureInfo.InvariantCulture),
                "stamina", staminaBefore + "->" + staminaAfter);
        }

        /// <summary>
        /// "RUN-END smelted=3 refined=2 spent=40 planned=5 refused=0 mats=Iron2:10-&gt;12,Charcoal:4-&gt;3 note=...".
        /// <paramref name="note"/> (the text the player saw) is written only when given; mats only when a material changed.
        /// </summary>
        public static string RunEnd(string timestamp, int smelted, int refined, int staminaSpent, int planned, int refused,
            MaterialStock before, MaterialStock after, string note)
        {
            var kv = new List<string>
            {
                "smelted", smelted.ToString(CultureInfo.InvariantCulture),
                "refined", refined.ToString(CultureInfo.InvariantCulture),
                "spent", staminaSpent.ToString(CultureInfo.InvariantCulture),
                "planned", planned.ToString(CultureInfo.InvariantCulture),
                "refused", refused.ToString(CultureInfo.InvariantCulture),
            };

            string changes = MaterialChanges(before, after);
            if (changes.Length > 0)
            {
                kv.Add("mats");
                kv.Add(changes);
            }

            if (!string.IsNullOrEmpty(note))
            {
                kv.Add("note");
                kv.Add(note);
            }

            return Line(timestamp, "RUN-END", kv.ToArray());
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
                    parts.Add(MaterialNames.Name(ordinal) + ":" + before.Get(ordinal) + "->" + after.Get(ordinal));
                }
            }

            return string.Join(",", parts);
        }
    }
}
