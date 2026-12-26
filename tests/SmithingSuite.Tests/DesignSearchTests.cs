using System;
using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// The advisor's time-sliced search (<see cref="DesignSearch"/>) against a fake evaluator: what it offers
    /// (unlocked parts, smithing skill), in which order it looks, how it can be interrupted and how it fails.
    /// </summary>
    public class DesignSearchTests
    {
        private const int Blade = 0;
        private const int Guard = 1;
        private const int Handle = 2;
        private const int Pommel = 3;

        private sealed class Fake : IDesignEvaluator
        {
            private readonly Func<DesignCandidate, DesignEvaluation> _evaluate;

            public Fake(Func<DesignCandidate, DesignEvaluation> evaluate)
            {
                _evaluate = evaluate;
            }

            public List<DesignCandidate> Evaluated { get; } = new List<DesignCandidate>();

            public DesignEvaluation Evaluate(DesignCandidate candidate)
            {
                Evaluated.Add(candidate);
                return _evaluate(candidate);
            }

            public int Difficulty(DesignCandidate candidate) => _evaluate(candidate).Difficulty;
        }

        private static DesignPiece Piece(string id, int type, int tier = 1, int scale = 100)
            => new DesignPiece(id, type, tier, scale);

        private static DesignCandidate Design(params DesignPiece[] pieces) => new DesignCandidate("sword", pieces);

        private static PieceCatalogue Catalogue(int[] scales, params DesignPiece[] pieces)
            => new PieceCatalogue("sword", pieces, scales);

        private static readonly int[] OneScale = { 100 };

        // n pieces per slot, tiers 1..5 cycling: "b0", "b1", ... / "h0", "h1", ...
        private static PieceCatalogue Grid(int blades, int handles, int[] scales = null)
            => Catalogue(scales ?? OneScale,
                Enumerable.Range(0, blades).Select(i => Piece("b" + i, Blade, 1 + i % 5))
                    .Concat(Enumerable.Range(0, handles).Select(i => Piece("h" + i, Handle, 1 + i % 5)))
                    .ToArray());

        private static WeaponStats Stats(float damage)
            => new WeaponStats(100f, damage, DamageKind.Cut, 100f, damage, DamageKind.Cut, 80f, 90f, 1.2f, 3, 300);

        private static DesignEvaluation Value(float damage, int difficulty = 10, float shortfall = 0f)
            => new DesignEvaluation(Stats(damage), difficulty, shortfall);

        private static string Id(DesignCandidate c, int type) => c.Pieces.Single(p => p.PieceType == type).PieceId;

        private static int Number(DesignCandidate c, int type) => int.Parse(Id(c, type).Substring(1));

        private static SearchOptions Options(int skill = 300, SearchLimits limits = null)
            => new SearchOptions(MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical, skill, limits);

        private static DesignSearch Run(Fake fake, DesignCandidate seed, PieceCatalogue catalogue, int skill = 300, SearchLimits limits = null)
        {
            var search = new DesignSearch(fake, seed, catalogue, Options(skill, limits));
            search.Run();
            return search;
        }

        private static SearchLimits BeamOnly(int width = 4) => new SearchLimits(exhaustiveLimit: 0, beamWidth: width, sizeTop: width);

        private static string Describe(DesignCandidate c)
            => string.Join("+", c.Pieces.OrderBy(p => p.PieceType).Select(p => p.PieceId + "@" + p.ScalePercentage));

        [Fact]
        public void SuggestsTheClearlyStrongerBlade()
        {
            var fake = new Fake(c => Value(Id(c, Blade) == "strong" ? 60f : 20f));
            var search = Run(fake, Design(Piece("weak", Blade)), Catalogue(OneScale, Piece("weak", Blade), Piece("strong", Blade, 2)));

            Assert.True(search.IsFinished);
            Assert.True(search.Result.HasLegalResult);
            Assert.Equal("strong", Id(search.Result.Best, Blade));
        }

        [Fact]
        public void TheFirstDesignLookedAtUsesTheHighestUnlockedTiers_NotTheCurrentOne()
        {
            var fake = new Fake(c => Value(30f));
            var catalogue = Catalogue(OneScale,
                Piece("b-low", Blade, 1), Piece("b-top", Blade, 5), Piece("b-mid", Blade, 3),
                Piece("h-low", Handle, 2), Piece("h-top", Handle, 4));

            foreach (SearchLimits limits in new[] { new SearchLimits(), BeamOnly() })
            {
                fake.Evaluated.Clear();
                Run(fake, Design(Piece("b-low", Blade, 1), Piece("h-low", Handle, 2)), catalogue, limits: limits);

                Assert.Equal("b-top@100+h-top@100", Describe(fake.Evaluated[0]));
            }
        }

        [Fact]
        public void TheFirstDesignLookedAtIsTheHighestTierTheSkillAllows()
        {
            var fake = new Fake(c => Value(30f, c.Pieces.Sum(p => p.PieceTier) * 10));
            var catalogue = Catalogue(OneScale,
                Piece("b1", Blade, 1), Piece("b3", Blade, 3), Piece("b5", Blade, 5),
                Piece("h1", Handle, 1), Piece("h5", Handle, 5));

            Run(fake, Design(Piece("b1", Blade, 1), Piece("h1", Handle, 1)), catalogue, skill: 80);

            Assert.Equal(80, fake.Evaluated[0].Pieces.Sum(p => p.PieceTier) * 10);
        }

        [Fact]
        public void LowerTiersAreStillChecked_AndAWeakTierCanWin()
        {
            var fake = new Fake(c => Value(Id(c, Blade) == "b0" ? 90f : 30f));
            var search = Run(fake, Design(Piece("b4", Blade, 5), Piece("h0", Handle)), Grid(5, 3));

            Assert.Equal("b0", Id(search.Result.Best, Blade));
            Assert.Equal(SearchMethod.Exhaustive, search.Method);
            Assert.Equal(15, fake.Evaluated.Select(Describe).Distinct().Count());
            Assert.Equal(15, fake.Evaluated.Count);
        }

        [Fact]
        public void ReportsTheNumberOfCombinations()
        {
            var search = new DesignSearch(new Fake(c => Value(30f)), Design(Piece("b0", Blade), Piece("h0", Handle)),
                Grid(7, 3, new[] { 90, 100, 110 }), Options());

            Assert.Equal(21, search.PieceCombinations);
            Assert.Equal(189, search.Combinations);
        }

        [Fact]
        public void FindsPiecesThatAreOnlyGoodTogether()
        {
            // Every single change from the top-tier start looks worse; only the pair is strong.
            var fake = new Fake(c =>
            {
                bool blade = Id(c, Blade) == "b10";
                bool handle = Id(c, Handle) == "h15";
                if (blade && handle)
                {
                    return Value(90f);
                }

                return Value(blade || handle ? 10f : 30f + Number(c, Blade) % 5 * 0.1f);
            });

            foreach (SearchLimits limits in new[] { new SearchLimits(), BeamOnly() })
            {
                var search = Run(fake, Design(Piece("b0", Blade), Piece("h0", Handle)), Grid(20, 20), limits: limits);

                Assert.Equal("b10@100+h15@100", Describe(search.Result.Best));
            }
        }

        [Fact]
        public void TriesEverySizeTogetherForTheBestPieces()
        {
            // Both sizes must change at once; either alone is worse.
            var fake = new Fake(c =>
            {
                int changed = c.Pieces.Count(p => p.ScalePercentage == 110);
                return Value(changed == 2 ? 90f : changed == 1 ? 10f : 30f);
            });

            foreach (SearchLimits limits in new[] { new SearchLimits(exhaustiveLimit: 4), BeamOnly(2) })
            {
                var search = Run(fake, Design(Piece("b0", Blade), Piece("h0", Handle)), Grid(2, 2, AdvisorSearchPolicy.ScaleSteps), limits: limits);

                Assert.All(search.Result.Best.Pieces, p => Assert.Equal(110, p.ScalePercentage));
                Assert.All(fake.Evaluated, d => Assert.All(d.Pieces, p => Assert.InRange(p.ScalePercentage, 90, 110)));
            }
        }

        [Fact]
        public void ASmallCatalogueIsSearchedExhaustivelyIncludingSizes()
        {
            var fake = new Fake(c => Value(30f));
            var search = Run(fake, Design(Piece("b0", Blade), Piece("h0", Handle)), Grid(3, 2, new[] { 90, 100, 110 }));

            Assert.Equal(SearchMethod.Exhaustive, search.Method);
            Assert.Equal(54, fake.Evaluated.Select(Describe).Distinct().Count());
        }

        [Fact]
        public void NamesTheSearchMethod()
        {
            Fake fake = new Fake(c => Value(30f));
            var seed = Design(Piece("b0", Blade), Piece("h0", Handle));

            Assert.Equal(SearchMethod.ExhaustivePieces,
                Run(fake, seed, Grid(3, 2, new[] { 90, 100, 110 }), limits: new SearchLimits(exhaustiveLimit: 6)).Method);
            Assert.Equal(SearchMethod.Beam, Run(fake, seed, Grid(3, 2), limits: BeamOnly()).Method);
        }

        [Fact]
        public void NeverLooksAtAPieceThatIsNotUnlocked()
        {
            // The current design carries a locked blade that would win.
            var fake = new Fake(c => Value(Id(c, Blade) == "locked" ? 90f : 30f));
            var search = Run(fake, Design(Piece("locked", Blade, 5), Piece("h0", Handle)), Grid(3, 2));

            Assert.DoesNotContain(fake.Evaluated, d => Id(d, Blade) == "locked");
            Assert.NotEqual("locked", Id(search.Result.Best, Blade));
        }

        [Fact]
        public void TheCurrentDesignIsNeverBeatenByAWorseOne()
        {
            // A slider value no size step has: only the current design itself can reach it.
            var fake = new Fake(c => Value(c.Pieces.Any(p => p.ScalePercentage == 93) ? 90f : 30f));
            var seed = Design(Piece("b0", Blade, 1, 93), Piece("h0", Handle));

            var search = Run(fake, seed, Grid(30, 30, AdvisorSearchPolicy.ScaleSteps), limits: BeamOnly(2));

            Assert.Equal("b0@93+h0@100", Describe(search.Result.Best));
        }

        // With the on-foot weights and the typical reference one point of attack speed is 0.37 score points.
        private static DesignEvaluation Priced(float speed, int value, int difficulty = 10)
            => new DesignEvaluation(new WeaponStats(speed, 50f, DamageKind.Cut, speed, 50f, DamageKind.Cut, 80f, 90f, 1.2f, 3, value),
                difficulty);

        // b0 scores best; b1 is 0.37 behind it, b2 0.74 (but only 0.37 behind b1); b3 is above the skill of 300.
        // b0@93 can only be reached as the design on screen.
        private static Fake Market() => new Fake(c =>
        {
            if (c.Pieces.Any(p => p.ScalePercentage == 93))
            {
                return Priced(99.2f, 600);
            }

            switch (Id(c, Blade))
            {
                case "b0": return Priced(100f, 10);
                case "b1": return Priced(99f, 500);
                case "b2": return Priced(98f, 9000);
                default: return Priced(100f, 99999, difficulty: 400);
            }
        });

        private static PieceCatalogue MarketPieces() => Catalogue(OneScale,
            Piece("b0", Blade, 1), Piece("b1", Blade, 2), Piece("b2", Blade, 3), Piece("b3", Blade, 4), Piece("h0", Handle));

        private static DesignCandidate Bladed(string blade, int scale = 100) => Design(Piece(blade, Blade, 1, scale), Piece("h0", Handle));

        private static CachedDesign Cached(OptimizationResult found)
            => new CachedDesign(found.Best, found.HasLegalResult, found.BestDifficulty, found.ExceededDifficultyCap,
                found.Score.CombatTotal, found.EvaluationsUsed, found.TopScore);

        [Theory]
        [InlineData("b0")]
        [InlineData("b1")]
        [InlineData("b2")]
        public void AmongDesignsWithinHalfAPointOfTheBest_TheMostValuableIsOffered(string onScreen)
        {
            var search = Run(Market(), Bladed(onScreen), MarketPieces());

            Assert.Equal("b1@100+h0@100", Describe(search.Result.Best));
        }

        [Fact]
        public void AFartherDesignIsNotOfferedForItsValue_EvenWhenItIsSeenLast()
        {
            var fake = new Fake(c => Id(c, Blade) == "b0" ? Priced(100f, 10) : Priced(98f, 9000));

            var search = Run(fake, Bladed("b0"), Grid(2, 1));

            Assert.Equal("b0@100+h0@100", Describe(search.Result.Best));
        }

        // Skill 100 or 50; b0 (difficulty 90) is within 100, b1 (200) scores better.
        [Theory]
        [InlineData(false, false, 100, 200, false)] // switch off: the best design, whatever the smith's skill
        [InlineData(true, false, 100, 90, false)] // "craftable only": nothing harder than the skill
        [InlineData(true, false, 50, 90, true)] // nothing within the skill: the result says so
        [InlineData(false, true, 100, 90, false)] // an order: designs within the skill come first
        [InlineData(false, true, 50, 90, true)] // an order, none within it: the least difficult one
        public void TheSkillLimitAppliesWithTheSwitchOrAnOrder(bool onlyCraftable, bool forOrder, int skill, int difficulty, bool exceeded)
        {
            var fake = new Fake(c => Id(c, Blade) == "b0" ? Value(10f, 90) : Value(20f, 200));

            var found = Run(fake, Design(Piece("b0", Blade), Piece("h0", Handle)), Grid(2, 1),
                AdvisorSearchPolicy.MaxDifficulty(onlyCraftable, forOrder, skill)).Result;

            Assert.Equal(difficulty, found.BestDifficulty);
            Assert.Equal(exceeded, found.ExceededDifficultyCap);
        }

        // The value rule never buys value with difficulty the smith does not have (limit 300 here).
        [Theory]
        [InlineData(290, 301, "b0@100+h0@100", 290)] // one within the skill: the dearer one above it stays out
        [InlineData(310, 320, "b2@100+h0@100", 310)] // none within it: only designs at the lowest difficulty count
        public void TheValueRuleNeverPicksAHarderDesignAboveTheSkill(int lowest, int harder, string expected, int difficulty)
        {
            var fake = new Fake(c =>
            {
                switch (Id(c, Blade))
                {
                    case "b0": return Priced(100f, 10, lowest);
                    case "b1": return Priced(99f, 9000, harder);
                    default: return Priced(99f, 500, lowest > 300 ? lowest : harder);
                }
            });
            // b1 is looked at first: only then is it rated at all, later the search skips it as too hard.
            var pieces = Catalogue(OneScale, Piece("b1", Blade), Piece("b0", Blade), Piece("b2", Blade), Piece("h0", Handle));

            // The dear, harder design is on screen.
            OptimizationResult found = Run(fake, Bladed("b1"), pieces).Result;
            OptimizationResult reused = DesignSearch.Reuse(Cached(found), fake, Bladed("b1"), pieces, Options());

            Assert.Equal(expected, Describe(found.Best));
            Assert.Equal(difficulty, found.BestDifficulty);
            Assert.Equal(expected, Describe(reused.Best));
        }

        // The cache has to answer as a fresh search would.
        [Theory]
        [InlineData("b0", 100, "b1@100+h0@100")]
        [InlineData("b2", 100, "b1@100+h0@100")]
        [InlineData("b0", 93, "b0@93+h0@100")]
        public void ACachedResultWeighsTheDesignOnScreenLikeASearch(string blade, int scale, string expected)
        {
            var found = Run(Market(), Bladed("b0"), MarketPieces()).Result;

            OptimizationResult reused = DesignSearch.Reuse(Cached(found), Market(), Bladed(blade, scale), MarketPieces(), Options());

            Assert.Equal(expected, Describe(reused.Best));
        }

        [Fact]
        public void ADesignNoBetterThanTheCurrentOneDoesNotReplaceIt()
        {
            var seed = Design(Piece("b0", Blade, 1), Piece("h0", Handle));

            var search = Run(new Fake(c => Value(30f)), seed, Grid(5, 3));

            Assert.Equal(Describe(seed), Describe(search.Result.Best));
        }

        [Fact]
        public void StaysWithinTheSkill_AndDoesNotEvaluateWhatIsAboveIt()
        {
            var fake = new Fake(c => Value(c.Pieces.Sum(p => p.PieceTier) * 10f, c.Pieces.Sum(p => p.PieceTier) * 10));

            var search = Run(fake, Design(Piece("b0", Blade, 1), Piece("h0", Handle, 1)), Grid(5, 5), skill: 50);

            Assert.Equal(50, search.Result.BestDifficulty);
            Assert.False(search.Result.ExceededDifficultyCap);
            Assert.DoesNotContain(fake.Evaluated, d => d.Pieces.Sum(p => p.PieceTier) > 5);
        }

        [Fact]
        public void WithNothingWithinTheSkill_OffersTheBestAtTheLowestDifficulty()
        {
            var fake = new Fake(c => Value(Id(c, Blade) == "b0" ? 40f : 80f, Id(c, Blade) == "b2" ? 200 : 100));

            var search = Run(fake, Design(Piece("b2", Blade), Piece("h0", Handle)), Grid(3, 2), skill: 10);

            Assert.True(search.Result.HasLegalResult);
            Assert.True(search.Result.ExceededDifficultyCap);
            Assert.Equal(100, search.Result.BestDifficulty);
            Assert.Equal("b1", Id(search.Result.Best, Blade));
        }

        [Fact]
        public void WhenNothingCanBeBuilt_OffersNothingWithoutCallingItAFailure()
        {
            var fake = new Fake(c => Value(0f, int.MaxValue));

            var search = Run(fake, Design(Piece("b0", Blade), Piece("h0", Handle)), Grid(3, 2));

            Assert.False(search.Result.HasLegalResult);
            Assert.False(search.Failed);
        }

        [Fact]
        public void ASlotWithoutUnlockedPieces_OffersNothingAndDoesNotBlameTheSkill()
        {
            var fake = new Fake(c => Value(30f));

            var search = Run(fake, Design(Piece("b0", Blade), Piece("guard-x", Guard)), Grid(3, 0), skill: 40);

            Assert.True(search.IsFinished);
            Assert.False(search.Failed);
            Assert.False(search.Result.HasLegalResult);
            Assert.False(search.Result.ExceededDifficultyCap);
        }

        [Fact]
        public void KeepsTheTemplateAndNeverOffersAPieceWithUnmetOrderWhenOneFillsIt()
        {
            var fake = new Fake(c => Value(30f, 10, Id(c, Blade) == "b2" ? 0f : 1f));

            var search = Run(fake, Design(Piece("b0", Blade), Piece("h0", Handle)), Grid(30, 3), limits: BeamOnly());

            Assert.Equal("sword", search.Result.Best.TemplateId);
            Assert.Equal("b2", Id(search.Result.Best, Blade));
        }

        [Fact]
        public void IsDeterministic()
        {
            Func<DesignCandidate, DesignEvaluation> evaluate =
                c => Value(30f + (Number(c, Blade) * 7 + Number(c, Handle) * 13) % 17);
            var seed = Design(Piece("b0", Blade), Piece("h0", Handle));
            var first = new Fake(evaluate);
            var second = new Fake(evaluate);

            var a = Run(first, seed, Grid(12, 12), limits: BeamOnly());
            var b = Run(second, seed, Grid(12, 12), limits: BeamOnly());

            Assert.Equal(Describe(a.Result.Best), Describe(b.Result.Best));
            Assert.Equal(first.Evaluated.Select(Describe), second.Evaluated.Select(Describe));
        }

        [Fact]
        public void ASliceWithoutTimeLooksAtExactlyOneCandidate()
        {
            var fake = new Fake(c => Value(30f));
            var search = new DesignSearch(fake, Design(Piece("b0", Blade), Piece("h0", Handle)), Grid(5, 5), Options());

            search.Advance(() => false);
            search.Advance(() => false);

            Assert.False(search.IsFinished);
            Assert.InRange(fake.Evaluated.Count, 0, 2);
        }

        [Fact]
        public void SlicingDoesNotChangeTheSearch_AndProgressOnlyGrows()
        {
            Func<DesignCandidate, DesignEvaluation> evaluate = c => Value(30f + Number(c, Blade) % 7);
            var seed = Design(Piece("b0", Blade), Piece("h0", Handle));
            var whole = new Fake(evaluate);
            var sliced = new Fake(evaluate);
            var expected = Run(whole, seed, Grid(20, 10, AdvisorSearchPolicy.ScaleSteps), limits: BeamOnly());
            var search = new DesignSearch(sliced, seed, Grid(20, 10, AdvisorSearchPolicy.ScaleSteps), Options(limits: BeamOnly()));

            float last = 0f;
            int slices = 0;
            while (!search.IsFinished && slices < 100000)
            {
                int left = 7;
                search.Advance(() => --left > 0);
                Assert.InRange(search.Progress, last, 1f);
                last = search.Progress;
                slices++;
            }

            Assert.True(slices > 10);
            Assert.Equal(1f, search.Progress);
            Assert.Equal(Describe(expected.Result.Best), Describe(search.Result.Best));
            Assert.Equal(whole.Evaluated.Select(Describe), sliced.Evaluated.Select(Describe));
        }

        [Fact]
        public void TheBestSoFarIsVisibleWhileTheSearchRuns()
        {
            var fake = new Fake(c => Value(30f));
            var search = new DesignSearch(fake, Design(Piece("b0", Blade), Piece("h0", Handle)), Grid(5, 5), Options());

            for (int i = 0; i < 1000 && fake.Evaluated.Count == 0; i++)
            {
                search.Advance(() => false);
            }

            Assert.False(search.IsFinished);
            Assert.True(search.Result.HasLegalResult);
            Assert.True(search.Result.Score.CombatTotal > 0f);
        }

        [Fact]
        public void WhenEveryEvaluationThrows_TheSearchFailsAndStopsEarly()
        {
            var fake = new Fake(c => throw new InvalidOperationException("engine"));

            var search = Run(fake, Design(Piece("b0", Blade), Piece("h0", Handle)), Grid(100, 100));

            Assert.True(search.IsFinished);
            Assert.True(search.Failed);
            Assert.False(search.Result.HasLegalResult);
            Assert.InRange(fake.Evaluated.Count, 1, 200);
        }

        [Fact]
        public void SomeThrowingDesignsDoNotFailTheSearch()
        {
            var fake = new Fake(c => Id(c, Blade) == "b4" ? throw new InvalidOperationException("engine") : Value(30f));

            var search = Run(fake, Design(Piece("b0", Blade), Piece("h0", Handle)), Grid(5, 3));

            Assert.False(search.Failed);
            Assert.True(search.Result.HasLegalResult);
        }

        [Fact]
        public void AResultFromTheCacheIsReused_OnlyWhileItStillRatesTheSame()
        {
            var seed = Design(Piece("b0", Blade), Piece("h0", Handle));
            var options = Options();
            var fake = new Fake(c => Value(Id(c, Blade) == "b2" ? 60f : 30f));
            var found = Run(fake, seed, Grid(3, 2)).Result;
            var cached = new CachedDesign(found.Best, found.HasLegalResult, found.BestDifficulty, found.ExceededDifficultyCap,
                found.Score.CombatTotal, found.EvaluationsUsed, found.TopScore);
            fake.Evaluated.Clear();

            OptimizationResult reused = DesignSearch.Reuse(cached, fake, seed, Grid(3, 2), options);

            Assert.Equal(Describe(found.Best), Describe(reused.Best));
            Assert.Equal(2, fake.Evaluated.Count);
            Assert.Null(DesignSearch.Reuse(cached, new Fake(c => Value(45f)), seed, Grid(3, 2), options));
        }

        // "Nothing" from a search that did not try everything says nothing about a design built by hand since.
        [Fact]
        public void ACachedNothingIsSearchedAgain_WhenTheDesignOnScreenWorks()
        {
            var seed = Design(Piece("b0", Blade), Piece("h0", Handle));
            var nothing = new CachedDesign(seed, false, 0, false, 0f, 99, 0f);

            Assert.Null(DesignSearch.Reuse(nothing, new Fake(c => Value(30f)), seed, Grid(3, 2), Options()));
        }

        [Fact]
        public void ACachedNothingStands_WhileTheDesignOnScreenDoesNotWorkEither()
        {
            var seed = Design(Piece("b0", Blade), Piece("h0", Handle));
            var nothing = new CachedDesign(seed, false, 0, false, 0f, 99, 0f);
            var fake = new Fake(c => Value(30f, shortfall: 5f));

            OptimizationResult reused = DesignSearch.Reuse(nothing, fake, seed, Grid(3, 2), Options());

            Assert.False(reused.HasLegalResult);
            Assert.Single(fake.Evaluated);
        }

        [Fact]
        public void ACachedNothingIsSearchedAgain_WhenTheDesignOnScreenCannotBeRated()
        {
            var seed = Design(Piece("b0", Blade), Piece("h0", Handle));
            var nothing = new CachedDesign(seed, false, 0, false, 0f, 99, 0f);
            var fake = new Fake(c => Value(30f));
            var broken = new Fake(c => throw new InvalidOperationException("engine"));

            Assert.Null(DesignSearch.Reuse(nothing, broken, seed, Grid(3, 2), Options()));
        }

        [Fact]
        public void ACachedResultNeverDisplacesABetterCurrentDesign()
        {
            var options = Options();
            var fake = new Fake(c => Value(c.Pieces.Any(p => p.ScalePercentage == 93) ? 90f : 30f));
            var best = Design(Piece("b1", Blade), Piece("h0", Handle));
            float score = Run(new Fake(c => Value(30f)), best, Grid(2, 1)).Result.Score.CombatTotal;
            var cached = new CachedDesign(best, true, 10, false, score, 2, score);
            var seed = Design(Piece("b0", Blade, 1, 93), Piece("h0", Handle));

            Assert.Equal(Describe(seed), Describe(DesignSearch.Reuse(cached, fake, seed, Grid(2, 1), options).Best));
        }
    }
}
