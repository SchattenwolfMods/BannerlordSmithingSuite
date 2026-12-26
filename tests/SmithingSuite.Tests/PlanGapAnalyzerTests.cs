using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>SPEC-SLICE9 D3 / AC1: why a phase is empty, computed from the preview and nothing else.</summary>
    public class PlanGapAnalyzerTests
    {
        private static SmithSnapshot Smith(string id, int stamina, int smeltCost = 10, int refineCost = 6, int max = 110,
            RefineFormulaSnapshot[] formulas = null)
            => new SmithSnapshot(id, id, stamina, max, smeltCost, refineCost,
                formulas ??  new[] { TestStock.WoodToCharcoal(0), TestStock.OreToIron1(1), TestStock.Iron1ToIron2(2) });

        private static SmeltCandidate Stack(string key, int count = 2, int charcoalDelta = -1, bool locked = false)
            => new SmeltCandidate(key, key, count, locked, 10, "tpl", false, key,
                new[] { 0, 0, 0, 0, 0, 0, 0, 0, charcoalDelta }, false, ItemQualityLevel.Common, false);

        private static RunPreview Plan(SmithSnapshot[] smiths, SmeltCandidate[] stacks, MaterialStock stock, int share = 100,
            IEnumerable<string> excluded = null)
        {
            var connector = new SmithingRunTests.FakeSmithingConnector(smiths, stacks, stock);
            return SmithingRun.Preview(connector, new SmithingRunOptions(share, SmeltGuardRules.Default),
                new SmithingRunTests.NoOpTrace(), excluded);
        }

        private static RunPreview PlanWithReserve(SmithSnapshot[] smiths, SmeltCandidate[] stacks, MaterialStock stock, int reserve)
        {
            var connector = new SmithingRunTests.FakeSmithingConnector(smiths, stacks, stock);
            return SmithingRun.Preview(connector,
                new SmithingRunOptions(100, SmeltGuardRules.Default, new RefinePolicy(RefineGoal.Balanced, 10, reserve)),
                new SmithingRunTests.NoOpTrace());
        }

        [Fact]
        public void Reserve_AtTheReserveWithoutWood_IsACharcoalGap_NotABudgetGap()
        {
            // Charcoal 5 == reserve, a smelt needs 1: it needs 6 and the stock has 5; Hardwood 0 cannot make the sixth.
            var preview = PlanWithReserve(new[] { Smith("a", 110) }, new[] { Stack("sword") }, TestStock.Of((TestStock.Charcoal, 5)), reserve: 5);

            var kinds = Kinds(PlanGapAnalyzer.Analyze(preview));
            PlanGapReason reason = PlanGapAnalyzer.Analyze(preview).First(r => r.Kind == PlanGapKind.SmeltNeedsCharcoal);
            Assert.DoesNotContain(PlanGapKind.SmeltBudgetTooSmall, kinds);
            Assert.Equal((1, 5, 5, 2, 0), (reason.CharcoalNeed, reason.CharcoalHave, reason.CharcoalReserve, reason.HardwoodNeed, reason.HardwoodHave));
        }

        [Fact]
        public void Reserve_WithoutOne_IsNotMentioned()
        {
            var preview = PlanWithReserve(new[] { Smith("a", 110) }, new[] { Stack("sword") }, TestStock.Of((TestStock.Wood, 1)), reserve: 0);

            Assert.Equal(0, PlanGapAnalyzer.Analyze(preview).First(r => r.Kind == PlanGapKind.SmeltNeedsCharcoal).CharcoalReserve);
        }

        [Fact]
        public void Reserve_RefiningTreatsTheReservedCharcoalAsNotAtHand()
        {
            // Ore 10, Charcoal 5 == reserve, no Hardwood, no weapon: refining cannot use the reserve.
            var preview = PlanWithReserve(new[] { Smith("a", 110) }, new SmeltCandidate[0],
                TestStock.Of((TestStock.IronOre, 10), (TestStock.Charcoal, 5)), reserve: 5);

            PlanGapReason reason = PlanGapAnalyzer.Analyze(preview).First(r => r.Kind == PlanGapKind.NoRefineMaterials);
            Assert.Equal(5, reason.CharcoalReserve);
            Assert.Contains(reason.Shortfalls, s => s.Material == TestStock.Charcoal);
        }

        [Fact]
        public void HardwoodReserve_TakesTheReservedWoodOutOfWhatCharcoalCanBeMadeFrom()
        {
            // Charcoal 0, Hardwood 2 == the Hardwood reserve: no wood is free for charcoal, so smelting is a charcoal gap.
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("a", 110) }, new[] { Stack("sword") }, TestStock.Of((TestStock.Wood, 2)));
            var preview = SmithingRun.Preview(connector,
                new SmithingRunOptions(100, SmeltGuardRules.Default, new RefinePolicy(RefineGoal.Balanced, 10, 0, 100, 2)),
                new SmithingRunTests.NoOpTrace());

            PlanGapReason reason = PlanGapAnalyzer.Analyze(preview).First(r => r.Kind == PlanGapKind.SmeltNeedsCharcoal);
            Assert.Equal((0, 2), (reason.HardwoodHave, reason.HardwoodReserve));
        }

        private static List<PlanGapKind> Kinds(IReadOnlyList<PlanGapReason> reasons) => reasons.Select(r => r.Kind).ToList();

        [Fact]
        public void NoSmith_IsTheOnlyLine()
        {
            var preview = Plan(new SmithSnapshot[0], new[] { Stack("sword") }, TestStock.Of((TestStock.Wood, 9)));
            Assert.Equal(new[] { PlanGapKind.NoSmith }, Kinds(PlanGapAnalyzer.Analyze(preview)));
        }

        [Fact]
        public void NoWeapon_SuppressesEverySmeltRuleBelowIt()
        {
            // Share 0 would be a smelt reason of its own - rule 2 hides it.
            var preview = Plan(new[] { Smith("a", 110) }, new SmeltCandidate[0], TestStock.Of((TestStock.IronOre, 9), (TestStock.Charcoal, 9)), share: 0);
            var kinds = Kinds(PlanGapAnalyzer.Analyze(preview));
            Assert.Equal(PlanGapKind.NoSmeltableWeapon, kinds[0]);
            Assert.DoesNotContain(PlanGapKind.SmeltShareZero, kinds);
        }

        [Fact]
        public void AllStacksProtected_NamesTheCount_AndSuppressesLeftOutAndShare()
        {
            var preview = Plan(new[] { Smith("a", 110) }, new[] { Stack("sword", locked: true), Stack("axe", locked: true) },
                new MaterialStock(), share: 0, excluded: new[] { "sword" });
            IReadOnlyList<PlanGapReason> reasons = PlanGapAnalyzer.Analyze(preview);
            Assert.Equal(PlanGapKind.AllStacksProtected, reasons[0].Kind);
            Assert.Equal(2, reasons[0].Count);
            Assert.DoesNotContain(reasons, r => r.Kind == PlanGapKind.AllStacksLeftOut || r.Kind == PlanGapKind.SmeltShareZero);
        }

        [Fact]
        public void AllRemainingStacksLeftOut_IsReported_AndSuppressesShare()
        {
            var preview = Plan(new[] { Smith("a", 110) }, new[] { Stack("sword"), Stack("axe", locked: true) },
                TestStock.AmpleCharcoal(), share: 0, excluded: new[] { "sword" });
            var kinds = Kinds(PlanGapAnalyzer.Analyze(preview));
            Assert.Equal(PlanGapKind.AllStacksLeftOut, kinds[0]);
            Assert.DoesNotContain(PlanGapKind.SmeltShareZero, kinds);
        }

        [Fact]
        public void LeftOutArgument_WinsOverThePreviewsOwnSet()
        {
            var preview = Plan(new[] { Smith("a", 110) }, new[] { Stack("sword") }, TestStock.AmpleCharcoal(), share: 0);
            Assert.Equal(PlanGapKind.SmeltShareZero, PlanGapAnalyzer.Analyze(preview)[0].Kind);
            Assert.Equal(PlanGapKind.AllStacksLeftOut, PlanGapAnalyzer.Analyze(preview, new[] { "sword" })[0].Kind);
        }

        [Fact]
        public void AllOpenStacksLeftOut_IgnoresProtectedStacks_AndNeedsEveryOpenOneLeftOut()
        {
            var preview = Plan(new[] { Smith("a", 110) }, new[] { Stack("sword"), Stack("mace"), Stack("axe", locked: true) },
                TestStock.AmpleCharcoal(), share: 0);
            Assert.True(PlanGapAnalyzer.AllOpenStacksLeftOut(preview, new HashSet<string> { "sword", "mace" }));
            Assert.False(PlanGapAnalyzer.AllOpenStacksLeftOut(preview, new HashSet<string> { "sword" }));
            Assert.False(PlanGapAnalyzer.AllOpenStacksLeftOut(preview, new HashSet<string>()));
        }

        [Fact]
        public void AllOpenStacksLeftOut_IsFalse_WhenEveryStackIsProtected()
        {
            var preview = Plan(new[] { Smith("a", 110) }, new[] { Stack("axe", locked: true) }, TestStock.AmpleCharcoal(), share: 0);
            Assert.False(PlanGapAnalyzer.AllOpenStacksLeftOut(preview, new HashSet<string> { "axe" }));
        }

        [Fact]
        public void ShareZero_IsReported()
        {
            var preview = Plan(new[] { Smith("a", 110) }, new[] { Stack("sword") }, TestStock.AmpleCharcoal(), share: 0);
            Assert.Equal(PlanGapKind.SmeltShareZero, PlanGapAnalyzer.Analyze(preview)[0].Kind);
        }

        private static RunPreview PausedPlan(SettingsPause pause, SmithSnapshot[] smiths)
        {
            var connector = new SmithingRunTests.FakeSmithingConnector(
                smiths, new[] { Stack("sword") }, TestStock.AmpleCharcoal());
            return SmithingRun.Preview(connector, new SmithingRunOptions(100, SmeltGuardRules.Default, null, pause),
                new SmithingRunTests.NoOpTrace());
        }

        [Fact]
        public void PausedByTheSettings_IsTheOnlyReason_NotTheShare()
        {
            var preview = PausedPlan(SettingsPause.SmeltingAndRefining, new[] { Smith("a", 110) });
            Assert.Equal(new[] { PlanGapKind.SettingsPaused }, Kinds(PlanGapAnalyzer.Analyze(preview)));
        }

        [Fact]
        public void SmeltingPausedByTheSettings_IsNamed_NotTheShare()
        {
            var kinds = Kinds(PlanGapAnalyzer.Analyze(PausedPlan(SettingsPause.Smelting, new[] { Smith("a", 110) })));
            Assert.Equal(PlanGapKind.SmeltingPaused, kinds[0]);
            Assert.DoesNotContain(PlanGapKind.SmeltShareZero, kinds);
        }

        [Fact]
        public void Charcoal_UsesTheCandidatesOutputAndTheRealFormula()
        {
            // 2 charcoal per weapon, none in stock, Wood 2 -> Charcoal 1: two refines = 4 Hardwood, 1 in stock.
            var preview = Plan(new[] { Smith("a", 110) }, new[] { Stack("sword", charcoalDelta: -2) }, TestStock.Of((TestStock.Wood, 1)));
            PlanGapReason reason = PlanGapAnalyzer.Analyze(preview).First(r => r.Kind == PlanGapKind.SmeltNeedsCharcoal);
            Assert.Equal((2, 0, 4, 1), (reason.CharcoalNeed, reason.CharcoalHave, reason.HardwoodNeed, reason.HardwoodHave));
        }

        [Fact]
        public void Charcoal_AnyOfTheSmithsFormulasCounts_AndTheCheaperOneWins()
        {
            // The first smith has the vanilla 2 Hardwood -> 1 Charcoal; the second the CharcoalMaker yield of 3.
            var preview = Plan(
                new[] { Smith("a", 110, formulas: new[] { TestStock.WoodToCharcoal(0) }), Smith("b", 110, formulas: new[] { TestStock.WoodToCharcoal(0, charcoalOut: 3) }) },
                new[] { Stack("sword", charcoalDelta: -3) }, TestStock.Of((TestStock.Wood, 1)));
            PlanGapReason reason = PlanGapAnalyzer.Analyze(preview).First(r => r.Kind == PlanGapKind.SmeltNeedsCharcoal);
            Assert.Equal(2, reason.HardwoodNeed);
        }

        [Fact]
        public void Charcoal_NoRecipeAnywhere_HasItsOwnLine()
        {
            var preview = Plan(new[] { Smith("a", 110, formulas: new[] { TestStock.OreToIron1(0) }) }, new[] { Stack("sword") }, new MaterialStock());
            PlanGapReason reason = PlanGapAnalyzer.Analyze(preview).First(r => r.Kind == PlanGapKind.SmeltNeedsCharcoalNoRecipe);
            Assert.Equal((1, 0), (reason.CharcoalNeed, reason.CharcoalHave));
        }

        [Fact]
        public void Budget_IncludesTheCharcoalRefine_WhenCharcoalMustBeMade()
        {
            // Stamina 12: one smelt (10) + one charcoal refine (6) = 16, and more than 10 must be left before the smelt, so 17.
            var preview = Plan(new[] { Smith("a", 12, max: 100) }, new[] { Stack("sword") }, TestStock.Of((TestStock.Wood, 20)), share: 100);
            PlanGapReason reason = PlanGapAnalyzer.Analyze(preview).First(r => r.Kind == PlanGapKind.SmeltBudgetTooSmall);
            Assert.Equal((100, 12, 17), (reason.SharePercent, reason.Available, reason.Needed));
        }

        [Fact]
        public void Budget_WithCharcoalInStock_NeedsOnlyTheSmelt()
        {
            var preview = Plan(new[] { Smith("a", 15, smeltCost: 20) }, new[] { Stack("sword") }, TestStock.AmpleCharcoal(), share: 50);
            PlanGapReason reason = PlanGapAnalyzer.Analyze(preview).First(r => r.Kind == PlanGapKind.SmeltBudgetTooSmall);
            Assert.Equal((7, 20), (reason.Available, reason.Needed));
        }

        [Fact]
        public void Charcoal_AndBudget_NeverBothAppear()
        {
            var preview = Plan(new[] { Smith("a", 5) }, new[] { Stack("sword") }, TestStock.Of((TestStock.Wood, 1)));
            var kinds = Kinds(PlanGapAnalyzer.Analyze(preview));
            Assert.Contains(PlanGapKind.SmeltNeedsCharcoal, kinds);
            Assert.DoesNotContain(PlanGapKind.SmeltBudgetTooSmall, kinds);
        }

        [Fact]
        public void OwnersCase_NoWeapon_AndTheClosestRecipe_WithoutAStaminaLine()
        {
            // One smith at full stamina, Hardwood 1, nothing else, no weapons.
            var preview = Plan(new[] { Smith("a", 110) }, new SmeltCandidate[0], TestStock.Of((TestStock.Wood, 1)));
            IReadOnlyList<PlanGapReason> reasons = PlanGapAnalyzer.Analyze(preview);

            Assert.Equal(new[] { PlanGapKind.NoSmeltableWeapon, PlanGapKind.NoRefineMaterials }, Kinds(reasons));
            PlanGapReason refine = reasons[1];
            Assert.Equal(1, refine.Recipe.FormulaIndex); // Iron Ore + Charcoal -> Iron1; the Iron1 recipe is not raw
            Assert.Equal(2, refine.Shortfalls.Count);
            PlanGapShortfall ore = refine.Shortfalls.Single(s => s.Material == TestStock.IronOre);
            Assert.Equal((1, 0, -1), (ore.Missing, ore.Have, ore.MadeFromMaterial));
            PlanGapShortfall charcoal = refine.Shortfalls.Single(s => s.Material == TestStock.Charcoal);
            Assert.Equal((1, 0, TestStock.Wood, 2, 1), (charcoal.Missing, charcoal.Have, charcoal.MadeFromMaterial, charcoal.MadeFromNeed, charcoal.MadeFromHave));
        }

        [Fact]
        public void Hardwood2_NoOre_NamesTheIronRecipe_NotTheFallback()
        {
            // The charcoal producer is applicable (2 Hardwood) but makes no iron: refining is still empty, and says why.
            var preview = Plan(new[] { Smith("a", 110) }, new SmeltCandidate[0], TestStock.Of((TestStock.Wood, 2)));
            var kinds = Kinds(PlanGapAnalyzer.Analyze(preview));
            Assert.Equal(new[] { PlanGapKind.NoSmeltableWeapon, PlanGapKind.NoRefineMaterials }, kinds);
            Assert.DoesNotContain(PlanGapKind.NoReasonFound, kinds);
        }

        [Fact]
        public void IronRecipeWithOreAndHardwoodForItsCharcoal_HasMaterials()
        {
            // Ore 1, no charcoal, Hardwood 2 (= one charcoal): materials are there; only the stamina is missing.
            var preview = Plan(new[] { Smith("a", 3) }, new SmeltCandidate[0], TestStock.Of((TestStock.IronOre, 1), (TestStock.Wood, 2)));
            var kinds = Kinds(PlanGapAnalyzer.Analyze(preview));
            Assert.Equal(new[] { PlanGapKind.NoSmeltableWeapon, PlanGapKind.NoStaminaForRefine }, kinds);
        }

        [Fact]
        public void Hardwood_NeededDirectlyIsNotCountedTwiceForTheCharcoal()
        {
            // Wood 1 + Charcoal 1 -> Iron1: 1 Hardwood direct plus 2 Hardwood for the missing charcoal = 3.
            var formulas = new[] { TestStock.WoodToCharcoal(0), new RefineFormulaSnapshot(1, TestStock.Wood, 1, TestStock.Charcoal, 1, TestStock.Iron1, 1, 0, 0) };
            var one = Plan(new[] { Smith("a", 3, formulas: formulas) }, new SmeltCandidate[0], TestStock.Of((TestStock.Wood, 2)));
            PlanGapReason reason = PlanGapAnalyzer.Analyze(one).Single(r => r.Kind == PlanGapKind.NoRefineMaterials);
            Assert.Equal(1, reason.Recipe.FormulaIndex);
            PlanGapShortfall charcoal = Assert.Single(reason.Shortfalls);
            Assert.Equal((1, 0, TestStock.Wood, 2, 1), (charcoal.Missing, charcoal.Have, charcoal.MadeFromMaterial, charcoal.MadeFromNeed, charcoal.MadeFromHave));

            var enough = Plan(new[] { Smith("a", 3, formulas: formulas) }, new SmeltCandidate[0], TestStock.Of((TestStock.Wood, 3)));
            Assert.DoesNotContain(PlanGapKind.NoRefineMaterials, Kinds(PlanGapAnalyzer.Analyze(enough)));
        }

        [Fact]
        public void RestSmelts_MeanSmeltingIsNotTheGap()
        {
            // Share 1 % of 110 cannot pay a smelt in the SMELT phase, the REST phase smelts with the leftover stamina.
            var preview = Plan(new[] { Smith("a", 110) }, new[] { Stack("sword") }, TestStock.AmpleCharcoal(), share: 1);
            Assert.Empty(preview.Smelt.Actions);
            Assert.NotEmpty(preview.Rest.Actions);
            var kinds = Kinds(PlanGapAnalyzer.Analyze(preview));
            Assert.DoesNotContain(PlanGapKind.SmeltBudgetTooSmall, kinds);
            Assert.DoesNotContain(PlanGapKind.NoReasonFound, kinds);
        }

        [Fact]
        public void Budget_NamesTheSmithClosestToAffordingASmelt_NotTheBiggestBudget()
        {
            // a: budget 7 of a smelt costing 20 (short by 13); b: budget 4 of a smelt costing 12 (short by 8). Neither can pay one at all.
            var preview = Plan(new[] { Smith("a", 15, smeltCost: 20, max: 100), Smith("b", 9, smeltCost: 12, max: 100) },
                new[] { Stack("sword") }, TestStock.AmpleCharcoal(), share: 50);
            PlanGapReason reason = PlanGapAnalyzer.Analyze(preview).First(r => r.Kind == PlanGapKind.SmeltBudgetTooSmall);
            Assert.Equal((4, 12), (reason.Available, reason.Needed));
        }

        [Fact]
        public void RefineStamina_OnlyConsidersSmithsWhoKnowAnIronRecipe()
        {
            // a has the stamina but no recipe, b has the recipes but only 3 stamina: b's numbers are named.
            var preview = Plan(new[] { Smith("a", 110, formulas: new RefineFormulaSnapshot[0]), Smith("b", 3) }, new SmeltCandidate[0],
                TestStock.Of((TestStock.IronOre, 5), (TestStock.Charcoal, 5)));
            IReadOnlyList<PlanGapReason> reasons = PlanGapAnalyzer.Analyze(preview);
            Assert.Equal(new[] { PlanGapKind.NoSmeltableWeapon, PlanGapKind.NoStaminaForRefine }, Kinds(reasons));
            Assert.Equal((3, 11), (reasons[1].Available, reasons[1].Needed));
        }

        [Fact]
        public void StaminaOnly_NamesStaminaAndNothingAboutMaterials()
        {
            // Materials for the ore recipe are there; the smith cannot pay the 6-stamina refine (the game wants more than 10).
            var preview = Plan(new[] { Smith("a", 3) }, new SmeltCandidate[0], TestStock.Of((TestStock.IronOre, 5), (TestStock.Charcoal, 5)));
            IReadOnlyList<PlanGapReason> reasons = PlanGapAnalyzer.Analyze(preview);
            Assert.Equal(new[] { PlanGapKind.NoSmeltableWeapon, PlanGapKind.NoStaminaForRefine }, Kinds(reasons));
            Assert.Equal((3, 11), (reasons[1].Available, reasons[1].Needed));
        }

        [Fact]
        public void RefineRules_CollectBoth_WhenStaminaAndMaterialsAreMissing()
        {
            var preview = Plan(new[] { Smith("a", 3) }, new SmeltCandidate[0], new MaterialStock());
            var kinds = Kinds(PlanGapAnalyzer.Analyze(preview));
            Assert.Equal(new[] { PlanGapKind.NoSmeltableWeapon, PlanGapKind.NoStaminaForRefine, PlanGapKind.NoRefineMaterials }, kinds);
        }

        [Fact]
        public void ClosestRecipe_SmallestShortfallWins_TiesGoToTheHigherOutputTier()
        {
            var smallShortfall = new RefineFormulaSnapshot(5, TestStock.IronOre, 1, TestStock.Charcoal, 0, TestStock.Iron1, 1, 0, 0);
            var tiedLowTier = new RefineFormulaSnapshot(6, TestStock.IronOre, 1, TestStock.Charcoal, 0, TestStock.Iron1, 2, 0, 0);
            var tiedHighTier = new RefineFormulaSnapshot(7, TestStock.IronOre, 1, TestStock.Charcoal, 0, TestStock.Iron2, 1, 0, 0);
            var bigShortfall = new RefineFormulaSnapshot(8, TestStock.IronOre, 4, TestStock.Charcoal, 0, TestStock.Iron3, 1, 0, 0);
            var preview = Plan(new[] { Smith("a", 110, formulas: new[] { bigShortfall, tiedLowTier, tiedHighTier, smallShortfall }) },
                new SmeltCandidate[0], new MaterialStock());
            Assert.Equal(7, PlanGapAnalyzer.Analyze(preview).Single(r => r.Kind == PlanGapKind.NoRefineMaterials).Recipe.FormulaIndex);
        }

        [Fact]
        public void ClosestRecipe_SkipsCharcoalProducers_AndNonRawRecipes()
        {
            // Only a charcoal producer and an Iron1 -> Iron2 recipe: nothing qualifies, so the fallback line appears.
            var preview = Plan(new[] { Smith("a", 110, formulas: new[] { TestStock.WoodToCharcoal(0), TestStock.Iron1ToIron2(1) }) },
                new SmeltCandidate[0], new MaterialStock());
            Assert.DoesNotContain(PlanGapKind.NoRefineMaterials, Kinds(PlanGapAnalyzer.Analyze(preview)));
        }

        [Fact]
        public void Fallback_IsOneLine_AndLogsThePreviewSummary()
        {
            // A smith who cannot pay any smelt or refine and knows no recipe: no rule matches either phase.
            var preview = Plan(new[] { Smith("a", 110, smeltCost: 0, refineCost: 0, formulas: new RefineFormulaSnapshot[0]) },
                new[] { Stack("sword") }, TestStock.AmpleCharcoal());
            var log = new List<string>();
            IReadOnlyList<PlanGapReason> reasons = PlanGapAnalyzer.Analyze(preview, null, log.Add);
            Assert.Equal(new[] { PlanGapKind.NoReasonFound }, Kinds(reasons));
            Assert.Equal(2, log.Count);
            Assert.Contains("SMELT", log[0]);
            Assert.Contains("REFINE", log[1]);
            Assert.Contains("a stamina 110/110", log[0]);
            Assert.Contains("candidates 1", log[0]);
        }

        [Fact]
        public void Fallback_IsNotAdded_WhileThePlanHasAnyAction()
        {
            // Smelting is planned; refining is empty (no recipe known) and no rule explains it - the plan is not empty, so no fallback line.
            var preview = Plan(new[] { Smith("a", 110, formulas: new RefineFormulaSnapshot[0]) }, new[] { Stack("sword") }, TestStock.AmpleCharcoal());
            Assert.NotEmpty(preview.Smelt.Actions);
            Assert.Empty(preview.Refine.Actions);
            var log = new List<string>();
            Assert.DoesNotContain(PlanGapKind.NoReasonFound, Kinds(PlanGapAnalyzer.Analyze(preview, null, log.Add)));
            Assert.Single(log); // still logged
        }

        [Fact]
        public void RefineStamina_CharcoalFirst_NamesTheTotalIncludingTheCharcoalRefines()
        {
            // Ore 2, no charcoal, Hardwood 28, stamina 8, refine 6: the only iron recipe needs one charcoal refine first (12), and more than 10 must be left before the second one, so 17.
            var preview = Plan(new[] { Smith("a", 8) }, new SmeltCandidate[0],
                TestStock.Of((TestStock.IronOre, 2), (TestStock.Wood, 28)));
            Assert.Empty(preview.Refine.Actions);
            IReadOnlyList<PlanGapReason> reasons = PlanGapAnalyzer.Analyze(preview);
            PlanGapReason refine = Assert.Single(reasons, r => r.Kind == PlanGapKind.NoStaminaForRefine);
            Assert.Equal((8, 17, true), (refine.Available, refine.Needed, refine.IncludesCharcoal));
            Assert.DoesNotContain(PlanGapKind.NoReasonFound, Kinds(reasons));
        }

        [Fact]
        public void RefineStamina_OneRefine_DoesNotClaimCharcoal()
        {
            var preview = Plan(new[] { Smith("a", 3) }, new SmeltCandidate[0], TestStock.Of((TestStock.IronOre, 5), (TestStock.Charcoal, 5)));
            Assert.False(PlanGapAnalyzer.Analyze(preview).Single(r => r.Kind == PlanGapKind.NoStaminaForRefine).IncludesCharcoal);
        }

        [Fact]
        public void NoReasonsAreGiven_ForPhasesThatPlanActions()
        {
            var preview = Plan(new[] { Smith("a", 110) }, new[] { Stack("sword") }, TestStock.AmpleCharcoal());
            Assert.NotEmpty(preview.Smelt.Actions);
            Assert.DoesNotContain(PlanGapKind.NoSmeltableWeapon, Kinds(PlanGapAnalyzer.Analyze(preview)));
            Assert.DoesNotContain(PlanGapKind.SmeltBudgetTooSmall, Kinds(PlanGapAnalyzer.Analyze(preview)));
        }

        [Fact]
        public void NeverMoreThanThreeLines()
        {
            var preview = Plan(new[] { Smith("a", 3) }, new SmeltCandidate[0], new MaterialStock());
            Assert.True(PlanGapAnalyzer.Analyze(preview).Count <= PlanGapAnalyzer.MaxLines);
        }
    }
}
