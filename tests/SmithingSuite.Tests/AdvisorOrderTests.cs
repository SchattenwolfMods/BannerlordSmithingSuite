using System.Linq;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>B2: in order mode only designs that pass the order's checks count.</summary>
    public class AdvisorOrderTests
    {
        private const int Blade = 0;
        private const int Handle = 2;

        [Fact]
        public void Shortfall_IsZeroOnlyWhenSumAndBothDamageChecksPass()
        {
            Assert.Equal(0f, OrderRule.Shortfall(100f, 100f, true, true));
            Assert.Equal(0f, OrderRule.Shortfall(101f, 100f, true, true));
            Assert.True(OrderRule.Shortfall(99.5f, 100f, true, true) > 0f);
            Assert.True(OrderRule.Shortfall(200f, 100f, false, true) > 0f);
            Assert.True(OrderRule.Shortfall(200f, 100f, true, false) > 0f);
        }

        [Fact]
        public void Shortfall_AWrongDamageTypeIsFurtherOffThanAnyStatGap()
        {
            Assert.True(OrderRule.Shortfall(500f, 100f, false, true) > OrderRule.Shortfall(0f, 1000f, true, true));
            Assert.True(OrderRule.Shortfall(500f, 100f, false, false) > OrderRule.Shortfall(500f, 100f, false, true));
        }

        [Fact]
        public void Optimize_OnlyReturnsADesignThatPassesTheOrder()
        {
            // blade-strong scores best but fails the order.
            var result = Run(Seed("blade-a", "handle-a"), candidate => Evaluate(
                Damage(candidate, "blade-strong", 500f, "blade-b", 60f, 40f),
                shortfall: Has(candidate, "blade-strong") || Has(candidate, "blade-a") ? 5f : 0f));

            Assert.True(result.HasLegalResult);
            Assert.True(Has(result.Best, "blade-b"));
        }

        [Fact]
        public void Optimize_RanksPassingDesignsByCombatScore()
        {
            var result = Run(Seed("blade-b", "handle-a"), candidate => Evaluate(
                Damage(candidate, "blade-strong", 90f, "blade-b", 60f, 40f), shortfall: 0f));

            Assert.True(Has(result.Best, "blade-strong"));
        }

        [Fact]
        public void Optimize_StepsTowardsTheOrderWhenOneSwapIsNotEnough()
        {
            // Passing needs blade-b AND handle-b; each swap alone only narrows the gap.
            var result = Run(Seed("blade-a", "handle-a"), candidate => Evaluate(
                Has(candidate, "blade-b") ? 30f : 50f,
                shortfall: (Has(candidate, "blade-b") ? 0f : 1f) + (Has(candidate, "handle-b") ? 0f : 1f)));

            Assert.True(result.HasLegalResult);
            Assert.True(Has(result.Best, "blade-b"));
            Assert.True(Has(result.Best, "handle-b"));
        }

        [Fact]
        public void Optimize_WhenNothingPasses_OffersNothingEvenAboveTheSkillCap()
        {
            var result = Run(Seed("blade-a", "handle-a"),
                candidate => new DesignEvaluation(Stats(50f), difficulty: 500, orderShortfall: 3f));

            Assert.False(result.HasLegalResult);
        }

        [Fact]
        public void Optimize_AnUnbuildableDesignNeverOutranksAFailingOne()
        {
            var result = Run(Seed("blade-a", "handle-a"), candidate =>
            {
                if (Has(candidate, "blade-strong"))
                {
                    return new DesignEvaluation(Stats(0f), int.MaxValue);
                }

                return Evaluate(50f, shortfall: (Has(candidate, "blade-b") ? 0f : 1f) + (Has(candidate, "handle-b") ? 0f : 1f));
            });

            Assert.True(result.HasLegalResult);
            Assert.True(Has(result.Best, "handle-b"));
        }

        [Fact]
        public void Decide_InOrderModeSetsOnlyADesignThatFillsTheOrder()
        {
            var seed = Seed("blade-a", "handle-a");
            var none = Run(seed, candidate => Evaluate(50f, shortfall: 1f));
            var met = Run(seed, candidate => Evaluate(50f, shortfall: Has(candidate, "blade-b") ? 0f : 1f));

            Assert.Equal(SuggestOutcome.NoOrderMatch, AdvisorPresentation.Decide(none, seed, 100, forOrder: true).Outcome);
            Assert.Contains(AdvisorPresentation.Decide(met, seed, 100, forOrder: true).Operations, o => o.PieceId == "blade-b");
        }

        [Fact]
        public void Fingerprint_DiffersByOrder()
        {
            Assert.NotEqual(Fingerprint("lord/a"), Fingerprint("lord/b"));
            Assert.NotEqual(Fingerprint("lord/a"), Fingerprint(null));
        }

        private static DesignFingerprint Fingerprint(string orderKey)
            => new DesignFingerprint("sword", 100, new SlotPiece("blade-a", 1, 100), default(SlotPiece),
                new SlotPiece("handle-a", 1, 100), default(SlotPiece), "OneHandedSword", orderKey);

        private static DesignCandidate Seed(string blade, string handle) => new DesignCandidate("sword", new[]
        {
            new DesignPiece(blade, Blade, 1, 100),
            new DesignPiece(handle, Handle, 1, 100),
        });

        private static OptimizationResult Run(DesignCandidate seed, System.Func<DesignCandidate, DesignEvaluation> evaluate)
        {
            var catalogue = new PieceCatalogue("sword", new[]
            {
                new DesignPiece("blade-a", Blade, 1, 100),
                new DesignPiece("blade-b", Blade, 1, 100),
                new DesignPiece("blade-strong", Blade, 1, 100),
                new DesignPiece("handle-a", Handle, 1, 100),
                new DesignPiece("handle-b", Handle, 1, 100),
            }, new[] { 100 });
            var options = new SearchOptions(MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical, 100);

            var search = new DesignSearch(new FakeDesignEvaluator(evaluate), seed, catalogue, options);
            search.Run();
            return search.Result;
        }

        private sealed class FakeDesignEvaluator : IDesignEvaluator
        {
            private readonly System.Func<DesignCandidate, DesignEvaluation> _evaluate;

            public FakeDesignEvaluator(System.Func<DesignCandidate, DesignEvaluation> evaluate) => _evaluate = evaluate;

            public int Difficulty(DesignCandidate candidate) => _evaluate(candidate).Difficulty;

            public DesignEvaluation Evaluate(DesignCandidate candidate) => _evaluate(candidate);
        }

        private static bool Has(DesignCandidate candidate, string pieceId) => candidate.Pieces.Any(p => p.PieceId == pieceId);

        private static float Damage(DesignCandidate candidate, string first, float firstDamage, string second, float secondDamage,
            float otherwise)
            => Has(candidate, first) ? firstDamage : Has(candidate, second) ? secondDamage : otherwise;

        private static DesignEvaluation Evaluate(float damage, float shortfall)
            => new DesignEvaluation(Stats(damage), difficulty: 10, orderShortfall: shortfall);

        private static WeaponStats Stats(float damage)
            => new WeaponStats(90f, damage, DamageKind.Cut, 90f, 0f, DamageKind.Cut, 90f, 90f, 1f, 1, 100);
    }
}
