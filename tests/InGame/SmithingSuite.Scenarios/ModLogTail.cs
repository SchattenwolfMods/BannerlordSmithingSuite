using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SmithingSuite.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Reads what the mod of THIS process appended to its own log since <see cref="Begin"/> (the proof-log checks of the
    /// scenarios). The log survives between jobs, so a scenario records the length at its start and only looks at bytes
    /// written after it. If the file shrank meanwhile (5 MB rotation) the new file is read whole.
    /// Path: the same as SmithingLog.LogFilePath (private there).
    /// </summary>
    internal sealed class ModLogTail
    {
        internal static readonly string LogFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Mount and Blade II Bannerlord", "SmithingSuite", "smithingsuite.log");

        private readonly long _start;

        private ModLogTail(long start)
        {
            _start = start;
        }

        /// <summary>Marks "now": everything the mod writes from here on belongs to the scenario.</summary>
        internal static ModLogTail Begin()
        {
            return new ModLogTail(Length());
        }

        internal static long Length()
        {
            try
            {
                return File.Exists(LogFilePath) ? new FileInfo(LogFilePath).Length : 0;
            }
            catch (IOException)
            {
                return 0;
            }
        }

        /// <summary>The bytes appended since <see cref="Begin"/>; empty when the log is missing or unreadable.</summary>
        internal string Read()
        {
            try
            {
                if (!File.Exists(LogFilePath))
                {
                    return string.Empty;
                }

                using (var stream = new FileStream(LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    stream.Seek(stream.Length < _start ? 0 : _start, SeekOrigin.Begin);
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        return reader.ReadToEnd();
                    }
                }
            }
            catch (IOException)
            {
                return string.Empty;
            }
        }

        /// <summary>All proof lines (tag [PROOF]) appended since <see cref="Begin"/>, in file order.</summary>
        internal List<ProofLine> ProofLines()
        {
            var lines = new List<ProofLine>();
            foreach (string raw in Read().Split('\n'))
            {
                ProofLine line = ProofLine.TryParse(raw.TrimEnd('\r'));
                if (line != null)
                {
                    lines.Add(line);
                }
            }

            return lines;
        }

        /// <summary>The proof lines of one tag, in file order.</summary>
        internal List<ProofLine> ProofLines(string tag)
        {
            return ProofLines().Where(l => l.Tag == tag).ToList();
        }

        /// <summary>Short evidence text for a check: the matching lines, or "no such line (N proof lines appended)".</summary>
        internal static string Evidence(IEnumerable<ProofLine> lines, int total)
        {
            string[] raw = lines.Select(l => l.Raw).Take(3).ToArray();
            return raw.Length == 0 ? "no such line (" + total + " proof lines appended)" : string.Join(" | ", raw);
        }

        /// <summary>
        /// Every real click of <paramref name="clicks"/> on one of the <paramref name="known"/> button ids must have left at
        /// least as many <paramref name="tag"/> lines with that "button=" id. Returns null when so, else what is missing;
        /// <paramref name="summary"/> lists the clicks counted ("CloseButton x2, ExecuteButton x1").
        /// </summary>
        internal static string ClickDiff(List<ProofLine> lines, string tag, IEnumerable<string> clicks, ICollection<string> known, out string summary)
        {
            var missing = new List<string>();
            var counted = new List<string>();
            foreach (IGrouping<string, string> group in clicks.Where(known.Contains).GroupBy(id => id).OrderBy(g => g.Key))
            {
                int written = lines.Count(l => l.Tag == tag && l.Has("button", group.Key));
                counted.Add(group.Key + " x" + group.Count());
                if (written < group.Count())
                {
                    missing.Add(group.Key + ": " + group.Count() + " clicks, " + written + " " + tag + " lines");
                }
            }

            summary = counted.Count == 0 ? "no click of the known buttons" : string.Join(", ", counted);
            return missing.Count == 0 ? null : string.Join("; ", missing);
        }

        /// <summary>
        /// What the proof log must report for a run that replays <paramref name="preview"/>: smelts are the actions of both
        /// smelt phases, refines are the refine phase plus the charcoal refines of both smelt phases
        /// (SmithingRun.Execution counts the same way).
        /// </summary>
        internal static void ExpectedCounts(RunPreview preview, out int smelts, out int refines)
        {
            smelts = preview.Smelt.Actions.Count + preview.Rest.Actions.Count;
            refines = preview.Refine.Actions.Count + preview.Smelt.CharcoalActions.Count + preview.Rest.CharcoalActions.Count;
        }

        /// <summary>
        /// Compares the RUN-END "mats=" value with the real stock change: every material whose count changed appears as
        /// "Name:before-&gt;after" and nothing else appears. Returns null when equal, else a description of the difference.
        /// </summary>
        internal static string MaterialsDiff(string mats, MaterialStock before, MaterialStock after)
        {
            var expected = new List<string>();
            for (int ordinal = 0; ordinal < MaterialNames.Count; ordinal++)
            {
                if (before.Get(ordinal) != after.Get(ordinal))
                {
                    expected.Add(MaterialNames.Name(ordinal) + ":" + before.Get(ordinal) + "->" + after.Get(ordinal));
                }
            }

            var logged = string.IsNullOrEmpty(mats) ? new List<string>() : mats.Split(',').ToList();
            string missing = string.Join(",", expected.Except(logged));
            string extra = string.Join(",", logged.Except(expected));
            if (missing.Length == 0 && extra.Length == 0)
            {
                return null;
            }

            return "missing [" + missing + "], unexpected [" + extra + "], real change [" + string.Join(",", expected) + "]";
        }
    }

    /// <summary>One parsed "[time] [PROOF] TAG key=value ..." line (values may be quoted).</summary>
    internal sealed class ProofLine
    {
        private readonly Dictionary<string, string> _fields = new Dictionary<string, string>();

        internal string Raw { get; private set; }

        internal string Tag { get; private set; }

        /// <summary>The value of <paramref name="key"/>, or null when the line has no such field.</summary>
        internal string Field(string key)
        {
            string value;
            return _fields.TryGetValue(key, out value) ? value : null;
        }

        internal bool Has(string key, string value)
        {
            return Field(key) == value;
        }

        internal static ProofLine TryParse(string text)
        {
            const string Marker = "] [PROOF] ";
            int at = text.IndexOf(Marker, StringComparison.Ordinal);
            if (at < 0)
            {
                return null;
            }

            string rest = text.Substring(at + Marker.Length);
            int i = 0;
            string tag = Token(rest, ref i, ' ');
            if (string.IsNullOrEmpty(tag))
            {
                return null;
            }

            var line = new ProofLine { Raw = text, Tag = tag };
            while (i < rest.Length)
            {
                while (i < rest.Length && rest[i] == ' ')
                {
                    i++;
                }

                int eq = rest.IndexOf('=', i);
                if (eq < 0)
                {
                    break;
                }

                string key = rest.Substring(i, eq - i);
                i = eq + 1;
                string value;
                if (i < rest.Length && rest[i] == '"')
                {
                    int close = rest.IndexOf('"', i + 1);
                    if (close < 0)
                    {
                        close = rest.Length;
                    }

                    value = rest.Substring(i + 1, close - i - 1);
                    i = Math.Min(rest.Length, close + 1);
                }
                else
                {
                    value = Token(rest, ref i, ' ');
                }

                if (!line._fields.ContainsKey(key))
                {
                    line._fields[key] = value;
                }
            }

            return line;
        }

        private static string Token(string text, ref int i, char end)
        {
            int stop = text.IndexOf(end, i);
            if (stop < 0)
            {
                stop = text.Length;
            }

            string token = text.Substring(i, stop - i);
            i = stop;
            return token;
        }
    }
}
