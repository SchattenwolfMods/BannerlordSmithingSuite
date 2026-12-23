using System.Linq;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>Tests for <see cref="AdvisorApplyPlanner"/>: the engine-free decision behind the advisor's Apply button.</summary>
    public class AdvisorApplyPlannerTests
    {
        private const string Template = "OneHandedSword";

        private static DesignPiece P(string id, int type, int scale) => new DesignPiece(id, type, 1, scale);

        private static DesignCandidate C(string template, params DesignPiece[] pieces) => new DesignCandidate(template, pieces);

        private static DesignCandidate Current() => C(Template, P("b0", 0, 100), P("g0", 1, 100), P("h0", 2, 100), P("p0", 3, 100));

        [Fact]
        public void Plan_WithoutSuggestion_IsNoSuggestion()
        {
            Assert.Equal(ApplyAvailability.NoSuggestion, AdvisorApplyPlanner.Plan(null, Current(), Template).Availability);
            Assert.Equal(ApplyAvailability.NoSuggestion, AdvisorApplyPlanner.Plan(C(Template), Current(), Template).Availability);
        }

        [Fact]
        public void Plan_ForOtherTemplate_IsTemplateMismatch()
        {
            ApplyPlan plan = AdvisorApplyPlanner.Plan(C("TwoHandedSword", P("b1", 0, 100)), Current(), Template);
            Assert.Equal(ApplyAvailability.TemplateMismatch, plan.Availability);
            Assert.Empty(plan.Operations);
        }

        [Fact]
        public void Plan_EqualToCurrentDesign_IsAlreadyCurrent()
        {
            ApplyPlan plan = AdvisorApplyPlanner.Plan(Current(), Current(), Template);
            Assert.Equal(ApplyAvailability.AlreadyCurrent, plan.Availability);
            Assert.Empty(plan.Operations);
        }

        [Fact]
        public void Plan_SameIdsButOtherScale_IsAvailable()
        {
            DesignCandidate suggestion = C(Template, P("b0", 0, 105), P("g0", 1, 100), P("h0", 2, 100), P("p0", 3, 100));
            Assert.Equal(ApplyAvailability.Available, AdvisorApplyPlanner.Plan(suggestion, Current(), Template).Availability);
        }

        [Fact]
        public void Plan_OrdersOperationsBySlotAndClampsScale()
        {
            DesignCandidate suggestion = C(Template, P("p1", 3, 120), P("b1", 0, 80), P("h1", 2, 95), P("g1", 1, 100));
            ApplyPlan plan = AdvisorApplyPlanner.Plan(suggestion, Current(), Template);

            Assert.Equal(ApplyAvailability.Available, plan.Availability);
            Assert.Equal(new[] { 0, 1, 2, 3 }, plan.Operations.Select(o => o.PieceType).ToArray());
            Assert.Equal(new[] { "b1", "g1", "h1", "p1" }, plan.Operations.Select(o => o.PieceId).ToArray());
            Assert.Equal(new[] { 90, 100, 95, 110 }, plan.Operations.Select(o => o.ScalePercentage).ToArray());
        }

        [Fact]
        public void Plan_ClampedScaleEqualToCurrent_IsAlreadyCurrent()
        {
            DesignCandidate current = C(Template, P("b0", 0, 110));
            Assert.Equal(ApplyAvailability.AlreadyCurrent, AdvisorApplyPlanner.Plan(C(Template, P("b0", 0, 130)), current, Template).Availability);
        }

        [Fact]
        public void Plan_WithDuplicateUnknownOrEmptyPiece_IsInvalid()
        {
            Assert.Equal(ApplyAvailability.Invalid, AdvisorApplyPlanner.Plan(C(Template, P("a", 0, 100), P("b", 0, 100)), Current(), Template).Availability);
            Assert.Equal(ApplyAvailability.Invalid, AdvisorApplyPlanner.Plan(C(Template, P("a", 4, 100)), Current(), Template).Availability);
            Assert.Equal(ApplyAvailability.Invalid, AdvisorApplyPlanner.Plan(C(Template, P("", 0, 100)), Current(), Template).Availability);
        }

        [Fact]
        public void Plan_WithNullPiece_IsInvalid()
        {
            ApplyPlan plan = AdvisorApplyPlanner.Plan(C(Template, P("b1", 0, 100), null), Current(), Template);
            Assert.Equal(ApplyAvailability.Invalid, plan.Availability);
            Assert.Empty(plan.Operations);
        }

        [Theory]
        [InlineData(89, 90)]
        [InlineData(90, 90)]
        [InlineData(110, 110)]
        [InlineData(111, 110)]
        [InlineData(100, 100)]
        public void Plan_ClampsScaleAtTheBoundaries(int requested, int expected)
        {
            Assert.Equal(expected, AdvisorApplyPlanner.Clamp(requested));
            ApplyPlan plan = AdvisorApplyPlanner.Plan(C(Template, P("b1", 0, requested)), Current(), Template);
            Assert.Equal(ApplyAvailability.Available, plan.Availability);
            Assert.Equal(expected, plan.Operations.Single().ScalePercentage);
        }

        [Fact]
        public void Plan_ForOtherSmith_IsOtherSmith()
        {
            DesignCandidate suggestion = C(Template, P("b1", 0, 100));
            ApplyPlan plan = AdvisorApplyPlanner.Plan(suggestion, Current(), Template, "smith_a", "smith_b");
            Assert.Equal(ApplyAvailability.OtherSmith, plan.Availability);
            Assert.Empty(plan.Operations);
        }

        [Fact]
        public void Plan_ForSameOrUnknownSmith_IsAvailable()
        {
            DesignCandidate suggestion = C(Template, P("b1", 0, 100));
            Assert.Equal(ApplyAvailability.Available, AdvisorApplyPlanner.Plan(suggestion, Current(), Template, "smith_a", "smith_a").Availability);
            Assert.Equal(ApplyAvailability.Available, AdvisorApplyPlanner.Plan(suggestion, Current(), Template, null, "smith_b").Availability);
            Assert.Equal(ApplyAvailability.Available, AdvisorApplyPlanner.Plan(suggestion, Current(), Template, "smith_a", null).Availability);
        }

        [Fact]
        public void Plan_ForOtherTemplateAndOtherSmith_ReportsTheTemplateFirst()
        {
            ApplyPlan plan = AdvisorApplyPlanner.Plan(C("TwoHandedSword", P("b1", 0, 100)), Current(), Template, "smith_a", "smith_b");
            Assert.Equal(ApplyAvailability.TemplateMismatch, plan.Availability);
        }

        [Fact]
        public void Plan_WithoutCrafting_IsNoCrafting()
        {
            ApplyPlan plan = AdvisorApplyPlanner.Plan(C(Template, P("b1", 0, 100)), null, Template, craftingAvailable: false);
            Assert.Equal(ApplyAvailability.NoCrafting, plan.Availability);
            Assert.Empty(plan.Operations);
        }

        [Fact]
        public void Plan_WithUnreadableHistory_IsUndoUnavailable()
        {
            ApplyPlan plan = AdvisorApplyPlanner.Plan(C(Template, P("b1", 0, 100)), Current(), Template, undoAvailable: false);
            Assert.Equal(ApplyAvailability.UndoUnavailable, plan.Availability);
            Assert.Empty(plan.Operations);
        }

        [Theory]
        [InlineData(SuggestionAbsence.NeverSearched, ApplyAvailability.NoSuggestion)]
        [InlineData(SuggestionAbsence.Discarded, ApplyAvailability.SuggestionDiscarded)]
        [InlineData(SuggestionAbsence.NothingFound, ApplyAvailability.NothingFound)]
        public void Plan_WithoutSuggestion_SaysWhyThereIsNone(SuggestionAbsence absence, ApplyAvailability expected) // B4
        {
            Assert.Equal(expected, AdvisorApplyPlanner.Plan(null, Current(), Template, absence: absence).Availability);
        }

        [Fact]
        public void Plan_WithASuggestion_IgnoresWhyThereWasNone() // B4
        {
            var suggestion = C(Template, P("b1", 0, 100), P("g0", 1, 100), P("h0", 2, 100), P("p0", 3, 100));

            var plan = AdvisorApplyPlanner.Plan(suggestion, Current(), Template, absence: SuggestionAbsence.NothingFound);

            Assert.Equal(ApplyAvailability.Available, plan.Availability);
        }

        [Fact]
        public void Plan_NoSuggestionWinsOverMissingCraftingAndHistory()
        {
            Assert.Equal(ApplyAvailability.NoSuggestion, AdvisorApplyPlanner.Plan(null, null, Template, null, null, false, false).Availability);
            Assert.Equal(ApplyAvailability.NoCrafting, AdvisorApplyPlanner.Plan(C(Template, P("b1", 0, 100)), null, Template, null, null, false, false).Availability);
        }

        [Fact]
        public void Plan_WithoutKnownCurrentDesign_IsAvailable()
        {
            Assert.Equal(ApplyAvailability.Available, AdvisorApplyPlanner.Plan(C(Template, P("b1", 0, 100)), null, Template).Availability);
        }
    }
}
