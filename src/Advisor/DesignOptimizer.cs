using System;
using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Advisor
{
    /// <summary>
    /// The unlocked universe the optimizer is allowed to search within: the pieces the smith has
    /// actually unlocked for this template, and the scale steps to try. The caller has already
    /// filtered <see cref="AvailablePieces"/> to unlocked parts - the optimizer treats this list as
    /// the ONLY legal universe (see SPEC-SLICE4-5.md TODO 8, AC3) and must never re-derive a wider
    /// one from the seed or anywhere else.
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

    /// <summary>Bounds and context for one <see cref="DesignOptimizer.Optimize"/> call.</summary>
    public sealed class OptimizerOptions
    {
        /// <summary>
        /// Hard cap on <see cref="IDesignEvaluator.Evaluate"/> calls - Evaluate is the expensive
        /// engine call in the real implementation, so this is what keeps the search from ever
        /// blocking the UI thread for a perceptible time (AC7).
        /// </summary>
        public int EvaluationBudget { get; }

        public MountedContext Context { get; }
        public ScoreWeights Weights { get; }

        /// <summary>The weapon class's yardstick; the same for every design of one search.</summary>
        public ScoreReference Reference { get; }

        /// <summary>
        /// Highest design difficulty the result may have (AC4). The shipped caller passes the selected
        /// smith's crafting skill (<c>WeaponDesignVM.CurrentHeroCraftingSkill</c>), not vanilla's
        /// constant 300 cap: vanilla never blocks a harder design, but above skill it only lowers the
        /// quality odds, so suggesting one would not be a design "this smith can craft well".
        /// Difficulty comes from <c>SmithingModel.CalculateWeaponDesignDifficulty</c>.
        /// </summary>
        public int MaxDifficulty { get; }

        /// <summary>
        /// Optional external abort signal, consulted at exactly the same point in the search loop
        /// as <see cref="EvaluationBudget"/> (see <c>SearchState.TryEvaluate</c>) and treated
        /// identically: once it returns true the search stops immediately and reports the best
        /// legal candidate found so far via <see cref="OptimizationResult.BudgetExhausted"/>.
        /// Defaults to null, meaning "no time limit".
        ///
        /// Deliberately a caller-supplied predicate rather than a <see cref="System.Diagnostics.Stopwatch"/>
        /// owned by this class: <see cref="DesignOptimizer"/> stays engine-free and, more
        /// importantly, deterministic and unit-testable without a wall-clock dependency - with a
        /// null predicate (every test but the ones exercising this hook directly), behaviour is
        /// byte-identical to a build that never had it (AC8). The real wall-clock wiring lives in
        /// <c>WeaponDesignAdvisorMixin.ExecuteSuggestBest</c>, the one place allowed to own a
        /// Stopwatch, because that is UI-thread code where a hard wall-clock cap - not an
        /// evaluation count, which cannot bound wall time when the per-evaluation engine call cost
        /// is unknown and machine-dependent - is what actually prevents a perceptible freeze.
        /// </summary>
        public Func<bool> ShouldAbort { get; }

        public OptimizerOptions(int evaluationBudget, MountedContext context, ScoreWeights weights, ScoreReference reference, int maxDifficulty,
            Func<bool> shouldAbort = null)
        {
            EvaluationBudget = evaluationBudget;
            Context = context;
            Weights = weights;
            Reference = reference;
            MaxDifficulty = maxDifficulty;
            ShouldAbort = shouldAbort;
        }
    }

    /// <summary>What one <see cref="DesignOptimizer.Optimize"/> call produced.</summary>
    public sealed class OptimizationResult
    {
        /// <summary>
        /// Never null (see class doc) - but verified against the catalogue (AC3) and within the cap
        /// (AC4; unless <see cref="ExceededDifficultyCap"/>) ONLY when
        /// <see cref="HasLegalResult"/> is true. When it is false, this is the unverified seed
        /// candidate, returned purely so callers never see a null <c>Best</c>; it must NOT be
        /// presented to the player as a craftable suggestion (FINDING 1).
        /// </summary>
        public DesignCandidate Best { get; }

        /// <summary>
        /// True when <see cref="Best"/> is a catalogue-verified design found during the search, so it
        /// may be applied. False when no such candidate was ever found - e.g. an illegal seed piece
        /// sitting in a slot the catalogue offers no candidates for, or a budget too small to verify
        /// even the seed - in which case <see cref="Best"/> is merely the unverified seed.
        /// </summary>
        public bool HasLegalResult { get; }

        public WeaponScore Score { get; }

        /// <summary>Every <see cref="IDesignEvaluator.Evaluate"/> call made, cache hits excluded (AC7).</summary>
        public int EvaluationsUsed { get; }

        /// <summary>
        /// True if the search stopped early rather than converging on its own - either because
        /// <see cref="OptimizerOptions.EvaluationBudget"/> ran out, or because the caller's
        /// optional <see cref="OptimizerOptions.ShouldAbort"/> tripped (typically a wall-clock
        /// cap). Both cases mean the same thing to a caller: <see cref="Best"/> is the best design
        /// found within the time/budget available, not necessarily the true optimum, and should be
        /// labelled as such.
        /// </summary>
        public bool BudgetExhausted { get; }

        /// <summary>
        /// Difficulty of <see cref="Best"/> as reported by the evaluator; 0 when
        /// <see cref="HasLegalResult"/> is false (there is no verified design to describe).
        /// </summary>
        public int BestDifficulty { get; }

        /// <summary>
        /// True when no design within <see cref="OptimizerOptions.MaxDifficulty"/> was found and
        /// <see cref="Best"/> is therefore the best-scoring design at the lowest difficulty reached
        /// above it. With <see cref="BudgetExhausted"/> an easier design may remain unexplored.
        /// </summary>
        public bool ExceededDifficultyCap { get; }

        public OptimizationResult(DesignCandidate best, bool hasLegalResult, WeaponScore score, int evaluationsUsed, bool budgetExhausted,
            int bestDifficulty = 0, bool exceededDifficultyCap = false)
        {
            Best = best;
            HasLegalResult = hasLegalResult;
            Score = score;
            EvaluationsUsed = evaluationsUsed;
            BudgetExhausted = budgetExhausted;
            BestDifficulty = bestDifficulty;
            ExceededDifficultyCap = exceededDifficultyCap;
        }
    }

    /// <summary>
    /// Bounded staged search over a <see cref="PieceCatalogue"/> for the weapon design with the
    /// highest <see cref="WeaponScore.CombatTotal"/> (SPEC-SLICE4-5.md TODO 8). Four slots times
    /// dozens of pieces times scale steps is combinatorially far too large to brute-force between
    /// keystrokes, so this optimises one slot at a time - blade first because it dominates the
    /// design's identity and score, then handle, guard, pommel - then hill-climbs
    /// <c>ScalePercentage</c> per piece, always keeping the rest of the design fixed while one
    /// dimension is searched.
    ///
    /// Determinism is a contract here (AC8), not an accident: slot order is fixed, every stage
    /// walks the catalogue's own order verbatim, acceptance is strict-improvement only, there is no
    /// randomness anywhere, and nothing below reads output from a <see cref="Dictionary{TKey,TValue}"/>
    /// or <see cref="HashSet{T}"/> enumeration order - both are used only for O(1) lookups keyed by
    /// candidate identity. Same inputs must always walk the same path and land on the same design.
    /// </summary>
    public sealed class DesignOptimizer
    {
        // Mirrors vanilla TaleWorlds.Core.PieceTypes ordinals (see DesignPiece.PieceType's doc).
        private const int PieceTypeBlade = 0;
        private const int PieceTypeGuard = 1;
        private const int PieceTypeHandle = 2;
        private const int PieceTypePommel = 3;

        // The SEARCH order (blade dominant, then handle, then guard/pommel - SPEC-SLICE4-5.md
        // "Ansatz + Architektur / Slice 4") is a policy choice independent of the PieceTypes
        // ordinals above; do not "simplify" this to numeric order.
        private static readonly int[] SlotSearchOrder = { PieceTypeBlade, PieceTypeHandle, PieceTypeGuard, PieceTypePommel };

        private const int MaxPasses = 4;

        private readonly IDesignEvaluator _evaluator;

        public DesignOptimizer(IDesignEvaluator evaluator)
        {
            _evaluator = evaluator;
        }

        public OptimizationResult Optimize(DesignCandidate seed, PieceCatalogue catalogue, OptimizerOptions options)
        {
            if (seed == null)
            {
                throw new ArgumentNullException(nameof(seed));
            }
            if (catalogue == null)
            {
                throw new ArgumentNullException(nameof(catalogue));
            }
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            var state = new SearchState(_evaluator, catalogue, options);

            SearchStages(seed, catalogue, state);

            // Nothing within the smith's skill, but a verified design exists above it: vanilla lets
            // the smith craft that too (only the quality odds drop), so raise the cap to the lowest
            // difficulty reached and search again from that design for the best score there (from the
            // seed, the per-slot climb would again pick pieces by difficulty alone).
            DesignCandidate closest;
            if (state.TryRaiseCapToClosestDesign(out closest))
            {
                SearchStages(closest, catalogue, state);
            }

            return state.BuildResult(seed);
        }

        /// <summary>
        /// The staged search from <paramref name="seed"/>: slot and scale stages, repeated until a
        /// pass changes nothing (a later slot can make an earlier one worth changing), the budget
        /// runs out or <see cref="MaxPasses"/> is reached. Repeated designs come from the cache.
        /// </summary>
        private static void SearchStages(DesignCandidate seed, PieceCatalogue catalogue, SearchState state)
        {
            var current = seed;
            var seedEvaluation = state.TryEvaluate(current);
            state.ConsiderForBestLegal(current, seedEvaluation);

            // Only proceed into the staged search if the budget survived even the seed's own
            // evaluation - with a budget that small there is nothing left to search with anyway.
            if (seedEvaluation == null)
            {
                return;
            }

            for (var pass = 0; pass < MaxPasses && !state.BudgetExhausted; pass++)
            {
                var before = DesignKey(current);

                foreach (var slotType in SlotSearchOrder)
                {
                    if (state.BudgetExhausted)
                    {
                        break;
                    }
                    current = OptimizeSlot(current, slotType, catalogue, state);
                }

                if (!state.BudgetExhausted)
                {
                    current = OptimizeScale(current, catalogue, state);
                }

                if (DesignKey(current) == before)
                {
                    break;
                }
            }
        }

        /// <summary>
        /// Tries every catalogue piece of <paramref name="slotType"/>, keeping every other slot
        /// fixed at its current value (rule 2). Deterministic: catalogue order decides both
        /// evaluation order and, on a score tie, which piece wins - the first-seen candidate is
        /// never displaced by a later one that merely matches it (AC8).
        /// </summary>
        private static DesignCandidate OptimizeSlot(DesignCandidate current, int slotType, PieceCatalogue catalogue, SearchState state)
        {
            var slotCandidates = catalogue.AvailablePieces.Where(p => p.PieceType == slotType).ToList();
            if (slotCandidates.Count == 0)
            {
                return current;
            }

            var existingPiece = CurrentPiece(current, slotType);
            var currentScale = existingPiece != null ? existingPiece.ScalePercentage : AdvisorSearchPolicy.DefaultScalePercentage;

            // A slot whose current piece is not itself part of the legal catalogue (e.g. a seed
            // carrying a piece the player has not actually unlocked) must be swapped out regardless
            // of score - AC3 forbids ever RETURNING such a piece, not merely deprioritising it.
            var mustReplace = existingPiece == null || slotCandidates.All(p => p.PieceId != existingPiece.PieceId);

            var baselineRank = state.RankOf(current, state.TryEvaluate(current));

            DesignCandidate bestTrial = null;
            var bestTrialRank = CandidateRank.Worst;

            foreach (var candidatePiece in slotCandidates)
            {
                if (state.BudgetExhausted)
                {
                    break;
                }

                var trial = WithPiece(current, slotType, candidatePiece.PieceId, candidatePiece.PieceTier, currentScale);
                var evaluation = state.TryEvaluate(trial);
                if (evaluation == null)
                {
                    // Budget ran out mid-stage (rule 5) - stop trying further pieces for this slot.
                    break;
                }

                // Every evaluated candidate is a chance to improve the final answer, whether or not
                // it ends up winning this slot's local comparison below.
                state.ConsiderForBestLegal(trial, evaluation);

                var rank = state.RankOf(trial, evaluation);
                if (bestTrial == null || rank.IsBetterThan(bestTrialRank))
                {
                    bestTrial = trial;
                    bestTrialRank = rank;
                }
            }

            if (bestTrial == null)
            {
                return current;
            }

            // Strict improvement only (rule 4) - unless the current piece must be replaced anyway.
            return (bestTrialRank.IsBetterThan(baselineRank) || mustReplace) ? bestTrial : current;
        }

        /// <summary>
        /// Hill-climbs <c>ScalePercentage</c> per piece over <see cref="PieceCatalogue.ScaleSteps"/>
        /// (rule 3), one slot at a time, in the same fixed slot order as <see cref="OptimizeSlot"/>.
        /// </summary>
        private static DesignCandidate OptimizeScale(DesignCandidate current, PieceCatalogue catalogue, SearchState state)
        {
            if (catalogue.ScaleSteps.Count == 0)
            {
                return current;
            }

            foreach (var slotType in SlotSearchOrder)
            {
                if (state.BudgetExhausted)
                {
                    break;
                }

                var piece = CurrentPiece(current, slotType);
                if (piece == null)
                {
                    continue;
                }

                var baselineRank = state.RankOf(current, state.TryEvaluate(current));

                DesignCandidate bestTrial = null;
                var bestTrialRank = CandidateRank.Worst;

                foreach (var scale in catalogue.ScaleSteps)
                {
                    if (state.BudgetExhausted)
                    {
                        break;
                    }

                    var trial = WithPiece(current, slotType, piece.PieceId, piece.PieceTier, scale);
                    var evaluation = state.TryEvaluate(trial);
                    if (evaluation == null)
                    {
                        break;
                    }

                    state.ConsiderForBestLegal(trial, evaluation);

                    var rank = state.RankOf(trial, evaluation);
                    if (bestTrial == null || rank.IsBetterThan(bestTrialRank))
                    {
                        bestTrial = trial;
                        bestTrialRank = rank;
                    }
                }

                // Strict improvement only (rule 4) - scale never "wins" a tie against the seed's own
                // value, so AC6 is a genuine search result, not decoration.
                if (bestTrial != null && bestTrialRank.IsBetterThan(baselineRank))
                {
                    current = bestTrial;
                }
            }

            return current;
        }

        /// <summary>
        /// How the staged search compares two candidates for the same slot. Score alone is not enough
        /// once the difficulty cap is real (the smith's skill, not vanilla's 300): a per-slot winner
        /// picked by score would follow the high-tier, illegal path and never evaluate the legal
        /// combinations further down. Order: a legal design beats an illegal one; two illegal designs
        /// compare by LOWER order shortfall, then LOWER difficulty (both steer the climb toward
        /// feasibility instead of away from it); two legal designs compare by combat score. Ties keep the first-seen candidate (AC8).
        /// </summary>
        private struct CandidateRank
        {
            public static readonly CandidateRank Worst =
                new CandidateRank(false, float.PositiveInfinity, int.MaxValue, float.NegativeInfinity);

            private readonly bool _legal;
            private readonly float _shortfall;
            private readonly int _difficulty;
            private readonly float _score;

            public CandidateRank(bool legal, float shortfall, int difficulty, float score)
            {
                _legal = legal;
                _shortfall = shortfall;
                _difficulty = difficulty;
                _score = score;
            }

            public bool IsBetterThan(CandidateRank other)
            {
                if (_legal != other._legal)
                {
                    return _legal;
                }
                if (_legal)
                {
                    return _score > other._score;
                }
                return _shortfall != other._shortfall ? _shortfall < other._shortfall : _difficulty < other._difficulty;
            }
        }

        private static DesignPiece CurrentPiece(DesignCandidate candidate, int slotType)
        {
            return candidate.Pieces.FirstOrDefault(p => p.PieceType == slotType);
        }

        /// <summary>Returns a new candidate with the given slot's piece replaced (or added, if absent).</summary>
        private static DesignCandidate WithPiece(DesignCandidate source, int slotType, string pieceId, int pieceTier, int scalePercentage)
        {
            var pieces = new List<DesignPiece>();
            var replaced = false;
            foreach (var piece in source.Pieces)
            {
                if (piece.PieceType == slotType)
                {
                    pieces.Add(new DesignPiece(pieceId, slotType, pieceTier, scalePercentage));
                    replaced = true;
                }
                else
                {
                    pieces.Add(piece);
                }
            }
            if (!replaced)
            {
                pieces.Add(new DesignPiece(pieceId, slotType, pieceTier, scalePercentage));
            }
            return new DesignCandidate(source.TemplateId, pieces);
        }

        private static string DesignKey(DesignCandidate candidate)
        {
            // Order by PieceType (rather than list order) so two candidates that describe the same
            // design - just with pieces built up in a different sequence - hit the same cache entry.
            var parts = candidate.Pieces
                .OrderBy(p => p.PieceType)
                .Select(p => $"{p.PieceType}:{p.PieceId}:{p.PieceTier}:{p.ScalePercentage}");
            return candidate.TemplateId + "|" + string.Join(";", parts);
        }

        /// <summary>
        /// Mutable bookkeeping threaded through one <see cref="Optimize"/> call: the evaluation
        /// cache/budget and the single best LEGAL candidate seen so far. Kept as its own type
        /// (rather than ref parameters or ad-hoc closures) so <see cref="OptimizeSlot"/> and
        /// <see cref="OptimizeScale"/> read as the staged policy, not as budget plumbing.
        /// </summary>
        private sealed class SearchState
        {
            private readonly IDesignEvaluator _evaluator;
            private readonly OptimizerOptions _options;
            private readonly HashSet<string> _availablePieceIds;
            private readonly Dictionary<string, DesignEvaluation> _cache = new Dictionary<string, DesignEvaluation>();

            private DesignCandidate _bestLegalCandidate;
            private DesignEvaluation _bestLegalEvaluation;
            private float _bestLegalScore = float.NegativeInfinity;
            private int _difficultyCap;
            private bool _capRaised;

            // The catalogue-only design closest to the cap from above: lowest difficulty, then score.
            private DesignCandidate _closestAboveCap;
            private DesignEvaluation _closestAboveCapEvaluation;
            private float _closestAboveCapScore;

            public int EvaluationsUsed { get; private set; }
            public bool BudgetExhausted { get; private set; }

            public SearchState(IDesignEvaluator evaluator, PieceCatalogue catalogue, OptimizerOptions options)
            {
                _evaluator = evaluator;
                _options = options;
                _difficultyCap = options.MaxDifficulty;
                _availablePieceIds = new HashSet<string>(catalogue.AvailablePieces.Select(p => p.PieceId));
            }

            /// <summary>
            /// Evaluates a candidate, or returns the cached result for an identical one so the fixed
            /// budget is spent only on genuinely new designs (never twice on the same candidate
            /// identity). Returns null once the budget is exhausted OR <see cref="OptimizerOptions.ShouldAbort"/>
            /// trips - callers must stop immediately (rule 5), not substitute a fallback value. This
            /// is the single place both stop conditions are consulted, so every stage of the staged
            /// search (blade/handle/guard/pommel, then scale) reacts to an abort exactly as promptly
            /// as it already reacts to the count budget - the check happens BEFORE the expensive
            /// evaluator call, never after, so an abort can never let one more real engine call
            /// through than the count budget already would.
            /// </summary>
            public DesignEvaluation TryEvaluate(DesignCandidate candidate)
            {
                var key = DesignKey(candidate);
                DesignEvaluation cached;
                if (_cache.TryGetValue(key, out cached))
                {
                    return cached;
                }

                if (EvaluationsUsed >= _options.EvaluationBudget || ShouldAbortNow())
                {
                    BudgetExhausted = true;
                    return null;
                }

                var evaluation = _evaluator.Evaluate(candidate);
                EvaluationsUsed++;
                _cache[key] = evaluation;
                return evaluation;
            }

            /// <summary>
            /// A null <see cref="OptimizerOptions.ShouldAbort"/> (every existing test, and every
            /// caller that does not need a wall-clock cap) must never call through a delegate at
            /// all - not just "always return false" - so this stays a plain short-circuited
            /// boolean expression rather than defaulting <c>ShouldAbort</c> to a no-op lambda,
            /// keeping the null case exactly as cheap and exactly as behaviourally inert as before
            /// this hook existed (AC8).
            /// </summary>
            private bool ShouldAbortNow()
            {
                return _options.ShouldAbort != null && _options.ShouldAbort();
            }

            /// <summary>A null evaluation (budget ran out before it could be measured) ranks worst.</summary>
            public CandidateRank RankOf(DesignCandidate candidate, DesignEvaluation evaluation)
            {
                return evaluation == null
                    ? CandidateRank.Worst
                    : new CandidateRank(IsLegal(candidate, evaluation), ShortfallOf(evaluation), evaluation.Difficulty,
                        CombatScoreOf(evaluation));
            }

            public float CombatScoreOf(DesignEvaluation evaluation)
            {
                return WeaponScorer.Score(evaluation.Stats, _options.Context, _options.Weights, _options.Reference).CombatTotal;
            }

            /// <summary>A design that could not be built is further from an order than any built one.</summary>
            private static float ShortfallOf(DesignEvaluation evaluation)
            {
                return evaluation.Difficulty == int.MaxValue ? float.PositiveInfinity : evaluation.OrderShortfall;
            }

            /// <summary>
            /// A candidate is legal only if it meets the order (when there is one) AND the smith can
            /// craft it (difficulty within skill, AC4) AND every one of its pieces is drawn from the catalogue's unlocked universe
            /// (AC3) - a design that reuses a piece id the catalogue never offered is not a real
            /// option, even if the evaluator happens to report a low difficulty for it.
            /// </summary>
            public bool IsLegal(DesignCandidate candidate, DesignEvaluation evaluation)
            {
                return evaluation.OrderShortfall <= 0f && evaluation.Difficulty <= _difficultyCap && AllPiecesInCatalogue(candidate);
            }

            private bool AllPiecesInCatalogue(DesignCandidate candidate)
            {
                return candidate.Pieces.All(p => _availablePieceIds.Contains(p.PieceId));
            }

            public void ConsiderForBestLegal(DesignCandidate candidate, DesignEvaluation evaluation)
            {
                if (evaluation == null)
                {
                    return;
                }

                if (!IsLegal(candidate, evaluation))
                {
                    // int.MaxValue = the evaluator could not build the design: nothing to offer. A design
                    // failing the order is nothing to offer at any difficulty.
                    if (ShortfallOf(evaluation) <= 0f && AllPiecesInCatalogue(candidate))
                    {
                        ConsiderAsClosestAboveCap(candidate, evaluation);
                    }
                    return;
                }

                var score = CombatScoreOf(evaluation);
                if (_bestLegalCandidate == null || score > _bestLegalScore)
                {
                    _bestLegalCandidate = candidate;
                    _bestLegalEvaluation = evaluation;
                    _bestLegalScore = score;
                }
            }

            private void ConsiderAsClosestAboveCap(DesignCandidate candidate, DesignEvaluation evaluation)
            {
                var score = CombatScoreOf(evaluation);
                if (_closestAboveCap == null
                    || evaluation.Difficulty < _closestAboveCapEvaluation.Difficulty
                    || (evaluation.Difficulty == _closestAboveCapEvaluation.Difficulty && score > _closestAboveCapScore))
                {
                    _closestAboveCap = candidate;
                    _closestAboveCapEvaluation = evaluation;
                    _closestAboveCapScore = score;
                }
            }

            /// <summary>
            /// When nothing within the smith's skill was found, makes the closest design above it the
            /// best one so far and raises the cap to its difficulty. False when there is no such design.
            /// </summary>
            public bool TryRaiseCapToClosestDesign(out DesignCandidate closest)
            {
                closest = _closestAboveCap;
                if (_bestLegalCandidate != null || _closestAboveCap == null)
                {
                    return false;
                }

                _capRaised = true;
                _difficultyCap = _closestAboveCapEvaluation.Difficulty;
                ConsiderForBestLegal(_closestAboveCap, _closestAboveCapEvaluation);
                return true;
            }

            /// <summary>
            /// Never null, never throws (hard rule): the best legal design found anywhere during the
            /// search, or - if none was ever legal, e.g. even the seed is illegal and no catalogue
            /// swap fixed that (FINDING 1) - the seed itself, scored honestly if it could be
            /// evaluated at all, with <see cref="OptimizationResult.HasLegalResult"/> set to false so
            /// callers know it was never verified and must not present it as a suggestion.
            /// </summary>
            public OptimizationResult BuildResult(DesignCandidate seed)
            {
                if (_bestLegalCandidate != null)
                {
                    var score = WeaponScorer.Score(_bestLegalEvaluation.Stats, _options.Context, _options.Weights, _options.Reference);
                    return new OptimizationResult(_bestLegalCandidate, true, score, EvaluationsUsed, BudgetExhausted,
                        bestDifficulty: _bestLegalEvaluation.Difficulty, exceededDifficultyCap: _capRaised);
                }

                var seedEvaluation = TryEvaluate(seed);
                var seedScore = seedEvaluation != null
                    ? WeaponScorer.Score(seedEvaluation.Stats, _options.Context, _options.Weights, _options.Reference)
                    : null;
                return new OptimizationResult(seed, false, seedScore, EvaluationsUsed, BudgetExhausted);
            }
        }
    }
}
