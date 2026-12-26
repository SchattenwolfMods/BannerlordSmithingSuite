using System;
using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Advisor
{
    /// <summary>
    /// The unlocked universe the search is allowed to look at: the pieces the smith has actually unlocked for this
    /// template, and the size steps to try. The caller has already filtered <see cref="AvailablePieces"/> to
    /// unlocked parts; the search never derives a wider list from the current design or anywhere else.
    /// </summary>
    public sealed class PieceCatalogue
    {
        public string TemplateId { get; }
        public IReadOnlyList<DesignPiece> AvailablePieces { get; }
        public IReadOnlyList<int> ScaleSteps { get; }

        public PieceCatalogue(string templateId, IReadOnlyList<DesignPiece> availablePieces, IReadOnlyList<int> scaleSteps)
        {
            TemplateId = templateId;
            AvailablePieces = availablePieces ?? new DesignPiece[0];
            ScaleSteps = scaleSteps ?? new int[0];
        }
    }

    /// <summary>How wide the search looks. The defaults are what the game uses; tests shrink them.</summary>
    public sealed class SearchLimits
    {
        /// <summary>Up to this many combinations every one is evaluated.</summary>
        public int ExhaustiveLimit { get; }

        /// <summary>Designs kept while sweeping slot by slot.</summary>
        public int BeamWidth { get; }

        /// <summary>Piece combinations for which every size combination is tried.</summary>
        public int SizeTop { get; }

        public int BeamPasses { get; }

        public int PairRounds { get; }

        /// <summary>Evaluations that may throw, with none succeeding, before the search gives up.</summary>
        public int FailureLimit { get; }

        public SearchLimits(int exhaustiveLimit = 100000, int beamWidth = 24, int sizeTop = 24, int beamPasses = 3,
            int pairRounds = 3, int failureLimit = 200)
        {
            ExhaustiveLimit = exhaustiveLimit;
            BeamWidth = Math.Max(1, beamWidth);
            SizeTop = Math.Max(1, sizeTop);
            BeamPasses = beamPasses;
            PairRounds = pairRounds;
            FailureLimit = failureLimit;
        }
    }

    public sealed class SearchOptions
    {
        public MountedContext Context { get; }
        public ScoreWeights Weights { get; }

        /// <summary>The weapon class's yardstick; the same for every design of one search.</summary>
        public ScoreReference Reference { get; }

        /// <summary>
        /// The highest difficulty offered (<see cref="AdvisorSearchPolicy.MaxDifficulty"/>), int.MaxValue for no
        /// limit. A design above it ranks behind all within it and is marked in the result.
        /// </summary>
        public int MaxDifficulty { get; }

        public SearchLimits Limits { get; }

        public SearchOptions(MountedContext context, ScoreWeights weights, ScoreReference reference, int maxDifficulty,
            SearchLimits limits = null)
        {
            Context = context;
            Weights = weights ?? throw new ArgumentNullException(nameof(weights));
            Reference = reference ?? throw new ArgumentNullException(nameof(reference));
            MaxDifficulty = maxDifficulty;
            Limits = limits ?? new SearchLimits();
        }
    }

    public enum SearchMethod
    {
        /// <summary>Every combination of unlocked pieces and size steps.</summary>
        Exhaustive,

        /// <summary>Every combination of unlocked pieces at 100 %; every size only for the best of them.</summary>
        ExhaustivePieces,

        /// <summary>Not exhaustive: slot by slot, then sizes for the best, then every pair of slots around the best.</summary>
        Beam
    }

    public sealed class OptimizationResult
    {
        public DesignCandidate Best { get; }

        /// <summary>
        /// False when no design was verified to be buildable from unlocked pieces (and to fill the order, if any).
        /// <see cref="Best"/> is then the unverified current design and must not be set.
        /// </summary>
        public bool HasLegalResult { get; }

        public WeaponScore Score { get; }

        /// <summary>The highest score found; <see cref="Best"/> may be up to <see cref="AdvisorSearchPolicy.ValueWindow"/> behind it.</summary>
        public float TopScore { get; }

        public int EvaluationsUsed { get; }
        public int BestDifficulty { get; }
        public bool ExceededDifficultyCap { get; }

        /// <summary>Every evaluation threw: the search says nothing about what can be built.</summary>
        public bool Failed { get; }

        public OptimizationResult(DesignCandidate best, bool hasLegalResult, WeaponScore score, int evaluationsUsed,
            int bestDifficulty = 0, bool exceededDifficultyCap = false, bool failed = false, float topScore = 0f)
        {
            TopScore = topScore;
            Best = best;
            HasLegalResult = hasLegalResult;
            Score = score;
            EvaluationsUsed = evaluationsUsed;
            BestDifficulty = bestDifficulty;
            ExceededDifficultyCap = exceededDifficultyCap;
            Failed = failed;
        }
    }

    /// <summary>
    /// The advisor's search, resumable so the game can run it a few milliseconds per frame: each step looks at one
    /// design. Highest unlocked tiers come first; the current design is rated too, so nothing worse is ever offered.
    /// Engine-free and deterministic.
    /// </summary>
    public sealed class DesignSearch
    {
        // PieceTypes ordinals: blade, handle, guard, pommel - the blade matters most, so it varies first.
        private static readonly int[] SlotOrder = { 0, 2, 1, 3 };

        private readonly IDesignEvaluator _evaluator;
        private readonly DesignCandidate _seedDesign;
        private readonly SearchOptions _options;
        private readonly DesignPiece[][] _slots;
        private readonly int[] _scales;
        private readonly Design _seed;
        private readonly IEnumerator<bool> _work;
        private readonly HashSet<(long, long)> _visited = new HashSet<(long, long)>();
        private readonly List<Entry> _top = new List<Entry>();
        // The designs close enough to the best to be offered for their value: none beaten in both score and value.
        private readonly List<Entry> _close = new List<Entry>();
        private readonly int _topSize;
        private readonly double _estimate;

        private Entry _best;
        private int _evaluations;
        private int _failures;
        private long _considered;

        public bool IsFinished { get; private set; }

        public SearchMethod Method { get; }

        /// <summary>Combinations of unlocked pieces.</summary>
        public long PieceCombinations { get; }

        /// <summary>Combinations of unlocked pieces and size steps.</summary>
        public long Combinations { get; }

        public int Evaluations => _evaluations;

        public bool Failed => IsFinished && _evaluations > 0 && _failures == _evaluations;

        /// <summary>0..1, never going back; 1 only when finished.</summary>
        public float Progress => IsFinished ? 1f : (float)Math.Min(0.99, _considered / _estimate);

        /// <summary>The best design so far.</summary>
        public OptimizationResult Result
        {
            get
            {
                Entry pick = Pick(_best?.Rank ?? default);
                bool legal = pick != null && pick.Rank.FillsOrder;
                return new OptimizationResult(legal ? Candidate(pick.Design) : _seedDesign, legal, legal ? pick.Score : null,
                    _evaluations, legal ? pick.Difficulty : 0, legal && pick.Difficulty > _options.MaxDifficulty, Failed,
                    legal ? _best.Score.CombatTotal : 0f);
            }
        }

        public DesignSearch(IDesignEvaluator evaluator, DesignCandidate seed, PieceCatalogue catalogue, SearchOptions options)
        {
            _evaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator));
            _seedDesign = seed ?? throw new ArgumentNullException(nameof(seed));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            if (catalogue == null)
            {
                throw new ArgumentNullException(nameof(catalogue));
            }

            _slots = Slots(catalogue);
            _scales = catalogue.ScaleSteps.Count == 0
                ? new[] { AdvisorSearchPolicy.DefaultScalePercentage }
                : catalogue.ScaleSteps.OrderBy(s => Math.Abs(s - AdvisorSearchPolicy.DefaultScalePercentage)).ToArray();

            // A slot of the current design with nothing unlocked for it: no design can be built at all.
            bool buildable = _slots.Length > 0 && seed.Pieces.All(p => _slots.Any(slot => slot[0].PieceType == p.PieceType));
            if (!buildable)
            {
                _slots = new DesignPiece[0][];
            }

            _seed = Parse(seed);

            PieceCombinations = buildable ? _slots.Aggregate(1L, (n, slot) => n * slot.Length) : 0L;
            long sizes = _slots.Aggregate(1L, (n, slot) => n * _scales.Length);
            Combinations = PieceCombinations * sizes;

            SearchLimits limits = _options.Limits;
            Method = Combinations <= limits.ExhaustiveLimit ? SearchMethod.Exhaustive
                : PieceCombinations <= limits.ExhaustiveLimit ? SearchMethod.ExhaustivePieces
                : SearchMethod.Beam;
            _topSize = Math.Max(limits.BeamWidth, limits.SizeTop);
            _estimate = Estimate(sizes);
            _work = Work().GetEnumerator();
        }

        /// <summary>Looks at designs until <paramref name="hasTime"/> says no; always at one at least.</summary>
        public void Advance(Func<bool> hasTime)
        {
            while (!IsFinished)
            {
                if (!_work.MoveNext())
                {
                    IsFinished = true;
                }
                else if (!hasTime())
                {
                    return;
                }
            }
        }

        public void Run()
        {
            Advance(() => true);
        }

        /// <summary>
        /// The answer of an earlier search, checked against the engine as it is now. Null when the caller has to search
        /// again: the cached design no longer rates the same, or "nothing found" is disproven by the design on screen
        /// (not every search tries everything). A current design that beats a cached one wins.
        /// </summary>
        public static OptimizationResult Reuse(CachedDesign cached, IDesignEvaluator evaluator, DesignCandidate seed,
            PieceCatalogue catalogue, SearchOptions options)
        {
            var check = new DesignSearch(evaluator, seed, catalogue, options);
            if (!cached.HasLegalResult)
            {
                if (check._seed != null)
                {
                    check.Consider(check._seed);
                }

                // A working design (or one that cannot be rated): the search looks around it and can report a failure.
                OptimizationResult current = check.Result;
                return current.HasLegalResult || check._failures > 0 ? null : current;
            }

            Design design = check.Parse(cached.Best);
            if (design == null)
            {
                return null;
            }

            check.Consider(design);
            Entry known = check._best;
            if (known == null || !known.Rank.FillsOrder || known.Difficulty != cached.Difficulty
                || Math.Abs(known.Score.CombatTotal - cached.Score) > 0.01f)
            {
                return null;
            }

            if (check._seed != null)
            {
                check.Consider(check._seed);
            }

            // The best the search saw still sets how far behind a design may be, though the cache does not hold that design.
            Rank searched = known.Rank.WithScore(cached.TopScore);
            Rank best = searched.IsBetterThan(check._best.Rank) ? searched : check._best.Rank;
            Entry pick = check.Pick(best);
            return new OptimizationResult(pick != known ? seed : cached.Best, true, pick.Score, check._evaluations,
                pick.Difficulty, pick.Difficulty > options.MaxDifficulty, topScore: Math.Max(cached.TopScore, check._best.Score.CombatTotal));
        }

        private IEnumerable<bool> Work()
        {
            if (_slots.Length == 0)
            {
                yield break;
            }

            // Which tier mixes the smith can afford, judged by one design of each: they are looked at first.
            var tuples = TierTuples();
            var difficulties = new int[tuples.Count];
            for (int i = 0; i < tuples.Count; i++)
            {
                difficulties[i] = Difficulty(Representative(tuples[i])) ?? 0;
                _considered++;
                yield return true;
            }

            int cap = Math.Max(_options.MaxDifficulty, difficulties.Min());
            var ordered = tuples.Where((t, i) => difficulties[i] <= cap)
                .Concat(tuples.Where((t, i) => difficulties[i] > cap))
                .ToList();

            bool seedPending = _seed != null;
            foreach (Design design in Designs(ordered))
            {
                Consider(design);
                yield return true;

                if (seedPending && _evaluations > 0)
                {
                    seedPending = false;
                    Consider(_seed);
                    yield return true;
                }

                if (_failures >= _options.Limits.FailureLimit && _failures == _evaluations)
                {
                    yield break;
                }
            }

            if (seedPending)
            {
                Consider(_seed);
                yield return true;
            }
        }

        // Lazy: each phase reads what Consider has learnt from the designs before it.
        private IEnumerable<Design> Designs(List<int[]> tuples)
        {
            SearchLimits limits = _options.Limits;
            if (Method != SearchMethod.Beam)
            {
                foreach (int[] tuple in tuples)
                {
                    var ofTier = _slots.Select((slot, s) => Enumerable.Range(0, slot.Length)
                        .Where(p => slot[p].PieceTier == tuple[s]).ToArray()).ToArray();
                    foreach (int[] pieces in Product(ofTier))
                    {
                        if (Method == SearchMethod.ExhaustivePieces)
                        {
                            yield return new Design(pieces, DefaultScales());
                            continue;
                        }

                        foreach (Design sized in Sizes(pieces))
                        {
                            yield return sized;
                        }
                    }
                }

                if (Method == SearchMethod.Exhaustive)
                {
                    yield break;
                }
            }
            else
            {
                foreach (int[] tuple in tuples.Take(limits.BeamWidth))
                {
                    yield return Representative(tuple);
                }

                for (int pass = 0; pass < limits.BeamPasses; pass++)
                {
                    var before = _top.Take(limits.BeamWidth).ToList();
                    for (int s = 0; s < _slots.Length; s++)
                    {
                        foreach (Entry member in _top.Take(limits.BeamWidth).ToList())
                        {
                            for (int p = 0; p < _slots[s].Length; p++)
                            {
                                yield return member.Design.With(s, p);
                            }
                        }
                    }

                    if (before.SequenceEqual(_top.Take(limits.BeamWidth)))
                    {
                        break;
                    }
                }
            }

            foreach (Design sized in SizesOfTheBest())
            {
                yield return sized;
            }

            if (Method != SearchMethod.Beam)
            {
                yield break;
            }

            for (int round = 0; round < limits.PairRounds && _best != null; round++)
            {
                Entry before = _best;
                for (int a = 0; a < _slots.Length; a++)
                {
                    for (int b = a + 1; b < _slots.Length; b++)
                    {
                        Design origin = _best.Design;
                        for (int i = 0; i < _slots[a].Length; i++)
                        {
                            for (int j = 0; j < _slots[b].Length; j++)
                            {
                                yield return origin.With(a, i).With(b, j);
                            }
                        }
                    }
                }

                foreach (Design sized in SizesOfTheBest())
                {
                    yield return sized;
                }

                if (_best == before)
                {
                    break;
                }
            }
        }

        private IEnumerable<Design> SizesOfTheBest()
        {
            foreach (Entry entry in _top.Take(_options.Limits.SizeTop).ToList())
            {
                foreach (Design sized in Sizes(entry.Design.Pieces))
                {
                    yield return sized;
                }
            }
        }

        private IEnumerable<Design> Sizes(int[] pieces)
        {
            var steps = _slots.Select(slot => _scales).ToArray();
            foreach (int[] scales in Product(steps))
            {
                yield return new Design(pieces, scales);
            }
        }

        // Every way to take one value from each list; the first list changes slowest.
        private static IEnumerable<int[]> Product(int[][] lists)
        {
            if (lists.Any(list => list.Length == 0))
            {
                yield break;
            }

            var at = new int[lists.Length];
            while (true)
            {
                yield return at.Select((i, s) => lists[s][i]).ToArray();

                int slot = lists.Length - 1;
                while (slot >= 0 && ++at[slot] == lists[slot].Length)
                {
                    at[slot--] = 0;
                }

                if (slot < 0)
                {
                    yield break;
                }
            }
        }

        // Unlocked tiers per slot, combined; highest sum first, then the higher blade.
        private List<int[]> TierTuples()
        {
            return Product(_slots.Select(slot => slot.Select(p => p.PieceTier).Distinct().ToArray()).ToArray())
                .OrderByDescending(tuple => tuple.Sum())
                .ToList();
        }

        private Design Representative(int[] tuple)
        {
            return new Design(_slots.Select((slot, s) => Array.FindIndex(slot, p => p.PieceTier == tuple[s])).ToArray(), DefaultScales());
        }

        private int[] DefaultScales()
        {
            return _slots.Select(slot => _scales[0]).ToArray();
        }

        private void Consider(Design design)
        {
            _considered++;
            if (!_visited.Add(design.Key))
            {
                return;
            }

            DesignCandidate candidate = Candidate(design);
            int skill = _options.MaxDifficulty;

            // Above the skill and unable to beat what is already known: not worth building the item.
            int? probed = Difficulty(design);
            if (probed > skill && _best != null && _best.Rank.FillsOrder && _best.Rank.OverSkill < probed)
            {
                return;
            }

            _evaluations++;
            Entry entry;
            try
            {
                DesignEvaluation evaluation = _evaluator.Evaluate(candidate);
                WeaponScore score = WeaponScorer.Score(evaluation.Stats, _options.Context, _options.Weights, _options.Reference);
                bool unbuildable = evaluation.Difficulty == int.MaxValue;
                var rank = new Rank(
                    unbuildable ? float.PositiveInfinity : Math.Max(0f, evaluation.OrderShortfall),
                    evaluation.Difficulty > skill ? evaluation.Difficulty : 0,
                    score.CombatTotal);
                entry = new Entry(design, rank, score, evaluation.Difficulty, evaluation.Stats.Value);
            }
            catch (Exception)
            {
                // The evaluator logs; all the search needs is to know that this one told it nothing.
                _failures++;
                return;
            }

            // Strictly better only: of two equal designs the one seen first (the higher tier) stays, except
            // that the current design is never swapped for an equal one.
            if (_best == null || entry.Rank.IsBetterThan(_best.Rank)
                || (design == _seed && !_best.Rank.IsBetterThan(entry.Rank)))
            {
                _best = entry;
            }

            Offer(entry, design == _seed);

            if (Method != SearchMethod.Exhaustive)
            {
                Keep(entry);
            }
        }

        private void Offer(Entry entry, bool isSeed)
        {
            _close.RemoveAll(e => !e.Rank.IsCloseTo(_best.Rank));
            // Of two that are equal in both, the one seen first stays, except that the current design is never swapped.
            if (!entry.Rank.IsCloseTo(_best.Rank)
                || _close.Any(e => e.IsAtLeast(entry) && !(isSeed && entry.IsAtLeast(e))))
            {
                return;
            }

            _close.RemoveAll(e => entry.IsAtLeast(e));
            _close.Add(entry);
        }

        // Of the designs close to the best one, the most valuable.
        private Entry Pick(Rank best)
        {
            return _close.Where(e => e.Rank.IsCloseTo(best)).OrderByDescending(e => e.Value).FirstOrDefault() ?? _best;
        }

        // The best designs, one per piece combination.
        private void Keep(Entry entry)
        {
            int same = _top.FindIndex(e => e.Design.PieceKey == entry.Design.PieceKey);
            if (same >= 0)
            {
                if (!entry.Rank.IsBetterThan(_top[same].Rank))
                {
                    return;
                }

                _top.RemoveAt(same);
            }

            int at = _top.FindIndex(e => entry.Rank.IsBetterThan(e.Rank));
            _top.Insert(at < 0 ? _top.Count : at, entry);
            if (_top.Count > _topSize)
            {
                _top.RemoveAt(_topSize);
            }
        }

        // Null when the probe itself fails; the evaluation then decides.
        private int? Difficulty(Design design)
        {
            try
            {
                return _evaluator.Difficulty(Candidate(design));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private double Estimate(long sizes)
        {
            SearchLimits limits = _options.Limits;
            if (Method == SearchMethod.Exhaustive)
            {
                return Math.Max(1, Combinations);
            }

            if (Method == SearchMethod.ExhaustivePieces)
            {
                return PieceCombinations + Math.Min(limits.SizeTop, PieceCombinations) * (double)sizes;
            }

            double sum = _slots.Sum(slot => slot.Length);
            double pairs = (sum * sum - _slots.Sum(slot => (double)slot.Length * slot.Length)) / 2;
            return limits.BeamWidth * (1 + 2 * sum) + 3 * limits.SizeTop * (double)sizes + 2 * pairs;
        }

        private static DesignPiece[][] Slots(PieceCatalogue catalogue)
        {
            // Highest tier first; within a tier the catalogue's own order (OrderByDescending is stable).
            return SlotOrder
                .Select(type => catalogue.AvailablePieces.Where(p => p.PieceType == type)
                    .OrderByDescending(p => p.PieceTier).ToArray())
                .Where(slot => slot.Length > 0)
                .ToArray();
        }

        // Null unless the design uses exactly one unlocked piece in every slot.
        private Design Parse(DesignCandidate candidate)
        {
            if (_slots.Length == 0 || candidate.Pieces.Count != _slots.Length)
            {
                return null;
            }

            var pieces = new int[_slots.Length];
            var scales = new int[_slots.Length];
            for (int s = 0; s < _slots.Length; s++)
            {
                DesignPiece own = candidate.Pieces.FirstOrDefault(p => p.PieceType == _slots[s][0].PieceType);
                pieces[s] = own == null ? -1 : Array.FindIndex(_slots[s], p => p.PieceId == own.PieceId);
                if (pieces[s] < 0)
                {
                    return null;
                }

                scales[s] = own.ScalePercentage;
            }

            return new Design(pieces, scales);
        }

        private DesignCandidate Candidate(Design design)
        {
            return new DesignCandidate(_seedDesign.TemplateId, _slots.Select((slot, s) =>
            {
                DesignPiece piece = slot[design.Pieces[s]];
                return new DesignPiece(piece.PieceId, piece.PieceType, piece.PieceTier, design.Scales[s]);
            }).ToArray());
        }

        // Per slot (in SlotOrder) the index of the piece and its size.
        private sealed class Design
        {
            public readonly int[] Pieces;
            public readonly int[] Scales;

            public Design(int[] pieces, int[] scales)
            {
                Pieces = pieces;
                Scales = scales;
            }

            public long PieceKey => Pieces.Aggregate(0L, (key, p) => (key << 16) | (uint)p);

            public (long, long) Key => (PieceKey, Scales.Aggregate(0L, (key, s) => (key << 16) | (uint)s));

            public Design With(int slot, int piece)
            {
                var pieces = (int[])Pieces.Clone();
                pieces[slot] = piece;
                return new Design(pieces, Scales);
            }
        }

        // Fills the order before anything else, then within the skill (or as little above it as possible), then the score.
        private struct Rank
        {
            private readonly float _shortfall;
            private readonly float _score;

            public int OverSkill { get; }

            public bool FillsOrder => _shortfall <= 0f;

            public Rank(float shortfall, int overSkill, float score)
            {
                _shortfall = shortfall;
                OverSkill = overSkill;
                _score = score;
            }

            public Rank WithScore(float score)
            {
                return new Rank(_shortfall, OverSkill, score);
            }

            /// <summary>As good on order and skill, and at most <see cref="AdvisorSearchPolicy.ValueWindow"/> points behind.</summary>
            public bool IsCloseTo(Rank best)
            {
                return _shortfall == best._shortfall && OverSkill == best.OverSkill
                    && _score >= best._score - AdvisorSearchPolicy.ValueWindow;
            }

            public bool IsBetterThan(Rank other)
            {
                if (_shortfall != other._shortfall)
                {
                    return _shortfall < other._shortfall;
                }

                return OverSkill != other.OverSkill ? OverSkill < other.OverSkill : _score > other._score;
            }
        }

        private sealed class Entry
        {
            public readonly Design Design;
            public readonly Rank Rank;
            public readonly WeaponScore Score;
            public readonly int Difficulty;
            public readonly int Value;

            public Entry(Design design, Rank rank, WeaponScore score, int difficulty, int value)
            {
                Design = design;
                Rank = rank;
                Score = score;
                Difficulty = difficulty;
                Value = value;
            }

            public bool IsAtLeast(Entry other)
            {
                return !other.Rank.IsBetterThan(Rank) && Value >= other.Value;
            }
        }
    }
}
