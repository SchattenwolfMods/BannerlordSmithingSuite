using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>SPEC-SLICE9 D2 / AC2: stacks the player leaves out are a planning input.</summary>
    public class StackExclusionTests
    {
        private static SmithSnapshot Smith(string id, int stamina, bool practical = false)
            => new SmithSnapshot(id, id, stamina, 300, 10, 6,
                new[] { TestStock.WoodToCharcoal(0), TestStock.OreToIron1(1) }, false, practical, false);

        private static SmeltCandidate Stack(string key, int count, int value, string itemId = null, string name = null)
            => new SmeltCandidate(itemId ?? key, name ?? key, count, false, value, "tpl", false, key,
                new[] { 0, 0, 0, 0, 0, 0, 0, 0, -1 }, false, ItemQualityLevel.Common, false);

        private static SmithingRunTests.FakeSmithingConnector Connector(MaterialStock stock = null, params SmeltCandidate[] stacks)
            => new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("a", 100, practical: true), Smith("b", 100) }, stacks, stock ?? TestStock.AmpleCharcoal());

        private static RunPreview Preview(SmithingRunTests.FakeSmithingConnector connector, int share, params string[] excluded)
            => SmithingRun.Preview(connector, new SmithingRunOptions(share, SmeltGuardRules.Default), new SmithingRunTests.NoOpTrace(), excluded);

        private static string[] SmeltedKeys(SmeltPlan plan) => plan.Actions.Select(a => a.StackKey).Distinct().ToArray();

        [Fact]
        public void ExcludedStack_IsNeverSmelted_ByAnySmith_InTheSmeltPhase()
        {
            var stacks = new[] { Stack("sword", 4, 50), Stack("axe", 4, 10) };
            RunPreview control = Preview(Connector(null, stacks), 50);
            Assert.Contains("sword", SmeltedKeys(control.Smelt));

            RunPreview preview = Preview(Connector(null, stacks), 50, "sword");
            Assert.DoesNotContain("sword", SmeltedKeys(preview.Smelt));
            Assert.Contains("axe", SmeltedKeys(preview.Smelt));
            Assert.Contains("sword", preview.ExcludedStacks);
        }

        [Fact]
        public void ExcludedStack_IsNeverSmelted_InTheRestSmeltPhase_Either()
        {
            // No ore, so refining spends nothing and the whole remaining stamina goes to REST SMELT.
            var stacks = new[] { Stack("sword", 4, 50), Stack("axe", 20, 10) };
            RunPreview control = Preview(Connector(null, stacks), 10);
            Assert.Contains("sword", SmeltedKeys(control.Rest));

            RunPreview preview = Preview(Connector(null, stacks), 10, "sword");
            Assert.NotEmpty(preview.Rest.Actions);
            Assert.DoesNotContain("sword", SmeltedKeys(preview.Rest));
            Assert.DoesNotContain("sword", SmeltedKeys(preview.Smelt));
        }

        [Fact]
        public void CharcoalRefines_AreRecomputedForTheRemainingSmelts_AndStockNeverGoesNegative()
        {
            // No charcoal in stock: every smelt needs one, made from Hardwood by a charcoal refine.
            var stock = TestStock.Of((TestStock.Wood, 100));
            var stacks = new[] { Stack("sword", 2, 50), Stack("axe", 2, 10) };
            RunPreview control = Preview(Connector(stock, stacks), 50);
            RunPreview preview = Preview(Connector(stock, stacks), 50, "sword");

            Assert.True(preview.Smelt.CharcoalActions.Count < control.Smelt.CharcoalActions.Count);
            Assert.Equal(preview.Smelt.Actions.Count, preview.Smelt.CharcoalActions.Count);
            for (int material = 0; material < 9; material++)
            {
                Assert.True(preview.After.Stock.Get(material) >= 0, "material " + material);
            }
        }

        [Fact]
        public void Fingerprint_AndBefore_AreUnchangedByExclusions()
        {
            var stacks = new[] { Stack("sword", 4, 50), Stack("axe", 4, 10) };
            RunPreview plain = Preview(Connector(null, stacks), 50);
            RunPreview left = Preview(Connector(null, stacks), 50, "sword");
            Assert.Equal(plain.Fingerprint, left.Fingerprint);
            Assert.Equal(plain.Before.Candidates.Count, left.Before.Candidates.Count);
            Assert.Empty(plain.ExcludedStacks);
        }

        [Fact]
        public void Execute_ReplaysThePlan_AndLeavesTheExcludedStackUntouched()
        {
            var stacks = new[] { Stack("sword", 4, 50), Stack("axe", 4, 10) };
            SmithingRunTests.FakeSmithingConnector connector = Connector(null, stacks);
            RunPreview preview = Preview(connector, 50, "sword");
            RunOutcome outcome = SmithingRun.Execute(connector, preview, new SmithingRunTests.NoOpTrace());

            Assert.False(outcome.IsStale);
            Assert.Equal(4, connector.RemainingOf("sword"));
            Assert.True(connector.RemainingOf("axe") < 4);
        }

        [Fact]
        public void TwoStacksOfOneItem_StayTwoSeparateRows()
        {
            var stacks = new[]
            {
                Stack("sword", 2, 50, itemId: "sword", name: "Sword"),
                Stack("sword:sturdy", 2, 50, itemId: "sword", name: "Sword")
            };
            var connector = new SmithingRunTests.FakeSmithingConnector(new[] { Smith("a", 100) }, stacks, TestStock.AmpleCharcoal());
            RunPreview preview = Preview(connector, 100);

            OverviewSmith smith = OverviewPresentation.From(preview).Smiths.Single();
            var smelts = smith.Actions.Where(a => a.VerbKey == "Smelt").ToList();
            Assert.Equal(new[] { "sword", "sword", "sword:sturdy", "sword:sturdy" }, smelts.Select(a => a.StackKey).OrderBy(k => k).ToArray());
            Assert.Equal(2, OverviewFormat.Group(smelts).Count);
        }
    }
}
