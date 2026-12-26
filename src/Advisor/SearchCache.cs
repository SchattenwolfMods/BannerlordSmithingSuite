using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace SmithingSuite.Advisor
{
    /// <summary>
    /// What a cached search result depends on: the unlocked parts, the difficulty limit, the weights, the game data it
    /// was rated against (weapon class reference and size steps) and, in order mode, what the order asks for.
    /// </summary>
    public sealed class SearchFingerprint
    {
        // Raise when the search or the score changes, so that older results are searched again.
        private const string SearchVersion = "2";
        private const char OrderMark = '/';

        public string Parts { get; }
        public int Skill { get; }
        public string Weights { get; }
        public string Basis { get; }

        public SearchFingerprint(IEnumerable<DesignPiece> unlocked, int skill, ScoreWeights weights, ScoreReference reference,
            IReadOnlyList<int> scaleSteps, string orderRequirements = null)
        {
            Parts = Hash(unlocked.Select(p => p.PieceId + ":" + p.PieceType + ":" + p.PieceTier).OrderBy(x => x, StringComparer.Ordinal));
            Skill = skill;
            Weights = Join(weights.EffectiveDamageWeight, weights.AttackSpeedWeight, weights.ReachWeight, weights.HandlingWeight);
            Basis = SearchVersion + ";" + Join(reference.EffectiveDamage, reference.AttackSpeed, reference.Reach, reference.Handling)
                + ";" + string.Join(",", scaleSteps)
                + (orderRequirements == null ? string.Empty : OrderMark + Hash(new[] { orderRequirements }));
        }

        /// <summary>The part of <see cref="Basis"/> without the order's requirements.</summary>
        internal string GameData => Basis.Split(OrderMark)[0];

        internal SearchFingerprint(string parts, int skill, string weights, string basis)
        {
            Parts = parts;
            Skill = skill;
            Weights = weights;
            Basis = basis;
        }

        private static string Join(params float[] values)
        {
            return string.Join(";", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
        }

        // FNV-1a: unlike string.GetHashCode it is the same in every run, which a file needs.
        private static string Hash(IEnumerable<string> lines)
        {
            ulong hash = 14695981039346656037UL;
            foreach (char c in string.Join("\n", lines))
            {
                hash = unchecked((hash ^ c) * 1099511628211UL);
            }

            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }
    }

    public sealed class CachedDesign
    {
        public DesignCandidate Best { get; }
        public bool HasLegalResult { get; }
        public int Difficulty { get; }
        public bool ExceededDifficultyCap { get; }
        public float Score { get; }
        public int Evaluations { get; }

        /// <summary><see cref="OptimizationResult.TopScore"/> of that search.</summary>
        public float TopScore { get; }

        public CachedDesign(DesignCandidate best, bool hasLegalResult, int difficulty, bool exceededDifficultyCap, float score,
            int evaluations, float topScore)
        {
            TopScore = topScore;
            Best = best;
            HasLegalResult = hasLegalResult;
            Difficulty = difficulty;
            ExceededDifficultyCap = exceededDifficultyCap;
            Score = score;
            Evaluations = evaluations;
        }
    }

    /// <summary>
    /// One search result per weapon class and context, kept in a text file outside the savegame. Anything that does
    /// not read back exactly (missing, corrupt, another version) is ignored: the search simply runs again.
    /// </summary>
    public sealed class SearchCache
    {
        public const int MaxEntries = 200;

        private const string Header = "SmithingSuiteAdvisorCache\t1";
        private const int FieldCount = 13;

        // Oldest first.
        private readonly List<Tuple<string, SearchFingerprint, CachedDesign>> _entries =
            new List<Tuple<string, SearchFingerprint, CachedDesign>>();

        public int Count => _entries.Count;

        public static string Key(string templateId, string usageId, MountedContext context, string orderKey, bool onlyCraftable)
        {
            return Clean(templateId) + "|" + Clean(usageId) + "|" + context + "|" + Clean(orderKey) + "|"
                + (onlyCraftable ? "craftable" : "any");
        }

        public void Put(string key, SearchFingerprint fingerprint, CachedDesign entry)
        {
            _entries.RemoveAll(e => e.Item1 == key);
            _entries.Add(Tuple.Create(key, fingerprint, entry));
            if (_entries.Count > MaxEntries)
            {
                _entries.RemoveAt(0);
            }
        }

        /// <param name="reason">"hit", or why the search has to run again.</param>
        public bool TryGet(string key, SearchFingerprint fingerprint, out CachedDesign entry, out string reason)
        {
            var found = _entries.FirstOrDefault(e => e.Item1 == key);
            entry = null;
            if (found == null)
            {
                reason = "no_entry";
                return false;
            }

            SearchFingerprint old = found.Item2;
            reason = old.Parts != fingerprint.Parts ? "parts_changed"
                : old.Skill != fingerprint.Skill ? "skill_changed"
                : old.Weights != fingerprint.Weights ? "weights_changed"
                : old.GameData != fingerprint.GameData ? "game_data_changed"
                : old.Basis != fingerprint.Basis ? "order_changed"
                : "hit";
            if (reason != "hit")
            {
                return false;
            }

            entry = found.Item3;
            return true;
        }

        public string Serialize()
        {
            var text = new StringBuilder(Header).Append('\n');
            foreach (var e in _entries)
            {
                SearchFingerprint print = e.Item2;
                CachedDesign design = e.Item3;
                text.Append(string.Join("\t",
                    e.Item1, print.Parts, Number(print.Skill), print.Weights, print.Basis, design.Best.TemplateId,
                    design.HasLegalResult ? "1" : "0", design.ExceededDifficultyCap ? "1" : "0", Number(design.Difficulty),
                    design.Score.ToString("R", CultureInfo.InvariantCulture), Number(design.Evaluations),
                    string.Join(";", design.Best.Pieces.Select(p =>
                        p.PieceId + "," + Number(p.PieceType) + "," + Number(p.PieceTier) + "," + Number(p.ScalePercentage))),
                    design.TopScore.ToString("R", CultureInfo.InvariantCulture)))
                    .Append('\n');
            }

            return text.ToString();
        }

        public static SearchCache Parse(string text)
        {
            var cache = new SearchCache();
            string[] lines = (text ?? string.Empty).Split('\n');
            if (lines[0].TrimEnd('\r') != Header)
            {
                return cache;
            }

            try
            {
                foreach (string line in lines.Skip(1).Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0))
                {
                    string[] f = line.Split('\t');
                    if (f.Length != FieldCount)
                    {
                        return new SearchCache();
                    }

                    var pieces = f[11].Split(';').Select(p => p.Split(','))
                        .Select(p => new DesignPiece(p[0], Int(p[1]), Int(p[2]), Int(p[3])))
                        .ToArray();
                    cache.Put(f[0], new SearchFingerprint(f[1], Int(f[2]), f[3], f[4]),
                        new CachedDesign(new DesignCandidate(f[5], pieces), f[6] == "1", Int(f[8]), f[7] == "1",
                            float.Parse(f[9], CultureInfo.InvariantCulture), Int(f[10]),
                            float.Parse(f[12], CultureInfo.InvariantCulture)));
                }
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is IndexOutOfRangeException)
            {
                return new SearchCache();
            }

            return cache;
        }

        public static SearchCache Load(string path, Action<string> onError = null)
        {
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path))
                {
                    return new SearchCache();
                }

                string text = File.ReadAllText(path);
                SearchCache cache = Parse(text);
                if (cache.Count == 0 && text.Trim().Length > 0)
                {
                    onError?.Invoke("unreadable or from another version, ignored");
                }

                return cache;
            }
            catch (Exception ex)
            {
                onError?.Invoke(ex.Message);
                return new SearchCache();
            }
        }

        public bool Save(string path, Action<string> onError = null)
        {
            string temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temporary, Serialize());
                File.Copy(temporary, path, true);
                return true;
            }
            catch (Exception ex)
            {
                onError?.Invoke(ex.Message);
                return false;
            }
            finally
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception ex)
                {
                    onError?.Invoke(ex.Message);
                }
            }
        }

        private static string Clean(string part)
        {
            return (part ?? string.Empty).Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Replace('|', '/');
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static int Int(string value)
        {
            return int.Parse(value, CultureInfo.InvariantCulture);
        }
    }
}
