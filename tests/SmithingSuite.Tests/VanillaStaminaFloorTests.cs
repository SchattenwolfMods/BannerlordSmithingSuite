using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// The smithy screen only enables smelting and refining while the smith has MORE than 10 stamina
    /// (CraftingVM.HaveEnergy). Automated work must stop at the same point, measured on the smith's real stamina -
    /// not on the smelt share or on what is left above the player's own "keep stamina" setting.
    /// </summary>
    public class VanillaStaminaFloorTests
    {
        private static SmithSnapshot Smith(int stamina)
            => new SmithSnapshot("a", "a", stamina, 300, 10, 6, new[] { TestStock.OreToIron1(0) });

        private static SmeltCandidate Stack(int count = 20)
            => new SmeltCandidate("sword", "sword", count, false, 10, "tpl", false, "sword",
                new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 }, false, ItemQualityLevel.Common, false);

        private static int Smelts(SmithSnapshot smith)
            => SmeltPlanner.Plan(new[] { smith }, new[] { Stack() }, TestStock.AmpleCharcoal(), null).Actions.Count;

        private static RunPreview Preview(int stamina, int sharePercent, SmeltCandidate[] candidates, int keepStamina = 0)
        {
            ISmithingConnector connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith(stamina) }, candidates,
                TestStock.Of((TestStock.IronOre, 40), (TestStock.Charcoal, 40)));
            if (keepStamina > 0)
            {
                connector = new StaminaFloorConnector(connector, keepStamina);
            }

            var options = new SmithingRunOptions(sharePercent, SmeltGuardRules.Default, new RefinePolicy(RefineGoal.Balanced, 100, 0));
            return SmithingRun.Preview(connector, options, new WaitTrace());
        }

        [Theory]
        [InlineData(10, 0)]
        [InlineData(11, 1)]
        [InlineData(20, 1)]
        [InlineData(21, 2)]
        [InlineData(30, 2)]
        public void Smelting_needs_more_than_ten_stamina_before_every_action(int stamina, int expected)
        {
            Assert.Equal(expected, Smelts(Smith(stamina)));
            Assert.Equal(expected, Smith(stamina).Capacity);
        }

        [Theory]
        [InlineData(10, 0)]
        [InlineData(11, 1)]
        [InlineData(16, 1)]
        [InlineData(17, 2)]
        public void Refining_needs_more_than_ten_stamina_before_every_action(int stamina, int expected)
        {
            Assert.Equal(expected, Preview(stamina, 0, new SmeltCandidate[0]).Refine.Actions.Count);
            Assert.Equal(expected, Smith(stamina).RefineCapacity);
        }

        [Fact]
        public void The_floor_counts_real_stamina_not_the_smelt_share()
        {
            // Share 50 % of 20 is a budget of 10: the smith has 20, so one smelt is allowed.
            Assert.Single(Preview(20, 50, new[] { Stack() }).Smelt.Actions);
        }

        [Fact]
        public void The_floor_counts_real_stamina_not_what_is_left_above_the_kept_amount()
        {
            // Keep 20 of 30: 10 may be spent, and the smith has 30, so one smelt is allowed.
            Assert.Single(Preview(30, 100, new[] { Stack() }, keepStamina: 20).Smelt.Actions);
        }

        [Fact]
        public void Refining_after_smelting_sees_the_stamina_smelting_left()
        {
            // 30 -> two smelts -> 10 left: no refine.
            RunPreview preview = Preview(30, 100, new[] { Stack() });

            Assert.Equal(2, preview.Smelt.Actions.Count);
            Assert.Empty(preview.Refine.Actions);
        }

        [Fact]
        public void The_gap_reason_names_the_stamina_that_is_really_needed()
        {
            PlanGapReason reason = PlanGapAnalyzer.Analyze(Preview(10, 0, new SmeltCandidate[0]))
                .Single(r => r.Kind == PlanGapKind.NoStaminaForRefine);

            Assert.Equal((10, 11), (reason.Available, reason.Needed));
        }
    }
}
