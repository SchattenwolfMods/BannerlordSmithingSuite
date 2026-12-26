using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bannerlord.UIExtenderEx.ViewModels;
using Helpers;
using SmithingSuite.Advisor;
using SmithingSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.WeaponDesign;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-7 (SPEC-SLICE8-UI.md AC15): opens the vanilla crafting screen the way the
    /// game does (<c>CraftingHelper.OpenCrafting</c>), waits for the advisor mixin and checks its two buttons under
    /// Undo/Redo: place, hit test, tooltip. Suggest Best (real widget click, T-0627) sets the found design in one click and
    /// spends nothing, ONE vanilla Undo brings the previous design back, and the button turns itself off once nothing
    /// better is found. Setup: the main hero as the
    /// smith with crafting skill 250 (restored afterwards), the sword template with whatever pieces the
    /// save has unlocked (the interface has no public unlock call) - the checks adapt to that set.
    /// </summary>
    public sealed class AdvisorApplyScenario : IScenario
    {
        private const string TemplateId = "OneHandedSword";
        private const int SetupSkill = 250;
        private const int WaitTicks = 180;
        private const int CleanupLoopCap = 5;

        // Every click improves the design, so a few searches settle it.
        private const int MaxSuggestClicks = 8;

        // The search runs a few milliseconds per tick; more ticks than this means it never ends.
        private const int SearchWaitTicks = 20000;
        internal const string ProgressId = "SmithingSuiteAdvisorProgress";

        // 1 ms per frame stretches the search over many ticks, so progress and cancel can be observed.
        internal const int SlowFrameBudgetMs = 1;

        public string Id => "smithing.advisor-apply";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            Hero hero = Hero.MainHero;
            ICraftingCampaignBehavior behavior = Campaign.Current.GetCampaignBehavior<ICraftingCampaignBehavior>();
            ctx.Check("setup.behavior", behavior != null, "ICraftingCampaignBehavior registered", behavior != null ? "ok" : "null");
            CraftingTemplate template = MBObjectManager.Instance.GetObject<CraftingTemplate>(TemplateId);
            ctx.Check("setup.template", template != null, "craftingtemplate " + TemplateId + " exists", template != null ? "ok" : "not found");
            if (behavior == null || template == null)
            {
                yield break;
            }

            int skillBefore = hero.GetSkillValue(DefaultSkills.Crafting);
            var unlockedParts = new List<KeyValuePair<CraftingTemplate, CraftingPiece>>();
            var createdLists = new HashSet<CraftingTemplate>();
            // SetInitialSkillLevel resets the skill XP to the threshold of the level (decompiled:
            // SetSkillXp(GetXpRequiredForSkillLevel), then InitializeSkillXp), which would drop the
            // hero's progress inside the level - so the XP is saved and written back afterwards.
            float skillXpBefore = hero.HeroDeveloper.GetSkillXp(DefaultSkills.Crafting);
            Hero activeBefore = behavior.GetActiveCraftingHero();
            // Proof log: only what this scenario writes counts (CheckProofLog at the end).
            ModLogTail logTail = ModLogTail.Begin();
            int clickStart = CraftingEntry.Clicks.Count;
            SmithingSuiteMcmSettings settings = SmithingSuiteMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "SmithingSuiteMcmSettings.Instance != null", settings != null ? "ok" : "null");
            if (settings == null)
            {
                yield break;
            }

            int frameBudgetBefore = SmithingSuiteConfig.AdvisorFrameBudgetMs;
            float footReachBefore = SmithingSuite.Advisor.ScoreWeights.OnFootReachWeight;
            float mountedReachBefore = SmithingSuite.Advisor.ScoreWeights.MountedReachWeight;
            // The result cache outlives the process. A weight no earlier run used makes the first search a real one.
            float nonce = (DateTime.UtcNow.Ticks % 9973 + 1) / 1000000f;
            SmithingSuite.Advisor.ScoreWeights.OnFootReachWeight = footReachBefore + nonce;
            SmithingSuite.Advisor.ScoreWeights.MountedReachWeight = mountedReachBefore + nonce;
            SmithingSuiteConfig.AdvisorFrameBudgetMs = SlowFrameBudgetMs;
            SmithingSuiteMcmSettings.Apply();
            try
            {
                // The crafting view model reads the current settlement's crafting orders, so vanilla
                // only opens this screen inside a town.
                Settlement town = TownFixture.FindTown(TownFixture.IsAtPeaceWithPlayer);
                if (town == null)
                {
                    throw new InvalidOperationException("no town that is not besieged, has no map event and is not at war with the player");
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                ctx.Check("setup.town", Settlement.CurrentSettlement == town, "main party is inside " + town.StringId,
                    Settlement.CurrentSettlement?.StringId ?? "no current settlement");

                hero.HeroDeveloper.SetInitialSkillLevel(DefaultSkills.Crafting, SetupSkill);
                behavior.SetActiveCraftingHero(hero);
                ctx.Check("setup.skill", hero.GetSkillValue(DefaultSkills.Crafting) == SetupSkill, "main hero crafting skill " + SetupSkill,
                    hero.GetSkillValue(DefaultSkills.Crafting).ToString());

                CraftingHelper.OpenCrafting(template);
                CraftingVM craftingVm = null;
                WeaponDesignAdvisorMixin mixin = null;
                for (int tick = 0; tick < WaitTicks && mixin == null; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                    craftingVm = DataSource(ScreenManager.TopScreen);
                    mixin = craftingVm == null ? null : ViewModelMixins.Get<WeaponDesignAdvisorMixin>(craftingVm.WeaponDesign);
                    if (mixin != null && mixin.LastScore == null)
                    {
                        mixin = null; // advisor data not scored yet
                    }
                }

                bool up = mixin != null;
                ctx.Check("screen.mixin", up, "crafting screen on top with the advisor mixin attached and scored",
                    up ? "ok" : "not ready after " + WaitTicks + " ticks, top screen: " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
                if (!up)
                {
                    yield break;
                }

                WeaponDesignVM design = craftingVm.WeaponDesign;
                var state = Game.Current.GameStateManager.ActiveState as CraftingState;
                Crafting crafting = state?.CraftingLogic;
                ctx.Check("screen.state", crafting != null, "active game state is CraftingState with a Crafting logic", crafting != null ? "ok" : "null");
                ctx.Check("screen.smith", craftingVm.CurrentCraftingHero != null && craftingVm.CurrentCraftingHero.Hero == hero
                    && design.CurrentHeroCraftingSkill == SetupSkill, "main hero is the selected smith with skill " + SetupSkill,
                    "hero " + craftingVm.CurrentCraftingHero?.Hero?.Name + ", skill " + design.CurrentHeroCraftingSkill);
                if (crafting == null)
                {
                    yield break;
                }

                Widget root = FindRoot(ScreenManager.TopScreen);
                ctx.Check("advisor.layer", root != null, "Gauntlet layer of the crafting screen found", root != null ? "ok" : "none");
                if (root == null)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(3);
                Widget plate = root.FindChild(GeometryChecks.AdvisorPlateId, true);
                Widget wrapper = root.FindChild(GeometryChecks.AdvisorSuggestWrapperId, true);
                Widget suggestButton = root.FindChild(GeometryChecks.AdvisorSuggestId, true);
                Widget contextButton = root.FindChild(GeometryChecks.AdvisorContextId, true);
                bool present = plate != null && plate.IsRecursivelyVisible() && wrapper != null && suggestButton != null && contextButton != null;
                ctx.Check("advisor.present", present, "the advisor plate is visible and has both buttons",
                    "plate " + (plate == null ? "missing" : plate.IsRecursivelyVisible().ToString()) + ", wrapper " + (wrapper != null)
                        + ", suggest " + (suggestButton != null) + ", context " + (contextButton != null));
                if (!present)
                {
                    yield break;
                }

                ctx.Check("advisor.enabled-before-search", suggestButton.IsEnabled && mixin.AdvisorCanSuggest, "Suggest Best is on before any search",
                    "button " + suggestButton.IsEnabled + ", state " + mixin.AdvisorCanSuggest);
                GeometryChecks.CheckInside(ctx, "geometry.advisor-inside", plate);
                GeometryChecks.CheckAdvisorButtons(ctx, "geometry.advisor", root);
                GeometryChecks.CheckHit(ctx, "advisor.suggest-hit", suggestButton);
                GeometryChecks.CheckHit(ctx, "advisor.context-hit", contextButton);

                // The mounted/foot toggle: a real click flips the context, a second one flips it back.
                bool mountedBefore = mixin.AdvisorIsMounted;
                var toggled = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorContextId, true, toggled))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(3);
                bool mountedFlipped = mixin.AdvisorIsMounted != mountedBefore;
                var toggledBack = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorContextId, true, toggledBack))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(3);
                ctx.Check("toggle.click-flips-context", toggled.Clicked && mountedFlipped && toggledBack.Clicked && mixin.AdvisorIsMounted == mountedBefore,
                    "clicking the context button flips the mounted context, a second click restores it",
                    "before " + mountedBefore + ", flipped " + mountedFlipped + ", after " + mixin.AdvisorIsMounted + "; " + toggled.Note + " / " + toggledBack.Note);

                // T-0620: a size-only change (vanilla's slider property) must re-rate the design; the blade stays at
                // +10 so the suggest line's seed has to carry 110 (checked in CheckProofLog).
                string scoreAtDefaultSize = ScoreOf(mixin);
                design.BladeSize = 10;
                yield return ScenarioStep.Ticks(3);
                ctx.Check("size.slider-rerates", ScoreOf(mixin) != scoreAtDefaultSize, "the design's score changes after a blade size change",
                    "before " + scoreAtDefaultSize + " / after " + ScoreOf(mixin));

                // The forge scene and weapon preview appear some time after the screen opens;
                // without this wait the screenshot shows a black background (T-0715).
                yield return ScenarioStep.Ticks(WaitTicks);
                string suggestHint = HintText(mixin.AdvisorSuggestHint);
                string contextHint = HintText(mixin.AdvisorContextHint);
                ctx.Check("hint.name-and-one-text", suggestHint.StartsWith("Suggest Best\n", StringComparison.Ordinal)
                        && IsNameAndText(suggestHint) && IsNameAndText(contextHint),
                    "both advisor hovers are a name and one text line below it, no table of numbers",
                    "suggest '" + suggestHint.Replace("\n", " / ") + "', context '" + contextHint.Replace("\n", " / ") + "'");
                mixin.AdvisorSuggestHint.ExecuteBeginHint();
                yield return ScenarioStep.Ticks(10);
                foreach (ScenarioStep step in ctx.Screenshot("advisor-tooltip"))
                {
                    yield return step;
                }
                mixin.AdvisorSuggestHint.ExecuteEndHint();
                yield return ScenarioStep.Ticks(2);

                // One click starts the search on the real engine; it runs over many ticks and then sets the found design.
                string designBefore = DesignOf(crafting);
                string spentBefore = Spent(hero, behavior);
                string scoreBefore = ScoreOf(mixin);
                Widget progress = root.FindChild(ProgressId, true);
                var started = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorSuggestId, true, started))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(2);
                ctx.Check("search.progress-visible", started.Clicked && mixin.AdvisorIsSearching && progress != null && progress.IsRecursivelyVisible()
                        && !string.IsNullOrEmpty(mixin.AdvisorProgressLine) && suggestButton.IsEnabled && DesignOf(crafting) == designBefore,
                    "while searching: the progress line is visible, the button stays on and the design is untouched",
                    "searching " + mixin.AdvisorIsSearching + ", progress '" + mixin.AdvisorProgressLine
                        + "', widget " + (progress != null && progress.IsRecursivelyVisible()) + "; " + started.Note);
                foreach (ScenarioStep step in ctx.Screenshot("advisor-searching"))
                {
                    yield return step;
                }

                // A context change cancels the running search; nothing is set.
                bool searchingBeforeToggle = mixin.AdvisorIsSearching;
                foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorContextId, true, new ClickResult()))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(3);
                ctx.Check("search.cancelled-on-context-change", searchingBeforeToggle && !mixin.AdvisorIsSearching && DesignOf(crafting) == designBefore
                        && progress != null && !progress.IsRecursivelyVisible(),
                    "switching the context cancels the search: progress gone, design unchanged",
                    "searching before " + searchingBeforeToggle + ", after " + mixin.AdvisorIsSearching + ", design " + DesignOf(crafting));
                foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorContextId, true, new ClickResult()))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(3);

                // Leaving the forging tab cancels too: a result set there would put the weapon over the smelting screen.
                foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorSuggestId, true, new ClickResult()))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(2);
                bool searchingBeforeSmelting = mixin.AdvisorIsSearching;
                craftingVm.ExecuteSwitchToSmelting();
                yield return ScenarioStep.Ticks(3);
                ctx.Check("search.cancelled-on-tab-switch", searchingBeforeSmelting && !mixin.AdvisorIsSearching && DesignOf(crafting) == designBefore,
                    "switching to smelting cancels the search, the design unchanged",
                    "searching before " + searchingBeforeSmelting + ", after " + mixin.AdvisorIsSearching + ", design " + DesignOf(crafting));
                craftingVm.ExecuteSwitchToCrafting();
                yield return ScenarioStep.Ticks(3);

                // The craft result popup. Only its flag is raised here: a real craft would spend materials.
                foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorSuggestId, true, new ClickResult()))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(2);
                bool searchingBeforeResult = mixin.AdvisorIsSearching;
                design.IsInFinalCraftingStage = true;
                yield return ScenarioStep.Ticks(1);
                design.IsInFinalCraftingStage = false;
                yield return ScenarioStep.Ticks(3);
                ctx.Check("search.cancelled-at-crafting-result", searchingBeforeResult && !mixin.AdvisorIsSearching && DesignOf(crafting) == designBefore,
                    "the final crafting stage cancels the search, the design unchanged",
                    "searching before " + searchingBeforeResult + ", after " + mixin.AdvisorIsSearching + ", design " + DesignOf(crafting));

                // The full search.
                var suggested = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorSuggestId, true, suggested))
                {
                    yield return step;
                }
                var progressLines = new HashSet<string>();
                for (int tick = 0; tick < SearchWaitTicks && mixin.AdvisorIsSearching; tick++)
                {
                    progressLines.Add(mixin.AdvisorProgressLine);
                    yield return ScenarioStep.Ticks(1);
                }
                yield return ScenarioStep.Ticks(3);
                ctx.Check("search.progress-advances", progressLines.Count >= 2, "the progress line changes while searching",
                    string.Join(" | ", progressLines.Take(8)));
                ctx.Check("search.finished", !mixin.AdvisorIsSearching && mixin.LastDecision != null && progress != null && !progress.IsRecursivelyVisible(),
                    "the search ends with a result and the progress lines disappear",
                    "searching " + mixin.AdvisorIsSearching + ", " + Describe(mixin.LastDecision));
                SmithingSuiteConfig.AdvisorFrameBudgetMs = frameBudgetBefore;
                ctx.Check("suggest.click", suggested.Clicked, "Suggest Best found, enabled and clicked", suggested.Note);
                SuggestDecision decision = mixin.LastDecision;
                ctx.Check("suggest.found", decision != null && decision.Outcome == SuggestOutcome.Found && decision.Operations.Count > 0,
                    "Suggest Best found a better design", Describe(decision));
                if (decision == null || decision.Outcome != SuggestOutcome.Found || decision.Operations.Count == 0)
                {
                    yield break;
                }

                string expected = ExpectedDesign(decision);
                string designAfter = DesignOf(crafting);
                // No skill limit by default ("craftable only" is checked in AdvisorDeScenario).
                ctx.Check("suggest.difficulty-reported", decision.Skill == SetupSkill && decision.Difficulty == design.CurrentDifficulty,
                    "the decision carries the smith's skill " + SetupSkill + " and the game's difficulty of the set design",
                    "skill " + decision.Skill + ", difficulty " + decision.Difficulty + ", on screen " + design.CurrentDifficulty);
                ctx.Check("ac15.design-equals-suggestion", designAfter == expected && designAfter != designBefore, "design pieces and scales equal the found design",
                    "before " + designBefore + " / after " + designAfter + " / found " + expected);
                ctx.Check("ac15.sliders-match", SlidersMatch(design, crafting), "the size sliders show the applied scales",
                    "sliders " + design.BladeSize + "/" + design.GuardSize + "/" + design.HandleSize + "/" + design.PommelSize);
                // W4: the values must follow, including a scale-only change.
                ctx.Check("suggest.values-refreshed", ScoreOf(mixin) != scoreBefore, "the score followed the new design",
                    "before " + scoreBefore + " / after " + ScoreOf(mixin));
                string spentAfter = Spent(hero, behavior);
                ctx.Check("ac15.nothing-spent", spentAfter == spentBefore, "gold, materials and smith stamina unchanged",
                    spentAfter == spentBefore ? "identical" : "before " + spentBefore + " / after " + spentAfter);
                // AC15: one vanilla Undo restores the previous design.
                design.ExecuteUndo();
                yield return ScenarioStep.Ticks(3);
                string designUndone = DesignOf(crafting);
                ctx.Check("ac15.one-undo-restores", designUndone == designBefore, "one vanilla Undo restores the design from before the click",
                    "after undo " + designUndone + " / before " + designBefore);
                string spentUndone = Spent(hero, behavior);
                ctx.Check("ac15.undo-spent-nothing", spentUndone == spentBefore, "gold, materials and stamina still unchanged after the Undo",
                    spentUndone == spentBefore ? "identical" : "before " + spentBefore + " / after " + spentUndone);

                // Same parts, skill and weights again: the answer comes from the cache file, without a search.
                var cachedClick = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorSuggestId, true, cachedClick))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(1);
                ctx.Check("cache.same-design-at-once", cachedClick.Clicked && !mixin.AdvisorIsSearching && DesignOf(crafting) == designAfter,
                    "the second click for the same design sets the same result without searching",
                    "searching " + mixin.AdvisorIsSearching + ", design " + DesignOf(crafting) + " / searched " + designAfter);
                yield return ScenarioStep.Ticks(3);

                // Click until nothing better is found: the design stays, the button turns off and still explains itself.
                string settled = DesignOf(crafting);
                for (int click = 0; click < MaxSuggestClicks && suggestButton.IsEnabled; click++)
                {
                    settled = DesignOf(crafting);
                    foreach (ScenarioStep step in Search(root, mixin, new ClickResult()))
                    {
                        yield return step;
                    }
                }

                ctx.Check("suggest.off-when-nothing-better", mixin.LastDecision.Outcome == SuggestOutcome.NothingBetter && !suggestButton.IsEnabled
                        && !mixin.AdvisorCanSuggest && DesignOf(crafting) == settled,
                    "after at most " + MaxSuggestClicks + " clicks nothing better is found: the design stays and the button is off",
                    Describe(mixin.LastDecision) + ", button " + suggestButton.IsEnabled + ", design " + DesignOf(crafting) + " / " + settled);
                GeometryChecks.CheckHit(ctx, "suggest.off-still-hovers", wrapper);

                // Any change of the design turns it on again.
                design.BladeSize = design.BladeSize == 5 ? -5 : 5;
                yield return ScenarioStep.Ticks(3);
                ctx.Check("suggest.on-after-change", suggestButton.IsEnabled && mixin.AdvisorCanSuggest, "a size change turns Suggest Best on again",
                    "button " + suggestButton.IsEnabled);

                // A weapon class change during a running search cancels it; the new class keeps the design vanilla gave it.
                // Another weight: the cache answers for the one above, and a cached answer needs no search.
                SmithingSuite.Advisor.ScoreWeights.OnFootReachWeight = footReachBefore + 2 * nonce;
                SmithingSuite.Advisor.ScoreWeights.MountedReachWeight = mountedReachBefore + 2 * nonce;
                SmithingSuiteConfig.AdvisorFrameBudgetMs = SlowFrameBudgetMs;
                string forgeDesign = DesignOf(crafting);
                foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorSuggestId, true, new ClickResult()))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(1);
                bool searchingBeforeClass = mixin.AdvisorIsSearching;
                design.SelectPrimaryWeaponClass(CraftingTemplate.All.First(t => t.StringId != TemplateId));
                string classFresh = DesignOf(state.CraftingLogic);
                yield return ScenarioStep.Ticks(3);
                ctx.Check("search.cancelled-on-class-change", searchingBeforeClass && !mixin.AdvisorIsSearching
                        && DesignOf(state.CraftingLogic) == classFresh && DesignOf(crafting) == forgeDesign,
                    "a weapon class change cancels the search, neither the new nor the old design is written",
                    "searching before " + searchingBeforeClass + ", after " + mixin.AdvisorIsSearching + ", new " + DesignOf(state.CraftingLogic)
                        + " / " + classFresh + ", old " + DesignOf(crafting) + " / " + forgeDesign);
                SmithingSuiteConfig.AdvisorFrameBudgetMs = frameBudgetBefore;
                design.SelectPrimaryWeaponClass(template);
                yield return ScenarioStep.Ticks(3);

                // K1: a weapon class change makes vanilla build a NEW Crafting object; the click must write
                // into that one, not into the one the advisor saw earlier.
                Crafting oldCrafting = state.CraftingLogic;
                string oldDesign = DesignOf(oldCrafting);
                Crafting newCrafting = null;
                var tried = new List<string>();
                foreach (CraftingTemplate other in CraftingTemplate.All.Where(t => t.StringId != TemplateId).ToList())
                {
                    // A fresh template has only its default parts, so the search finds nothing to improve
                    // (the sword has extra unlocked parts from earlier scenarios). Unlock a few more for
                    // THIS template (undone in the finally block) so Suggest has real alternatives.
                    int unlocked = UnlockExtraParts(behavior, other, unlockedParts, createdLists);
                    design.SelectPrimaryWeaponClass(other);
                    yield return ScenarioStep.Ticks(3);
                    var classSuggested = new ClickResult();
                    foreach (ScenarioStep step in Search(root, mixin, classSuggested))
                    {
                        yield return step;
                    }
                    ctx.Check("class.suggest-click", classSuggested.Clicked, "Suggest Best clicked after the class change", classSuggested.Note);
                    if (mixin.LastDecision.Outcome == SuggestOutcome.Found)
                    {
                        newCrafting = state.CraftingLogic;
                        break;
                    }

                    tried.Add(other.StringId + " (+" + unlocked + " parts): " + Describe(mixin.LastDecision));
                }

                ctx.Check("class.new-crafting", newCrafting != null && !ReferenceEquals(newCrafting, oldCrafting),
                    "switching the weapon class gives a new Crafting object and a better design for it",
                    newCrafting == null ? "no other weapon class had a better design; " + string.Join(" || ", tried)
                        : "same object " + ReferenceEquals(newCrafting, oldCrafting) + ", template " + newCrafting.CurrentCraftingTemplate.StringId);
                if (newCrafting != null)
                {
                    string classExpected = ExpectedDesign(mixin.LastDecision);
                    string classActual = DesignOf(newCrafting);
                    ctx.Check("class.design-equals-suggestion", classActual == classExpected, "after a class change the click sets the design on the NEW Crafting",
                        "new crafting " + classActual + " / found " + classExpected);
                    ctx.Check("class.old-untouched", DesignOf(oldCrafting) == oldDesign, "the stale Crafting object was not written to",
                        "old crafting now " + DesignOf(oldCrafting) + " / before " + oldDesign);
                }

                // The buttons belong to forging; smelting mode hides them, switching back shows them.
                craftingVm.ExecuteSwitchToSmelting();
                yield return ScenarioStep.Ticks(3);
                bool hiddenOutside = !plate.IsVisible;
                craftingVm.ExecuteSwitchToCrafting();
                yield return ScenarioStep.Ticks(3);
                ctx.Check("advisor.hidden-outside-crafting", hiddenOutside && plate.IsVisible,
                    "the advisor buttons are hidden in smelting mode and visible again in crafting mode",
                    "hidden " + hiddenOutside + ", after return " + plate.IsVisible);

                CheckProofLog(ctx, logTail, CraftingEntry.Clicks.Skip(clickStart).ToList());
                craftingVm.ExecuteCancel();
                for (int tick = 0; tick < WaitTicks && !(Game.Current.GameStateManager.ActiveState is MapState); tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                }

                bool onMap = Game.Current.GameStateManager.ActiveState is MapState && DataSource(ScreenManager.TopScreen) == null;
                ctx.Check("close.map-focus", onMap, "MapState active and no crafting screen on top after closing",
                    "state " + Game.Current.GameStateManager.ActiveState?.GetType().Name + ", top " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
                // The town menu lives on the map state, so closing crafting lands back in it.
                ctx.Check("close.town-menu", Settlement.CurrentSettlement == town, "still inside " + town.StringId + " after closing",
                    Settlement.CurrentSettlement?.StringId ?? "no current settlement");

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }

                bool outside = PlayerEncounter.Current == null && MobileParty.MainParty.CurrentSettlement == null;
                ctx.Check("cleanup.left-town", outside, "no encounter and no current settlement after leaving",
                    outside ? "ok" : "still in " + (MobileParty.MainParty.CurrentSettlement?.StringId ?? "encounter"));
            }
            finally
            {
                // Leave no crafting state behind, whatever failed above.
                for (int pops = 0; pops < CleanupLoopCap && Game.Current.GameStateManager.ActiveState is CraftingState; pops++)
                {
                    Game.Current.GameStateManager.PopState();
                }

                InformationManager.HideInquiry();

                TownFixture.LeaveTownNow();
                SmeltScenarioSupport.RestoreStep(ctx, "advisor-settings", () =>
                {
                    SmithingSuiteConfig.AdvisorFrameBudgetMs = frameBudgetBefore;
                    SmithingSuite.Advisor.ScoreWeights.OnFootReachWeight = footReachBefore;
                    SmithingSuite.Advisor.ScoreWeights.MountedReachWeight = mountedReachBefore;
                    SmithingSuiteMcmSettings.Apply();
                });
                SmeltScenarioSupport.RestoreStep(ctx, "unlocked-parts", () => RelockParts(behavior, unlockedParts, createdLists));
                SmeltScenarioSupport.RestoreStep(ctx, "skill", () => RestoreSkill(hero, skillBefore, skillXpBefore));
                SmeltScenarioSupport.RestoreStep(ctx, "active-smith", () => { if (activeBefore != null) { behavior.SetActiveCraftingHero(activeBefore); } });
            }
        }

        // One click and the ticks until its search is over (at once when the answer is cached).
        internal static IEnumerable<ScenarioStep> Search(Widget root, WeaponDesignAdvisorMixin mixin, ClickResult clicked)
        {
            foreach (ScenarioStep step in PressButton(root, GeometryChecks.AdvisorSuggestId, true, clicked))
            {
                yield return step;
            }
            yield return ScenarioStep.Ticks(1);
            for (int tick = 0; tick < SearchWaitTicks && mixin.AdvisorIsSearching; tick++)
            {
                yield return ScenarioStep.Ticks(1);
            }
            yield return ScenarioStep.Ticks(3);
        }

        private const int ExtraPartsPerSlot = 3;

        /// <summary>
        /// Opens up to <see cref="ExtraPartsPerSlot"/> more visible, low-tier parts per slot of the template, the way
        /// vanilla's own "unlock all" cheat does (the private _openedPartsDictionary), without the unlock event
        /// or notification. Every part opened is recorded so <see cref="RelockParts"/> can take it away again.
        /// With <paramref name="only"/>, every part it accepts is opened instead.
        /// </summary>
        internal static int UnlockExtraParts(ICraftingCampaignBehavior behavior, CraftingTemplate template, List<KeyValuePair<CraftingTemplate, CraftingPiece>> record, HashSet<CraftingTemplate> createdLists, Func<CraftingPiece, bool> only = null)
        {
            FieldInfo field = behavior.GetType().GetField("_openedPartsDictionary", BindingFlags.Instance | BindingFlags.NonPublic);
            var opened = field == null ? null : field.GetValue(behavior) as Dictionary<CraftingTemplate, List<CraftingPiece>>;
            if (opened == null)
            {
                throw new InvalidOperationException("CraftingCampaignBehavior._openedPartsDictionary not found: cannot unlock parts for " + template.StringId);
            }

            List<CraftingPiece> list;
            if (!opened.TryGetValue(template, out list))
            {
                list = new List<CraftingPiece>();
                opened[template] = list;
                createdLists.Add(template);
            }

            int added = 0;
            foreach (var group in template.Pieces.Where(p => !p.IsHiddenOnDesigner && (only == null || only(p)) && !behavior.IsOpened(p, template)).GroupBy(p => p.PieceType))
            {
                foreach (CraftingPiece piece in group.OrderBy(p => p.PieceTier).ThenBy(p => p.StringId, StringComparer.Ordinal).Take(only == null ? ExtraPartsPerSlot : int.MaxValue))
                {
                    list.Add(piece);
                    record.Add(new KeyValuePair<CraftingTemplate, CraftingPiece>(template, piece));
                    added++;
                }
            }

            return added;
        }

        internal static void RelockParts(ICraftingCampaignBehavior behavior, List<KeyValuePair<CraftingTemplate, CraftingPiece>> record, HashSet<CraftingTemplate> createdLists)
        {
            FieldInfo field = behavior.GetType().GetField("_openedPartsDictionary", BindingFlags.Instance | BindingFlags.NonPublic);
            var opened = field == null ? null : field.GetValue(behavior) as Dictionary<CraftingTemplate, List<CraftingPiece>>;
            if (opened == null && (record.Count > 0 || createdLists.Count > 0))
            {
                throw new InvalidOperationException("CraftingCampaignBehavior._openedPartsDictionary not found: " + record.Count + " unlocked parts could not be relocked");
            }

            foreach (KeyValuePair<CraftingTemplate, CraftingPiece> entry in record)
            {
                List<CraftingPiece> list;
                if (opened.TryGetValue(entry.Key, out list))
                {
                    list.Remove(entry.Value);
                }
            }

            // Lists this scenario created are removed again once empty, so the save state is exact.
            foreach (CraftingTemplate template in createdLists)
            {
                List<CraftingPiece> list;
                if (opened.TryGetValue(template, out list) && list.Count == 0)
                {
                    opened.Remove(template);
                }
            }

            record.Clear();
            createdLists.Clear();
        }

        /// <summary>Back to the saved level AND the saved XP inside it (SetSkillXp is internal, so reflection).</summary>
        internal static void RestoreSkill(Hero hero, int level, float xp)
        {
            hero.HeroDeveloper.SetInitialSkillLevel(DefaultSkills.Crafting, level);
            MethodInfo setXp = typeof(HeroDeveloper).GetMethod("SetSkillXp", BindingFlags.Instance | BindingFlags.NonPublic);
            if (setXp == null)
            {
                throw new InvalidOperationException("HeroDeveloper.SetSkillXp not found: skill XP could not be restored");
            }

            setXp.Invoke(hero.HeroDeveloper, new object[] { DefaultSkills.Crafting, xp });
        }

        private static string ScoreOf(WeaponDesignAdvisorMixin mixin)
        {
            WeaponScore score = mixin.LastScore;
            return score == null ? "no score" : "combat " + score.CombatTotal.ToString("0.000") + ", sale " + score.SaleValue.ToString("0.000");
        }

        /// <summary>The text a hover would show (the hint keeps its delegate private).</summary>
        internal static string HintText(BasicTooltipViewModel hint)
        {
            FieldInfo field = typeof(BasicTooltipViewModel).GetField("_hintProperty", BindingFlags.Instance | BindingFlags.NonPublic);
            var text = field == null ? null : field.GetValue(hint) as Func<string>;
            if (text == null)
            {
                throw new InvalidOperationException("BasicTooltipViewModel._hintProperty not found or empty");
            }

            return text();
        }

        /// <summary>A name, a line break and one non-empty text without further breaks.</summary>
        internal static bool IsNameAndText(string hint)
        {
            string[] lines = (hint ?? string.Empty).Split('\n');
            return lines.Length == 2 && lines[0].Length > 0 && lines[1].Length > 0;
        }

        internal static string Describe(SuggestDecision decision)
        {
            return decision == null ? "no decision" : decision.Outcome + ", " + decision.Operations.Count + " operations";
        }

        // The screen keeps its VM private (production code is not edited for the test).
        internal static CraftingVM DataSource(ScreenBase screen)
        {
            if (screen == null || screen.GetType().Name != "GauntletCraftingScreen")
            {
                return null;
            }

            FieldInfo field = screen.GetType().GetField("_dataSource", BindingFlags.Instance | BindingFlags.NonPublic);
            return field == null ? null : field.GetValue(screen) as CraftingVM;
        }

        private static readonly string[] ProofButtonIds = { GeometryChecks.AdvisorSuggestId, GeometryChecks.AdvisorContextId };

        // Proof log (SPEC-SLICE11 AC3): every real click left an ADVISOR line with its button id, and the suggest and
        // apply lines carry their result. The advisor has no Undo of its own (vanilla's Undo is called directly), so no line.
        private static void CheckProofLog(IScenarioContext ctx, ModLogTail tail, List<string> clicks)
        {
            List<ProofLine> all = tail.ProofLines();
            List<ProofLine> advisor = all.Where(l => l.Tag == "ADVISOR").ToList();
            string summary;
            string diff = ModLogTail.ClickDiff(all, "ADVISOR", clicks, ProofButtonIds, out summary);
            ctx.Check("proof.advisor-click-lines", diff == null && summary != "no click of the known buttons",
                "every real click of an advisor button has an ADVISOR line with button=<widget id>", diff ?? summary);

            List<ProofLine> suggests = advisor.Where(l => l.Has("action", "suggest")).ToList();
            ProofLine found = suggests.FirstOrDefault(l => l.Has("outcome", "Found"));
            float score;
            int evals;
            bool numbers = found != null && float.TryParse(found.Field("score"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out score)
                && int.TryParse(found.Field("evals"), out evals) && evals > 0 && found.Field("source") == "search";
            ctx.Check("proof.advisor-suggest", numbers, "ADVISOR action=suggest outcome=Found with score, evals > 0 and source=search",
                found == null ? "no outcome=Found line (" + suggests.Count + " suggest lines)" : found.Raw);
            List<ProofLine> searches = advisor.Where(l => l.Has("action", "search")).ToList();
            ProofLine start = searches.FirstOrDefault(l => l.Has("result", "start"));
            long combinations;
            ctx.Check("proof.search-start", start != null && long.TryParse(start.Field("combinations"), out combinations) && combinations > 0
                    && !string.IsNullOrEmpty(start.Field("method")) && !string.IsNullOrEmpty(start.Field("cache")),
                "ADVISOR action=search result=start with method, combinations > 0 and why it was not cached",
                start == null ? "no such line" : start.Raw);
            ProofLine finished = searches.FirstOrDefault(l => l.Has("result", "finished"));
            int evaluated;
            int frames;
            ctx.Check("proof.search-finished", finished != null && int.TryParse(finished.Field("evaluated"), out evaluated) && evaluated > 0
                    && int.TryParse(finished.Field("frames"), out frames) && frames > 1 && !string.IsNullOrEmpty(finished.Field("ms")),
                "ADVISOR action=search result=finished with evaluated > 0, ms and more than one frame",
                finished == null ? "no such line" : finished.Raw);
            ProofLine hit = searches.FirstOrDefault(l => l.Has("result", "cache_hit"));
            ctx.Check("proof.search-cache-hit", hit != null && suggests.Any(l => l.Has("source", "cache")),
                "ADVISOR action=search result=cache_hit and a suggest line with source=cache", hit == null ? "no such line" : hit.Raw);
            List<ProofLine> cancels = searches.Where(l => l.Has("result", "cancelled")).ToList();
            string missing = string.Join(",", new[] { "context_changed", "left_forge", "crafting_result", "template_changed" }
                .Where(reason => !cancels.Any(l => l.Has("reason", reason))));
            ctx.Check("proof.search-cancelled", missing.Length == 0,
                "ADVISOR action=search result=cancelled for context_changed, left_forge, crafting_result and template_changed",
                missing.Length == 0 ? cancels.Count + " cancel lines" : "missing " + missing);
            ProofLine settled = suggests.FirstOrDefault(l => l.Has("outcome", "NothingBetter"));
            ctx.Check("proof.advisor-nothing-better", settled != null, "ADVISOR action=suggest outcome=NothingBetter for the settled design",
                settled == null ? "no such line" : settled.Raw);

            ProofLine rated = advisor.FirstOrDefault(l => l.Has("action", "rate") && (l.Field("blade") ?? string.Empty).EndsWith("@110", StringComparison.Ordinal));
            ctx.Check("proof.advisor-rate-size", rated != null, "ADVISOR action=rate with the blade at @110 after the size change",
                rated == null ? "no such line" : rated.Raw);
            ctx.Check("proof.advisor-seed-size", found != null && (found.Field("seed") ?? string.Empty).Contains("@110"),
                "the suggest line's seed carries the changed size @110", found == null ? "no suggest line" : found.Raw);

            ProofLine applied = advisor.FirstOrDefault(l => l.Has("action", "apply") && l.Has("result", "ok"));
            int pieces;
            bool piecesOk = applied != null && int.TryParse(applied.Field("pieces"), out pieces) && pieces > 0 && !string.IsNullOrEmpty(applied.Field("design"));
            int failed = advisor.Count(l => l.Has("action", "apply") && l.Has("result", "failed"));
            ctx.Check("proof.advisor-apply", piecesOk && failed == 0, "ADVISOR action=apply result=ok pieces>0 with the design and no result=failed line",
                (applied == null ? "no ok line" : applied.Raw) + "; failed lines " + failed);

            List<ProofLine> contexts = advisor.Where(l => l.Has("action", "context")).ToList();
            ctx.Check("proof.advisor-context", contexts.Count >= 2 && contexts[0].Field("context") != contexts[1].Field("context"),
                "the two context toggles logged two different contexts (mounted / on-foot)", string.Join(" | ", contexts.Select(l => l.Raw)));
        }

        // The shared helper (CraftingEntry.Press): bounded wait, then a real click.
        internal static IEnumerable<ScenarioStep> PressButton(Widget root, string id, bool requireEnabled, ClickResult result)
        {
            return CraftingEntry.Press(root, id, requireEnabled, result);
        }

        internal static Widget FindRoot(ScreenBase screen)
        {
            for (int i = 0; screen != null && i < screen.Layers.Count; i++)
            {
                GauntletLayer layer = screen.Layers[i] as GauntletLayer;
                if (layer != null && layer.UIContext != null && layer.UIContext.Root != null)
                {
                    return layer.UIContext.Root;
                }
            }

            return null;
        }

        /// <summary>The engine's live design as "slot:id@scale" per valid piece.</summary>
        private static string DesignOf(Crafting crafting)
        {
            var parts = new List<string>();
            for (int i = 0; i < crafting.SelectedPieces.Length; i++)
            {
                WeaponDesignElement element = crafting.SelectedPieces[i];
                if (element != null && element.IsValid)
                {
                    parts.Add(i + ":" + element.CraftingPiece.StringId + "@" + element.ScalePercentage);
                }
            }

            return string.Join(" ", parts);
        }

        /// <summary>The found design in the same format.</summary>
        private static string ExpectedDesign(SuggestDecision decision)
        {
            return string.Join(" ", decision.Operations.Select(o => o.PieceType + ":" + o.PieceId + "@" + o.ScalePercentage));
        }

        private static bool SlidersMatch(WeaponDesignVM design, Crafting crafting)
        {
            int[] sliders = { design.BladeSize, design.GuardSize, design.HandleSize, design.PommelSize };
            for (int i = 0; i < 4; i++)
            {
                WeaponDesignElement element = crafting.SelectedPieces[i];
                if (element != null && element.IsValid && sliders[i] != element.ScalePercentage - 100)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Gold, every party item stack and every smith's crafting stamina: what a Craft would spend.</summary>
        private static string Spent(Hero hero, ICraftingCampaignBehavior behavior)
        {
            var stacks = new List<string>();
            var roster = TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.ItemRoster;
            for (int i = 0; i < roster.Count; i++)
            {
                stacks.Add(roster[i].EquipmentElement.Item?.StringId + "=" + roster[i].Amount);
            }

            stacks.Sort(StringComparer.Ordinal);
            var stamina = SmeltScenarioSupport.GetSmiths().Select(h => h.StringId + ":" + behavior.GetHeroCraftingStamina(h)).OrderBy(x => x, StringComparer.Ordinal);
            return "gold " + hero.Gold + " items{" + string.Join(",", stacks) + "} stamina{" + string.Join(",", stamina) + "}";
        }
    }
}
