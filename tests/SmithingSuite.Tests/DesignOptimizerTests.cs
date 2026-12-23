using System;
using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Red-state tests for the not-yet-implemented <c>SmithingSuite.Advisor.DesignOptimizer</c>
    /// (SPEC-SLICE4-5.md TODO 6, covering AC3-AC8). Written first per TDD: these must fail to
    /// compile until the optimizer types exist, and then pass once the staged search respects the
    /// catalogue (unlocked parts only), the difficulty gate, stays within the seed's template,
    /// actually varies scale, and respects its evaluation budget deterministically.
    ///
    /// The fake <see cref="IDesignEvaluator"/> below never calls the real engine: it wraps a pure,
    /// deterministic function of the candidate's pieces (id / type / tier / scale) that each test
    /// supplies, plus an invocation counter, so the search can be driven and asserted on without a
    /// game install.
    /// </summary>
    public class DesignOptimizerTests
    {
        private const int BladeType = 0;
        private const int GuardType = 1;
        private const int HandleType = 2;
        private const int PommelType = 3;

        private sealed class FakeDesignEvaluator : IDesignEvaluator
        {
            private readonly Func<DesignCandidate, DesignEvaluation> _evaluate;

            public FakeDesignEvaluator(Func<DesignCandidate, DesignEvaluation> evaluate)
            {
                _evaluate = evaluate;
            }

            public int InvocationCount { get; private set; }

            public DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                InvocationCount++;
                return _evaluate(candidate);
            }
        }

        private static DesignPiece Piece(string id, int pieceType, int tier, int scale = 100)
            => new DesignPiece(id, pieceType, tier, scale);

        private static DesignCandidate Candidate(string templateId, params DesignPiece[] pieces)
            => new DesignCandidate(templateId, pieces);

        private static WeaponStats Stats(float damage, DamageKind damageType = DamageKind.Cut, float speed = 100f, float handling = 80f, float length = 90f)
            => new WeaponStats(speed, damage, damageType, speed, damage, damageType, handling, length, 1.2f, 3, 300);

        private static void AssertSameDesign(DesignCandidate a, DesignCandidate b)
        {
            Assert.Equal(a.TemplateId, b.TemplateId);

            var aSorted = a.Pieces.OrderBy(p => p.PieceType).ToList();
            var bSorted = b.Pieces.OrderBy(p => p.PieceType).ToList();
            Assert.Equal(aSorted.Count, bSorted.Count);
            for (var i = 0; i < aSorted.Count; i++)
            {
                Assert.Equal(aSorted[i].PieceId, bSorted[i].PieceId);
                Assert.Equal(aSorted[i].ScalePercentage, bSorted[i].ScalePercentage);
            }
        }

        [Fact]
        public void Optimize_SuggestsTheClearlyStrongerBladeOverASlightlyFasterWeakOne()
        {
            var weak = Piece("blade-fast-weak", BladeType, tier: 1);
            var strong = Piece("blade-strong", BladeType, tier: 2);
            var seed = Candidate("one-handed-sword", weak);
            var catalogue = new PieceCatalogue("one-handed-sword", new[] { weak, strong }, new[] { 100 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                var isStrong = candidate.Pieces.Single().PieceId == "blade-strong";
                return new DesignEvaluation(isStrong
                    ? Stats(80f, speed: 92f, handling: 92f, length: 81f)
                    : Stats(55f, speed: 105f, handling: 105f, length: 81f), difficulty: 10);
            }

            var options = new OptimizerOptions(200, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot),
                ScoreReference.Typical, maxDifficulty: 100);

            var result = new DesignOptimizer(new FakeDesignEvaluator(Evaluate)).Optimize(seed, catalogue, options);

            Assert.Equal("blade-strong", result.Best.Pieces.Single().PieceId);
        }

        [Fact]
        public void Optimize_NeverProposesAPieceThatIsNotInTheCatalogue() // AC3
        {
            // The seed currently carries a legendary blade that scores enormously well in this
            // fake, but is NOT among the smith's unlocked parts (catalogue.AvailablePieces). If the
            // optimizer ever trusted the seed's own pieces instead of re-deriving everything from
            // the catalogue, it would keep this "temptation" - it must not.
            var seed = Candidate(
                "one-handed-sword",
                Piece("blade-forbidden-legendary", BladeType, tier: 6),
                Piece("guard-basic", GuardType, tier: 1),
                Piece("handle-basic", HandleType, tier: 1),
                Piece("pommel-basic", PommelType, tier: 1));

            var catalogue = new PieceCatalogue(
                "one-handed-sword",
                new[]
                {
                    Piece("blade-basic", BladeType, tier: 1),
                    Piece("blade-decent", BladeType, tier: 2),
                    Piece("guard-basic", GuardType, tier: 1),
                    Piece("handle-basic", HandleType, tier: 1),
                    Piece("pommel-basic", PommelType, tier: 1),
                },
                new[] { 100 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                var blade = candidate.Pieces.First(p => p.PieceType == BladeType);
                var damage = blade.PieceId == "blade-forbidden-legendary" ? 500f : 20f + blade.PieceTier * 10f;
                return new DesignEvaluation(Stats(damage), difficulty: 10);
            }

            var evaluator = new FakeDesignEvaluator(Evaluate);
            var optimizer = new DesignOptimizer(evaluator);
            var options = new OptimizerOptions(
                evaluationBudget: 200,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100);

            var result = optimizer.Optimize(seed, catalogue, options);

            var availableIds = catalogue.AvailablePieces.Select(p => p.PieceId).ToHashSet();
            Assert.All(result.Best.Pieces, piece => Assert.Contains(piece.PieceId, availableIds));
            Assert.DoesNotContain(result.Best.Pieces, piece => piece.PieceId == "blade-forbidden-legendary");
        }

        [Fact]
        public void Optimize_NeverProposesADesignWhoseDifficultyExceedsMaxDifficulty() // AC4
        {
            // blade-expensive scores far higher but pushes difficulty past the smith's skill;
            // blade-cheap is the only blade that keeps the design legal.
            var seed = Candidate(
                "dagger",
                Piece("blade-cheap", BladeType, tier: 1),
                Piece("guard-basic", GuardType, tier: 1),
                Piece("handle-basic", HandleType, tier: 1),
                Piece("pommel-basic", PommelType, tier: 1));

            var catalogue = new PieceCatalogue(
                "dagger",
                new[]
                {
                    Piece("blade-cheap", BladeType, tier: 1),
                    Piece("blade-expensive", BladeType, tier: 9),
                    Piece("guard-basic", GuardType, tier: 1),
                    Piece("handle-basic", HandleType, tier: 1),
                    Piece("pommel-basic", PommelType, tier: 1),
                },
                new[] { 100 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                var blade = candidate.Pieces.First(p => p.PieceType == BladeType);
                var damage = 20f + blade.PieceTier * 10f;
                var difficulty = blade.PieceTier * 10; // tier 9 -> 90 (illegal), tier 1 -> 10 (legal)
                return new DesignEvaluation(Stats(damage), difficulty);
            }

            var evaluator = new FakeDesignEvaluator(Evaluate);
            var optimizer = new DesignOptimizer(evaluator);
            var options = new OptimizerOptions(
                evaluationBudget: 200,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 50);

            var result = optimizer.Optimize(seed, catalogue, options);

            var bladeUsed = result.Best.Pieces.First(p => p.PieceType == BladeType);
            Assert.NotEqual("blade-expensive", bladeUsed.PieceId);

            var evaluationOfBest = Evaluate(result.Best);
            Assert.True(evaluationOfBest.Difficulty <= options.MaxDifficulty,
                $"Best design's difficulty {evaluationOfBest.Difficulty} exceeds MaxDifficulty {options.MaxDifficulty}.");
        }

        [Fact]
        public void ShippedScaleSteps_StayWithinVanillasScaleSliderRange() // AC8
        {
            // Vanilla's piece-grid slider is -10..10 around 100 %, i.e. 90..110.
            Assert.All(AdvisorSearchPolicy.ScaleSteps, s => Assert.InRange(s, 90, 110));
            Assert.Contains(AdvisorSearchPolicy.DefaultScalePercentage, AdvisorSearchPolicy.ScaleSteps);
        }

        [Fact]
        public void Optimize_WhenEveryDesignIsAboveTheCap_OffersTheBestDesignAtTheLowestReachableDifficulty() // AC9
        {
            // The live case: smith skill 45, every piece tier >= 1 and vanilla difficulty = tier * 50,
            // so 50 is the floor. Among the difficulty-50 designs the best-scoring one must win; the
            // stronger tier-2 blade must not (it is further from the smith's skill).
            var seed = Candidate("mace", Piece("blade-2", BladeType, 2), Piece("handle-2", HandleType, 2));
            var catalogue = new PieceCatalogue(
                "mace",
                new[]
                {
                    Piece("blade-weak", BladeType, 1), Piece("blade-strong", BladeType, 1), Piece("blade-2", BladeType, 2),
                    Piece("handle-1", HandleType, 1), Piece("handle-2", HandleType, 2),
                },
                new[] { 100 });
            var evaluator = new FakeDesignEvaluator(c =>
            {
                var blade = c.Pieces.First(p => p.PieceType == BladeType);
                var handle = c.Pieces.First(p => p.PieceType == HandleType);
                var damage = blade.PieceId == "blade-weak" ? 10f : blade.PieceId == "blade-strong" ? 30f : 80f;
                return new DesignEvaluation(Stats(damage), difficulty: 25 * (blade.PieceTier + handle.PieceTier));
            });
            var options = new OptimizerOptions(200, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical, maxDifficulty: 45);

            var result = new DesignOptimizer(evaluator).Optimize(seed, catalogue, options);

            Assert.True(result.HasLegalResult); // verified against the catalogue: may be applied
            Assert.True(result.ExceededDifficultyCap); // ... but above the smith's skill
            Assert.Equal(50, result.BestDifficulty);
            Assert.Equal("blade-strong", result.Best.Pieces.First(p => p.PieceType == BladeType).PieceId);
            Assert.Equal("handle-1", result.Best.Pieces.First(p => p.PieceType == HandleType).PieceId);
        }

        [Fact]
        public void Optimize_WithTwoSlotsDrivingDifficulty_FindsTheLegalDesignInsteadOfFollowingIllegalHighTiers() // K2
        {
            // difficulty = 10 * (bladeTier + handleTier), skill cap 40, seed T5/T5 (100). Score rises
            // with tier, so a score-only per-slot pick climbs the illegal path; the only legal designs
            // (e.g. T1/T1 = 20) are never evaluated unless illegal candidates rank by lower difficulty.
            var seed = Candidate("sword", Piece("blade-5", BladeType, 5), Piece("handle-5", HandleType, 5));
            var pieces = new List<DesignPiece>();
            for (var t = 1; t <= 5; t++)
            {
                pieces.Add(Piece("blade-" + t, BladeType, t));
                pieces.Add(Piece("handle-" + t, HandleType, t));
            }
            var catalogue = new PieceCatalogue("sword", pieces, new[] { 100 });
            var evaluator = new FakeDesignEvaluator(c =>
            {
                var b = c.Pieces.First(p => p.PieceType == BladeType).PieceTier;
                var h = c.Pieces.First(p => p.PieceType == HandleType).PieceTier;
                return new DesignEvaluation(Stats(10f * b + 5f * h), difficulty: 10 * (b + h));
            });
            var options = new OptimizerOptions(500, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical, maxDifficulty: 40);

            var result = new DesignOptimizer(evaluator).Optimize(seed, catalogue, options);

            Assert.True(result.HasLegalResult);
            Assert.False(result.ExceededDifficultyCap);
            Assert.True(result.BestDifficulty <= 40);
        }

        [Fact]
        public void Optimize_WhenTheEngineCanEvaluateNoDesign_OffersNothing()
        {
            // int.MaxValue is the evaluator's "unusable design" answer: never a closest-above-skill offer.
            var seed = Candidate("mace", Piece("blade-a", BladeType, 1));
            var catalogue = new PieceCatalogue("mace", new[] { Piece("blade-a", BladeType, 1) }, new[] { 100 });
            var evaluator = new FakeDesignEvaluator(c => new DesignEvaluation(Stats(0f), difficulty: int.MaxValue));
            var options = new OptimizerOptions(200, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical, maxDifficulty: 45);

            var result = new DesignOptimizer(evaluator).Optimize(seed, catalogue, options);

            Assert.False(result.HasLegalResult);
            Assert.False(result.ExceededDifficultyCap);
        }

        [Fact]
        public void Optimize_WhenBudgetAbortsBeforeFindingADesignWithinSkill_OffersWhatItVerified() // K2
        {
            var seed = Candidate("dagger", Piece("blade-a", BladeType, tier: 5), Piece("guard-a", GuardType, tier: 1));
            var catalogue = new PieceCatalogue(
                "dagger",
                new[] { Piece("blade-a", BladeType, tier: 5), Piece("blade-b", BladeType, tier: 1), Piece("guard-a", GuardType, tier: 1) },
                new[] { 100 });
            var evaluator = new FakeDesignEvaluator(c => new DesignEvaluation(Stats(30f), difficulty: 200));
            // Budget 1 = only the seed is evaluated (illegal); the rest was never explored.
            var options = new OptimizerOptions(1, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical, maxDifficulty: 40);

            var result = new DesignOptimizer(evaluator).Optimize(seed, catalogue, options);

            // The verified seed is still offered, marked above skill and as a budget-limited result.
            Assert.True(result.HasLegalResult);
            Assert.True(result.BudgetExhausted);
            Assert.True(result.ExceededDifficultyCap);
            Assert.Equal(200, result.BestDifficulty);
        }

        [Fact]
        public void Optimize_AcceptsADesignWhoseDifficultyEqualsTheCap() // K2
        {
            var seed = Candidate("dagger", Piece("blade-a", BladeType, tier: 4));
            var catalogue = new PieceCatalogue("dagger", new[] { Piece("blade-a", BladeType, tier: 4) }, new[] { 100 });
            var evaluator = new FakeDesignEvaluator(c => new DesignEvaluation(Stats(30f), difficulty: 40));
            var options = new OptimizerOptions(50, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical, maxDifficulty: 40);

            var result = new DesignOptimizer(evaluator).Optimize(seed, catalogue, options);

            Assert.True(result.HasLegalResult);
            Assert.Equal(40, result.BestDifficulty);
        }

        [Fact]
        public void Optimize_WithAnEmptyCatalogueSlot_DoesNotBlameTheDifficultyCap() // W2
        {
            // No guard in the catalogue and the seed's guard is not a catalogue piece: nothing legal
            // can ever exist, but difficulty is not the reason (it is within the cap).
            var seed = Candidate("dagger", Piece("blade-a", BladeType, 1), Piece("guard-x", GuardType, 1));
            var catalogue = new PieceCatalogue("dagger", new[] { Piece("blade-a", BladeType, 1) }, new[] { 100 });
            var evaluator = new FakeDesignEvaluator(c => new DesignEvaluation(Stats(30f), difficulty: 10));
            var options = new OptimizerOptions(50, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical, maxDifficulty: 40);

            var result = new DesignOptimizer(evaluator).Optimize(seed, catalogue, options);

            Assert.False(result.HasLegalResult);
            Assert.False(result.ExceededDifficultyCap);
        }

        [Fact]
        public void Optimize_EveryScaleInTheResultWithShippedStepsLiesInVanillasSliderRange() // AC8
        {
            var seed = Candidate("sword", Piece("blade-a", BladeType, 1), Piece("guard-a", GuardType, 1));
            var catalogue = new PieceCatalogue(
                "sword",
                new[] { Piece("blade-a", BladeType, 1), Piece("guard-a", GuardType, 1) },
                AdvisorSearchPolicy.ScaleSteps);
            var evaluator = new FakeDesignEvaluator(c =>
                new DesignEvaluation(Stats(c.Pieces.Sum(p => p.ScalePercentage) / 10f), difficulty: 10));
            var options = new OptimizerOptions(500, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical, maxDifficulty: 50);

            var result = new DesignOptimizer(evaluator).Optimize(seed, catalogue, options);

            Assert.All(result.Best.Pieces, p => Assert.InRange(p.ScalePercentage, 90, 110));
        }

        [Fact]
        public void Optimize_WithSkillAsCap_ReturnsADesignWithinItAndReportsItsDifficulty() // AC9
        {
            var seed = Candidate("dagger", Piece("blade-cheap", BladeType, tier: 1));
            var catalogue = new PieceCatalogue(
                "dagger",
                new[] { Piece("blade-cheap", BladeType, tier: 1), Piece("blade-expensive", BladeType, tier: 9) },
                new[] { 100 });
            var evaluator = new FakeDesignEvaluator(c =>
            {
                var tier = c.Pieces.First(p => p.PieceType == BladeType).PieceTier;
                return new DesignEvaluation(Stats(20f + tier * 10f), difficulty: tier * 10);
            });
            var options = new OptimizerOptions(200, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical, maxDifficulty: 50);

            var result = new DesignOptimizer(evaluator).Optimize(seed, catalogue, options);

            Assert.True(result.HasLegalResult);
            Assert.False(result.ExceededDifficultyCap);
            Assert.Equal(10, result.BestDifficulty);
        }

        [Fact]
        public void Optimize_OnlyEverProposesDesignsWithinTheSeedsTemplate() // AC5
        {
            var seed = Candidate(
                "two-handed-sword",
                Piece("blade-a", BladeType, tier: 1),
                Piece("guard-a", GuardType, tier: 1),
                Piece("handle-a", HandleType, tier: 1),
                Piece("pommel-a", PommelType, tier: 1));

            var catalogue = new PieceCatalogue(
                "two-handed-sword",
                new[]
                {
                    Piece("blade-a", BladeType, tier: 1),
                    Piece("blade-b", BladeType, tier: 2),
                    Piece("guard-a", GuardType, tier: 1),
                    Piece("handle-a", HandleType, tier: 1),
                    Piece("pommel-a", PommelType, tier: 1),
                },
                new[] { 100, 120 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                var tierSum = candidate.Pieces.Sum(p => p.PieceTier);
                return new DesignEvaluation(Stats(20f + tierSum * 5f), difficulty: 10);
            }

            var evaluator = new FakeDesignEvaluator(Evaluate);
            var optimizer = new DesignOptimizer(evaluator);
            var options = new OptimizerOptions(
                evaluationBudget: 100,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100);

            var result = optimizer.Optimize(seed, catalogue, options);

            // The optimizer only ever searches within the template it was handed - never a
            // different weapon form.
            Assert.Equal("two-handed-sword", result.Best.TemplateId);
        }

        [Fact]
        public void Optimize_ActuallyVariesScalePercentageWhenItImprovesTheScore() // AC6
        {
            var seed = Candidate(
                "polearm",
                Piece("blade-a", BladeType, tier: 1, scale: 100),
                Piece("guard-a", GuardType, tier: 1, scale: 100),
                Piece("handle-a", HandleType, tier: 1, scale: 100),
                Piece("pommel-a", PommelType, tier: 1, scale: 100));

            var catalogue = new PieceCatalogue(
                "polearm",
                new[]
                {
                    Piece("blade-a", BladeType, tier: 1),
                    Piece("guard-a", GuardType, tier: 1),
                    Piece("handle-a", HandleType, tier: 1),
                    Piece("pommel-a", PommelType, tier: 1),
                },
                new[] { 80, 100, 120, 140 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                // Score increases monotonically with the blade's scale, so a genuine search - not
                // decoration - is required to find the improvement over the seed's 100%. Difficulty
                // stays flat and legal at every scale step so this AC is isolated from AC4.
                var blade = candidate.Pieces.First(p => p.PieceType == BladeType);
                var damage = 20f + (blade.ScalePercentage - 100) * 0.5f;
                return new DesignEvaluation(Stats(damage), difficulty: 10);
            }

            var evaluator = new FakeDesignEvaluator(Evaluate);
            var optimizer = new DesignOptimizer(evaluator);
            var options = new OptimizerOptions(
                evaluationBudget: 200,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100);

            var result = optimizer.Optimize(seed, catalogue, options);

            var bladeUsed = result.Best.Pieces.First(p => p.PieceType == BladeType);
            Assert.True(bladeUsed.ScalePercentage > 100,
                $"Winning scale {bladeUsed.ScalePercentage} should exceed the seed's 100% - scale must be searched, not decoration.");
        }

        [Fact]
        public void Optimize_WithTheShippedAdvisorSearchPolicyScaleSteps_ActuallyVariesScale() // AC6, against shipped values
        {
            // AdvisorSearchPolicy.ScaleSteps (src/Advisor/AdvisorSearchPolicy.cs) is the ONLY scale
            // set WeaponDesignAdvisorMixin.BuildCatalogue ever hands to the optimizer at runtime -
            // Optimize_ActuallyVariesScalePercentageWhenItImprovesTheScore above (and every other AC6
            // test) supplies its own synthetic scale set instead, so it would stay green even if the
            // shipped steps were ever narrowed to a single value and scale search silently stopped
            // doing anything in the real game. This test closes that gap by running the actual
            // production values.
            var seed = Candidate(
                "polearm",
                Piece("blade-a", BladeType, tier: 1, scale: AdvisorSearchPolicy.DefaultScalePercentage),
                Piece("guard-a", GuardType, tier: 1, scale: AdvisorSearchPolicy.DefaultScalePercentage),
                Piece("handle-a", HandleType, tier: 1, scale: AdvisorSearchPolicy.DefaultScalePercentage),
                Piece("pommel-a", PommelType, tier: 1, scale: AdvisorSearchPolicy.DefaultScalePercentage));

            var catalogue = new PieceCatalogue(
                "polearm",
                new[]
                {
                    Piece("blade-a", BladeType, tier: 1),
                    Piece("guard-a", GuardType, tier: 1),
                    Piece("handle-a", HandleType, tier: 1),
                    Piece("pommel-a", PommelType, tier: 1),
                },
                AdvisorSearchPolicy.ScaleSteps);

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                // Score increases monotonically with the blade's scale, so a genuine search over the
                // shipped steps - not decoration - is required to find the improvement over the
                // seed's default scale.
                var blade = candidate.Pieces.First(p => p.PieceType == BladeType);
                var damage = 20f + (blade.ScalePercentage - AdvisorSearchPolicy.DefaultScalePercentage) * 0.5f;
                return new DesignEvaluation(Stats(damage), difficulty: 10);
            }

            var evaluator = new FakeDesignEvaluator(Evaluate);
            var optimizer = new DesignOptimizer(evaluator);
            var options = new OptimizerOptions(
                evaluationBudget: 200,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100);

            var result = optimizer.Optimize(seed, catalogue, options);

            var bladeUsed = result.Best.Pieces.First(p => p.PieceType == BladeType);
            Assert.True(bladeUsed.ScalePercentage > AdvisorSearchPolicy.DefaultScalePercentage,
                $"Winning scale {bladeUsed.ScalePercentage} should exceed the default {AdvisorSearchPolicy.DefaultScalePercentage}% using the shipped AdvisorSearchPolicy.ScaleSteps.");
        }

        [Fact]
        public void Optimize_NeverExceedsTheEvaluationBudgetAndFlagsExhaustion() // AC7
        {
            var seed = Candidate(
                "great-axe",
                Piece("blade-0", BladeType, tier: 1),
                Piece("guard-a", GuardType, tier: 1),
                Piece("handle-a", HandleType, tier: 1),
                Piece("pommel-a", PommelType, tier: 1));

            // A blade catalogue far larger than the tiny budget below, so exhaustion inside the
            // blade stage of the staged search is unavoidable for any reasonable implementation.
            var blades = Enumerable.Range(0, 40)
                .Select(i => Piece($"blade-{i}", BladeType, tier: 1 + i % 6))
                .ToList();
            var pieces = new List<DesignPiece>(blades)
            {
                Piece("guard-a", GuardType, tier: 1),
                Piece("handle-a", HandleType, tier: 1),
                Piece("pommel-a", PommelType, tier: 1),
            };
            var catalogue = new PieceCatalogue("great-axe", pieces, new[] { 80, 100, 120 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                var tierSum = candidate.Pieces.Sum(p => p.PieceTier);
                return new DesignEvaluation(Stats(20f + tierSum * 5f), difficulty: 10);
            }

            var evaluator = new FakeDesignEvaluator(Evaluate);
            var optimizer = new DesignOptimizer(evaluator);
            var options = new OptimizerOptions(
                evaluationBudget: 5,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100);

            var result = optimizer.Optimize(seed, catalogue, options);

            // Never null, never throws, always a best-so-far - even when the budget cannot cover
            // the search space.
            Assert.NotNull(result);
            Assert.NotNull(result.Best);
            Assert.True(result.EvaluationsUsed <= options.EvaluationBudget,
                $"EvaluationsUsed {result.EvaluationsUsed} exceeds budget {options.EvaluationBudget}.");
            Assert.True(result.BudgetExhausted, "A search space this large against a budget of 5 must exhaust the budget.");
        }

        [Fact]
        public void Optimize_IsDeterministicAcrossRepeatedRunsWithIdenticalInputs() // AC8
        {
            var seed = Candidate(
                "one-handed-sword",
                Piece("blade-a", BladeType, tier: 1),
                Piece("guard-a", GuardType, tier: 1),
                Piece("handle-a", HandleType, tier: 1),
                Piece("pommel-a", PommelType, tier: 1));

            var catalogue = new PieceCatalogue(
                "one-handed-sword",
                new[]
                {
                    Piece("blade-a", BladeType, tier: 1),
                    Piece("blade-b", BladeType, tier: 3),
                    Piece("blade-c", BladeType, tier: 2),
                    Piece("guard-a", GuardType, tier: 1),
                    Piece("handle-a", HandleType, tier: 1),
                    Piece("pommel-a", PommelType, tier: 1),
                },
                new[] { 90, 100, 110 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                var blade = candidate.Pieces.First(p => p.PieceType == BladeType);
                var damage = 20f + blade.PieceTier * 7f + (blade.ScalePercentage - 100) * 0.3f;
                return new DesignEvaluation(Stats(damage), difficulty: 10);
            }

            var options = new OptimizerOptions(
                evaluationBudget: 100,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100);

            var firstEvaluator = new FakeDesignEvaluator(Evaluate);
            var firstResult = new DesignOptimizer(firstEvaluator).Optimize(seed, catalogue, options);

            var secondEvaluator = new FakeDesignEvaluator(Evaluate);
            var secondResult = new DesignOptimizer(secondEvaluator).Optimize(seed, catalogue, options);

            AssertSameDesign(firstResult.Best, secondResult.Best);
            Assert.Equal(firstResult.EvaluationsUsed, secondResult.EvaluationsUsed);
        }

        [Fact]
        public void Optimize_NeverPresentsAnIllegalSeedAsALegalSuggestionWhenNoCatalogueCandidateCanFixIt()
        {
            // The seed's pommel is not part of the catalogue at all, and the catalogue offers NO
            // pommel candidates whatsoever - OptimizeSlot bails out early for an empty slot
            // candidate list, so this illegal piece can never be swapped out. Every candidate the
            // search ever builds therefore still carries "pommel-illegal" and is illegal (IsLegal
            // requires ALL pieces to be in the catalogue) - _bestLegalCandidate must stay null for
            // the whole run, and BuildResult must be honest about that via HasLegalResult rather
            // than silently handing back the illegal seed as if it were verified.
            var seed = Candidate(
                "one-handed-sword",
                Piece("blade-basic", BladeType, tier: 1),
                Piece("guard-basic", GuardType, tier: 1),
                Piece("handle-basic", HandleType, tier: 1),
                Piece("pommel-illegal", PommelType, tier: 1));

            var catalogue = new PieceCatalogue(
                "one-handed-sword",
                new[]
                {
                    Piece("blade-basic", BladeType, tier: 1),
                    Piece("blade-decent", BladeType, tier: 2),
                    Piece("guard-basic", GuardType, tier: 1),
                    Piece("handle-basic", HandleType, tier: 1),
                    // Deliberately NO PommelType piece anywhere in the catalogue.
                },
                new[] { 100 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                return new DesignEvaluation(Stats(50f), difficulty: 10);
            }

            var evaluator = new FakeDesignEvaluator(Evaluate);
            var optimizer = new DesignOptimizer(evaluator);
            var options = new OptimizerOptions(
                evaluationBudget: 200,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100);

            var result = optimizer.Optimize(seed, catalogue, options);

            Assert.NotNull(result);
            Assert.NotNull(result.Best); // never null (hard rule) ...
            Assert.False(result.HasLegalResult); // ... but must not be claimed legal (FINDING 1).
        }

        [Fact]
        public void Optimize_WithShouldAbortTrueImmediately_ReturnsWithoutThrowingAndFlagsAborted()
        {
            // The abort predicate trips before even the seed's own evaluation runs - the search
            // must still behave per the class's hard rule (never null, never throws) and be honest
            // that nothing was ever verified.
            var seed = Candidate(
                "one-handed-sword",
                Piece("blade-basic", BladeType, tier: 1),
                Piece("guard-basic", GuardType, tier: 1),
                Piece("handle-basic", HandleType, tier: 1),
                Piece("pommel-basic", PommelType, tier: 1));

            var catalogue = new PieceCatalogue(
                "one-handed-sword",
                new[]
                {
                    Piece("blade-basic", BladeType, tier: 1),
                    Piece("blade-decent", BladeType, tier: 2),
                    Piece("guard-basic", GuardType, tier: 1),
                    Piece("handle-basic", HandleType, tier: 1),
                    Piece("pommel-basic", PommelType, tier: 1),
                },
                new[] { 100 });

            DesignEvaluation Evaluate(DesignCandidate candidate) => new DesignEvaluation(Stats(50f), difficulty: 10);

            var evaluator = new FakeDesignEvaluator(Evaluate);
            var optimizer = new DesignOptimizer(evaluator);
            var options = new OptimizerOptions(
                evaluationBudget: 200,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100,
                shouldAbort: () => true);

            var result = optimizer.Optimize(seed, catalogue, options);

            Assert.NotNull(result);
            Assert.NotNull(result.Best); // never null (hard rule), even when aborted on the very first check
            Assert.True(result.BudgetExhausted, "An immediate abort must be reported the same way budget exhaustion is.");
            Assert.Equal(0, evaluator.InvocationCount); // the real engine call never ran even once
            Assert.False(result.HasLegalResult); // nothing was ever verified against the catalogue
            AssertSameDesign(seed, result.Best); // the unverified seed, per OptimizationResult.Best's contract
        }

        [Fact]
        public void Optimize_WithShouldAbortTrippingAfterNEvaluations_BoundsEvaluationsUsedByN()
        {
            // Proves the abort predicate is consulted INSIDE the search loop, not only once at
            // entry: a catalogue whose blade stage alone offers 40 candidates, against an abort
            // that trips after only 5 real evaluations.
            var seed = Candidate(
                "great-axe",
                Piece("blade-0", BladeType, tier: 1),
                Piece("guard-a", GuardType, tier: 1),
                Piece("handle-a", HandleType, tier: 1),
                Piece("pommel-a", PommelType, tier: 1));

            var blades = Enumerable.Range(0, 40)
                .Select(i => Piece($"blade-{i}", BladeType, tier: 1 + i % 6))
                .ToList();
            var pieces = new List<DesignPiece>(blades)
            {
                Piece("guard-a", GuardType, tier: 1),
                Piece("handle-a", HandleType, tier: 1),
                Piece("pommel-a", PommelType, tier: 1),
            };
            var catalogue = new PieceCatalogue("great-axe", pieces, new[] { 80, 100, 120 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                var tierSum = candidate.Pieces.Sum(p => p.PieceTier);
                return new DesignEvaluation(Stats(20f + tierSum * 5f), difficulty: 10);
            }

            var evaluator = new FakeDesignEvaluator(Evaluate);
            var optimizer = new DesignOptimizer(evaluator);
            const int abortAfter = 5;
            var options = new OptimizerOptions(
                evaluationBudget: 5000, // far larger than abortAfter - the count budget must not be what stops this
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100,
                shouldAbort: () => evaluator.InvocationCount >= abortAfter);

            var result = optimizer.Optimize(seed, catalogue, options);

            Assert.NotNull(result);
            Assert.NotNull(result.Best);
            // The abort check runs strictly BEFORE the evaluator call (hard constraint 5 in the
            // spec), so no implementation of this contract can ever let one more real evaluation
            // through than the threshold - this is an exact bound, not "at most one" slack.
            Assert.Equal(abortAfter, result.EvaluationsUsed);
            Assert.True(result.EvaluationsUsed < 43,
                "A search running to completion over 40 blade candidates plus other slots would use far more " +
                "than this - the search must have stopped early on the abort signal, not merely converged.");
            Assert.True(result.BudgetExhausted, "A time-style abort must be reported the same way budget exhaustion is.");
        }

        [Fact]
        public void Optimize_WithNullShouldAbort_ReproducesTheSameResultAsHavingNoAbortHookAtAll() // AC8 guard for the new hook
        {
            var seed = Candidate(
                "one-handed-sword",
                Piece("blade-a", BladeType, tier: 1),
                Piece("guard-a", GuardType, tier: 1),
                Piece("handle-a", HandleType, tier: 1),
                Piece("pommel-a", PommelType, tier: 1));

            var catalogue = new PieceCatalogue(
                "one-handed-sword",
                new[]
                {
                    Piece("blade-a", BladeType, tier: 1),
                    Piece("blade-b", BladeType, tier: 3),
                    Piece("blade-c", BladeType, tier: 2),
                    Piece("guard-a", GuardType, tier: 1),
                    Piece("handle-a", HandleType, tier: 1),
                    Piece("pommel-a", PommelType, tier: 1),
                },
                new[] { 90, 100, 110 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                var blade = candidate.Pieces.First(p => p.PieceType == BladeType);
                var damage = 20f + blade.PieceTier * 7f + (blade.ScalePercentage - 100) * 0.3f;
                return new DesignEvaluation(Stats(damage), difficulty: 10);
            }

            var withoutTheHookAtAll = new OptimizerOptions(
                evaluationBudget: 100,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100);

            var withAnExplicitNullHook = new OptimizerOptions(
                evaluationBudget: 100,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100,
                shouldAbort: null);

            var firstEvaluator = new FakeDesignEvaluator(Evaluate);
            var firstResult = new DesignOptimizer(firstEvaluator).Optimize(seed, catalogue, withoutTheHookAtAll);

            var secondEvaluator = new FakeDesignEvaluator(Evaluate);
            var secondResult = new DesignOptimizer(secondEvaluator).Optimize(seed, catalogue, withAnExplicitNullHook);

            AssertSameDesign(firstResult.Best, secondResult.Best);
            Assert.Equal(firstResult.EvaluationsUsed, secondResult.EvaluationsUsed);
            Assert.Equal(firstResult.HasLegalResult, secondResult.HasLegalResult);
            Assert.Equal(firstResult.BudgetExhausted, secondResult.BudgetExhausted);
        }

        private static OptimizerOptions Options(int budget = 2000, int maxDifficulty = 100)
            => new OptimizerOptions(
                evaluationBudget: budget,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: maxDifficulty);

        /// <summary>Blade and handle only pay off together; the blade is searched first, so one pass misses the pair.</summary>
        private static FakeDesignEvaluator CoupledSlots()
            => new FakeDesignEvaluator(candidate =>
            {
                var blade = candidate.Pieces.First(p => p.PieceType == BladeType).PieceId;
                var handle = candidate.Pieces.First(p => p.PieceType == HandleType).PieceId;
                var damage = handle == "handle-2"
                    ? (blade == "blade-2" ? 90f : 40f)
                    : (blade == "blade-2" ? 20f : 30f);
                return new DesignEvaluation(Stats(damage), difficulty: 10);
            });

        [Fact]
        public void Optimize_RepeatsTheStagesUntilNothingChanges() // B3
        {
            var seed = Candidate("sword", Piece("blade-1", BladeType, 1), Piece("handle-1", HandleType, 1));
            var catalogue = new PieceCatalogue(
                "sword",
                new[]
                {
                    Piece("blade-1", BladeType, 1),
                    Piece("blade-2", BladeType, 1),
                    Piece("handle-1", HandleType, 1),
                    Piece("handle-2", HandleType, 1),
                },
                new[] { 100 });

            var result = new DesignOptimizer(CoupledSlots()).Optimize(seed, catalogue, Options());

            AssertSameDesign(Candidate("sword", Piece("blade-2", BladeType, 1), Piece("handle-2", HandleType, 1)), result.Best);
        }

        [Fact]
        public void Optimize_StopsAfterFourPasses_EvenWhileStillImproving() // B3
        {
            // A ladder of sizes that only allows one step per slot and pass: blade, then handle.
            var scales = Enumerable.Range(100, 12).ToArray();
            var evaluator = new FakeDesignEvaluator(candidate =>
            {
                var blade = candidate.Pieces.First(p => p.PieceType == BladeType).ScalePercentage - 100;
                var handle = candidate.Pieces.First(p => p.PieceType == HandleType).ScalePercentage - 100;
                var onLadder = blade == handle || blade == handle + 1;
                return new DesignEvaluation(Stats(onLadder ? 10f + blade + handle : 1f), difficulty: 10);
            });

            var seed = Candidate("sword", Piece("blade", BladeType, 1), Piece("handle", HandleType, 1));
            var catalogue = new PieceCatalogue("sword", new[] { Piece("blade", BladeType, 1), Piece("handle", HandleType, 1) }, scales);

            var result = new DesignOptimizer(evaluator).Optimize(seed, catalogue, Options());

            Assert.All(result.Best.Pieces, piece => Assert.Equal(104, piece.ScalePercentage));
            Assert.False(result.BudgetExhausted);
        }

        [Fact]
        public void Optimize_WithZeroEvaluationBudget_DoesNotThrowAndDoesNotClaimALegalSuggestion()
        {
            var seed = Candidate(
                "one-handed-sword",
                Piece("blade-basic", BladeType, tier: 1),
                Piece("guard-basic", GuardType, tier: 1),
                Piece("handle-basic", HandleType, tier: 1),
                Piece("pommel-basic", PommelType, tier: 1));

            var catalogue = new PieceCatalogue(
                "one-handed-sword",
                new[]
                {
                    Piece("blade-basic", BladeType, tier: 1),
                    Piece("guard-basic", GuardType, tier: 1),
                    Piece("handle-basic", HandleType, tier: 1),
                    Piece("pommel-basic", PommelType, tier: 1),
                },
                new[] { 100 });

            DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                return new DesignEvaluation(Stats(50f), difficulty: 10);
            }

            var evaluator = new FakeDesignEvaluator(Evaluate);
            var optimizer = new DesignOptimizer(evaluator);
            var options = new OptimizerOptions(
                evaluationBudget: 0,
                context: MountedContext.OnFoot,
                weights: ScoreWeights.ForContext(MountedContext.OnFoot),
                reference: ScoreReference.Typical,
                maxDifficulty: 100);

            var result = optimizer.Optimize(seed, catalogue, options);

            Assert.NotNull(result);
            Assert.NotNull(result.Best); // never null, never throws (hard rule) ...
            Assert.False(result.HasLegalResult); // ... but a budget of 0 verified nothing (FINDING 1 / AC7 edge).
            Assert.Equal(0, result.EvaluationsUsed);
        }
    }
}
