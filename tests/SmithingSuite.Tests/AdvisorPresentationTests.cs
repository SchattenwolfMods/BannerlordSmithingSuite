using System.Linq;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Tests for <see cref="AdvisorPresentation"/>: what a click on Suggest Best does with a finished search, and
    /// what the tooltip says about the design on screen. Asserts on keys and numbers, so no wording change can
    /// make a leaked illegal design pass as refused.
    /// </summary>
    public class AdvisorPresentationTests
    {
        private const int BladeType = 0;
        private const int GuardType = 1;
        private const int HandleType = 2;
        private const int PommelType = 3;

        private static readonly DesignCandidate Current = Design(P("blade-basic", BladeType));

        private static DesignPiece P(string id, int type, int scale = 100) => new DesignPiece(id, type, 1, scale);

        private static DesignCandidate Design(params DesignPiece[] pieces) => new DesignCandidate("one-handed-sword", pieces);

        private static WeaponScore Score()
        {
            var stats = new WeaponStats(100, 90, DamageKind.Cut, 80, 20, DamageKind.Pierce, 95, 85, 2, 3, 1200);
            return WeaponScorer.Score(stats, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot));
        }

        private static OptimizationResult Result(DesignCandidate best, bool legal = true, bool scored = true, bool stoppedEarly = false, int difficulty = 10)
        {
            return new OptimizationResult(best, legal, scored ? Score() : null, 5, stoppedEarly, difficulty);
        }

        [Theory]
        [InlineData(false, true)] // the unverified seed the optimizer returns when nothing legal was found (FINDING 1)
        [InlineData(true, false)] // legal but never scored
        public void An_unverified_design_is_never_set(bool legal, bool scored)
        {
            OptimizationResult result = Result(Design(P("blade-other", BladeType)), legal, scored);

            SuggestDecision free = AdvisorPresentation.Decide(result, Current, 100, forOrder: false);
            SuggestDecision order = AdvisorPresentation.Decide(result, Current, 100, forOrder: true);

            Assert.Equal(SuggestOutcome.NothingBuildable, free.Outcome);
            Assert.Equal(SuggestOutcome.NoOrderMatch, order.Outcome);
            Assert.Empty(free.Operations);
            Assert.Empty(order.Operations);
        }

        [Fact]
        public void A_missing_result_is_a_refusal()
        {
            Assert.Equal(SuggestOutcome.NothingBuildable, AdvisorPresentation.Decide(null, Current, 100, forOrder: false).Outcome);
        }

        [Fact]
        public void A_better_design_is_set_slot_by_slot()
        {
            DesignCandidate best = Design(P("pommel", PommelType, 90), P("blade", BladeType, 110), P("handle", HandleType, 105), P("guard", GuardType));

            SuggestDecision decision = AdvisorPresentation.Decide(Result(best), Current, 100, forOrder: false);

            Assert.Equal(SuggestOutcome.Found, decision.Outcome);
            Assert.Equal(new[] { "blade", "guard", "handle", "pommel" }, decision.Operations.Select(o => o.PieceId));
            Assert.Equal(new[] { 110, 100, 105, 90 }, decision.Operations.Select(o => o.ScalePercentage));
        }

        [Fact]
        public void Finding_the_design_on_screen_means_nothing_better()
        {
            SuggestDecision decision = AdvisorPresentation.Decide(Result(Current), Current, 100, forOrder: false);

            Assert.Equal(SuggestOutcome.NothingBetter, decision.Outcome);
            Assert.Empty(decision.Operations);
            Assert.True(decision.IsFinal);
        }

        [Fact]
        public void A_design_that_cannot_be_expressed_as_steps_carries_none()
        {
            SuggestDecision decision = AdvisorPresentation.Decide(Result(Design(P("a", BladeType), P("b", BladeType))), Current, 100, forOrder: false);

            Assert.Equal(SuggestOutcome.Found, decision.Outcome);
            Assert.Empty(decision.Operations);
        }

        [Theory]
        [InlineData(50, 45, true)]
        [InlineData(45, 45, false)]
        [InlineData(20, 45, false)]
        public void A_design_above_the_smiths_skill_says_so(int difficulty, int skill, bool expected)
        {
            SuggestDecision decision = AdvisorPresentation.Decide(Result(Design(P("blade", BladeType)), difficulty: difficulty), Current, skill, forOrder: false);

            Assert.Equal(expected, decision.NeedsMoreSkill);
            Assert.Equal(difficulty, decision.Difficulty);
            Assert.Equal(skill, decision.Skill);
        }

        [Fact]
        public void A_search_that_stopped_early_is_never_final()
        {
            Assert.False(AdvisorPresentation.Decide(Result(Current, stoppedEarly: true), Current, 100, false).IsFinal);
            Assert.False(AdvisorPresentation.Decide(Result(Current, legal: false, stoppedEarly: true), Current, 100, true).IsFinal);
            Assert.True(AdvisorPresentation.Decide(Result(Current, legal: false), Current, 100, true).IsFinal);
        }

        [Fact]
        public void The_tooltip_shows_only_what_the_screen_does_not()
        {
            WeaponScore score = Score();

            AdvisorTooltipRow[] rows = AdvisorPresentation.TooltipRows(score).ToArray();

            Assert.Equal(new[]
            {
                AdvisorTooltipRowKind.CombatScore, AdvisorTooltipRowKind.BestAttack, AdvisorTooltipRowKind.DamageAgainstLightArmour,
                AdvisorTooltipRowKind.DamageAgainstMediumArmour, AdvisorTooltipRowKind.DamageAgainstHeavyArmour, AdvisorTooltipRowKind.SaleValue
            }, rows.Select(r => r.Kind));
            AxisReason damage = score.Axes.Single(a => a.Kind == AdvisorAxisKind.EffectiveDamage).Reason;
            Assert.Equal(score.CombatTotal, rows[0].Value);
            Assert.Equal(damage.Mode, rows[1].Mode);
            Assert.Equal(new[] { 20f, 40f, 60f }, rows.Skip(2).Take(3).Select(r => r.Armour));
            Assert.Equal(new[] { damage.EffectiveAtLight, damage.EffectiveAtMedium, damage.EffectiveAtHeavy }, rows.Skip(2).Take(3).Select(r => r.Value));
            Assert.Equal(1200f, rows[5].Value);
        }

        [Fact]
        public void Without_a_score_the_tooltip_has_no_rows()
        {
            Assert.Empty(AdvisorPresentation.TooltipRows(null));
        }

        [Theory]
        [InlineData(BladeType, AdvisorPieceKind.Blade)]
        [InlineData(GuardType, AdvisorPieceKind.Guard)]
        [InlineData(HandleType, AdvisorPieceKind.Handle)]
        [InlineData(PommelType, AdvisorPieceKind.Pommel)]
        [InlineData(99, AdvisorPieceKind.Unknown)]
        [InlineData(-1, AdvisorPieceKind.Unknown)]
        public void PieceKindFor_ReturnsTheExpectedKind(int pieceType, AdvisorPieceKind expected)
        {
            Assert.Equal(expected, AdvisorPresentation.PieceKindFor(pieceType));
        }
    }
}
