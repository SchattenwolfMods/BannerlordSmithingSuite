using System.Linq;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>Tests for <see cref="AdvisorApplyPlanner"/>: the engine-free steps that set a found design.</summary>
    public class AdvisorApplyPlannerTests
    {
        private const string Template = "OneHandedSword";

        private static DesignPiece P(string id, int type, int scale) => new DesignPiece(id, type, 1, scale);

        private static DesignCandidate C(params DesignPiece[] pieces) => new DesignCandidate(Template, pieces);

        private static DesignCandidate Current() => C(P("b0", 0, 100), P("g0", 1, 100), P("h0", 2, 100), P("p0", 3, 100));

        [Fact]
        public void Plan_EqualToCurrentDesign_IsAlreadyCurrent()
        {
            ApplyPlan plan = AdvisorApplyPlanner.Plan(Current(), Current());
            Assert.Equal(ApplyAvailability.AlreadyCurrent, plan.Availability);
            Assert.Empty(plan.Operations);
        }

        [Fact]
        public void Plan_SameIdsButOtherScale_IsAvailable()
        {
            DesignCandidate found = C(P("b0", 0, 105), P("g0", 1, 100), P("h0", 2, 100), P("p0", 3, 100));
            Assert.Equal(ApplyAvailability.Available, AdvisorApplyPlanner.Plan(found, Current()).Availability);
        }

        [Fact]
        public void Plan_OrdersOperationsBySlotAndClampsScale()
        {
            ApplyPlan plan = AdvisorApplyPlanner.Plan(C(P("p1", 3, 120), P("b1", 0, 80), P("h1", 2, 95), P("g1", 1, 100)), Current());

            Assert.Equal(ApplyAvailability.Available, plan.Availability);
            Assert.Equal(new[] { 0, 1, 2, 3 }, plan.Operations.Select(o => o.PieceType).ToArray());
            Assert.Equal(new[] { "b1", "g1", "h1", "p1" }, plan.Operations.Select(o => o.PieceId).ToArray());
            Assert.Equal(new[] { 90, 100, 95, 110 }, plan.Operations.Select(o => o.ScalePercentage).ToArray());
        }

        [Fact]
        public void Plan_ClampedScaleEqualToCurrent_IsAlreadyCurrent()
        {
            Assert.Equal(ApplyAvailability.AlreadyCurrent, AdvisorApplyPlanner.Plan(C(P("b0", 0, 130)), C(P("b0", 0, 110))).Availability);
        }

        [Fact]
        public void Plan_WithDuplicateUnknownEmptyOrNoPiece_IsInvalid()
        {
            Assert.Equal(ApplyAvailability.Invalid, AdvisorApplyPlanner.Plan(C(P("a", 0, 100), P("b", 0, 100)), Current()).Availability);
            Assert.Equal(ApplyAvailability.Invalid, AdvisorApplyPlanner.Plan(C(P("a", 4, 100)), Current()).Availability);
            Assert.Equal(ApplyAvailability.Invalid, AdvisorApplyPlanner.Plan(C(P("", 0, 100)), Current()).Availability);
            Assert.Equal(ApplyAvailability.Invalid, AdvisorApplyPlanner.Plan(C(), Current()).Availability);
        }

        [Fact]
        public void Plan_WithNullPiece_IsInvalid()
        {
            ApplyPlan plan = AdvisorApplyPlanner.Plan(C(P("b1", 0, 100), null), Current());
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
            ApplyPlan plan = AdvisorApplyPlanner.Plan(C(P("b1", 0, requested)), Current());
            Assert.Equal(ApplyAvailability.Available, plan.Availability);
            Assert.Equal(expected, plan.Operations.Single().ScalePercentage);
        }
    }
}
