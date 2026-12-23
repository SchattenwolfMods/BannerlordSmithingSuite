using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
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
    /// SM-7 (SPEC-SLICE8-UI.md AC14, AC15, gate G0): opens the vanilla crafting screen the way the
    /// game does (<c>CraftingHelper.OpenCrafting</c>), waits for the advisor mixin, opens the advisor
    /// popup by clicking the trigger button (real widget click, T-0627), checks it shows real piece names and
    /// "difficulty D / skill S", screenshots it (G0), then clicks Apply and checks the design equals the suggestion and nothing was spent, screenshots that, and
    /// finally that ONE vanilla Undo brings the previous design back. Setup: the main hero as the
    /// smith with crafting skill 250 (restored afterwards), the sword template with whatever pieces the
    /// save has unlocked (the interface has no public unlock call) - the checks adapt to that set.
    /// </summary>
    public sealed class AdvisorApplyScenario : IScenario
    {
        private const string TemplateId = "OneHandedSword";
        private const int SetupSkill = 250;
        private const int WaitTicks = 180;
        private const int CleanupLoopCap = 5;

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
            // Proof log: only what this scenario writes counts (CheckProofLog after the popup closed).
            ModLogTail logTail = ModLogTail.Begin();
            int clickStart = CraftingEntry.Clicks.Count;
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
                    if (mixin != null && mixin.AdvisorAxes.Count == 0)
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
                ctx.Check("popup.layer", root != null, "Gauntlet layer of the crafting screen found", root != null ? "ok" : "none");
                if (root == null)
                {
                    yield break;
                }

                // Open the popup by clicking the trigger button (real widget click, never the VM method).
                var opened = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, "SmithingSuiteAdvisorButton", true, opened))
                {
                    yield return step;
                }
                for (int tick = 0; tick < WaitTicks && !mixin.AdvisorIsPopupOpen; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                }

                yield return ScenarioStep.Ticks(3);
                ctx.Check("popup.trigger-click", opened.Clicked, "trigger button SmithingSuiteAdvisorButton found visible and clicked", opened.Note);
                Widget popup = root.FindChild("SmithingSuiteAdvisorPopup", true);
                Widget applyButton = root.FindChild("AdvisorApplyButton", true);
                ctx.Check("popup.present", mixin.AdvisorIsPopupOpen && popup != null && popup.IsVisible,
                    "popup widget exists and is visible after clicking the trigger button",
                    "open " + mixin.AdvisorIsPopupOpen + ", widget " + (popup == null ? "missing" : popup.IsVisible.ToString()));
                ctx.Check("popup.apply-disabled-without-suggestion", applyButton != null && !applyButton.IsEnabled && mixin.ApplyState == ApplyAvailability.NoSuggestion,
                    "Apply button exists and is disabled before any suggestion",
                    "button " + (applyButton == null ? "missing" : applyButton.IsEnabled.ToString()) + ", state " + mixin.ApplyState);

                // The mounted/foot toggle: a real click flips the context, a second one flips it back.
                bool mountedBefore = mixin.AdvisorIsMounted;
                var toggled = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, "AdvisorContextButton", true, toggled))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(3);
                bool mountedFlipped = mixin.AdvisorIsMounted != mountedBefore;
                var toggledBack = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, "AdvisorContextButton", true, toggledBack))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(3);
                ctx.Check("toggle.click-flips-context", toggled.Clicked && mountedFlipped && toggledBack.Clicked && mixin.AdvisorIsMounted == mountedBefore,
                    "clicking AdvisorContextButton flips the mounted context, a second click restores it",
                    "before " + mountedBefore + ", flipped " + mountedFlipped + ", after " + mixin.AdvisorIsMounted + "; " + toggled.Note + " / " + toggledBack.Note);

                // T-0620: a size-only change (vanilla's slider property) must re-rate the design; the blade stays at
                // +10 so the suggest line's seed has to carry 110 (checked in CheckProofLog).
                string axesAtDefaultSize = AxesOf(mixin);
                design.BladeSize = 10;
                yield return ScenarioStep.Ticks(3);
                ctx.Check("size.slider-rerates", AxesOf(mixin) != axesAtDefaultSize, "advisor axis values change after a blade size change",
                    "before " + axesAtDefaultSize + " / after " + AxesOf(mixin));

                // The suggestion: runs the optimizer on the real engine, may take a moment.
                var suggested = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, "AdvisorSuggestButton", true, suggested))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(3);
                ctx.Check("suggest.click", suggested.Clicked, "AdvisorSuggestButton found, enabled and clicked", suggested.Note);
                for (int tick = 0; tick < WaitTicks && mixin.AdvisorIsBusy; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                }

                DesignCandidate suggestion = mixin.LastSuggestion;
                ctx.Check("suggest.legal", suggestion != null && suggestion.Pieces.Count > 0, "Suggest Best produced a legal suggestion",
                    suggestion == null ? "none: " + mixin.AdvisorExplanationText : suggestion.Pieces.Count + " pieces");
                if (suggestion == null || suggestion.Pieces.Count == 0)
                {
                    yield break;
                }

                // AC14: real names and "difficulty D / skill S".
                string text = mixin.AdvisorExplanationText + " " + mixin.AdvisorDetailText;
                Match m = Regex.Match(text, @"difficulty (\d+) / skill (\d+)");
                ctx.Check("ac14.difficulty-skill", m.Success && int.Parse(m.Groups[2].Value) == SetupSkill && int.Parse(m.Groups[1].Value) <= SetupSkill,
                    "text has 'difficulty D / skill " + SetupSkill + "' with D <= skill", m.Success ? m.Value : "no match in: " + text);
                var namesMissing = new List<string>();
                var namesAreIds = new List<string>();
                foreach (DesignPiece piece in suggestion.Pieces)
                {
                    string name = NameOf(design, piece);
                    if (string.IsNullOrWhiteSpace(name) || !text.Contains(name))
                    {
                        namesMissing.Add(piece.PieceId + " (" + name + ")");
                    }

                    if (name == piece.PieceId)
                    {
                        namesAreIds.Add(piece.PieceId);
                    }
                }

                ctx.Check("ac14.piece-names", namesMissing.Count == 0, "suggestion text contains the player-facing name of every piece",
                    namesMissing.Count == 0 ? "ok" : "missing: " + string.Join(", ", namesMissing));
                ctx.Check("ac14.names-not-ids", namesAreIds.Count == 0, "no piece is shown by its raw id",
                    namesAreIds.Count == 0 ? "ok" : "ids shown: " + string.Join(", ", namesAreIds));

                // The current design must differ from the suggestion, else Apply proves nothing: nudge
                // the blade size with vanilla's own slider property (this also leaves the design
                // unrecorded in vanilla's history - the case Apply's Undo guard exists for).
                if (mixin.ApplyState == ApplyAvailability.AlreadyCurrent)
                {
                    DesignPiece blade = suggestion.Pieces.FirstOrDefault(p => p.PieceType == 0);
                    design.BladeSize = blade != null && blade.ScalePercentage >= 105 ? -10 : 10;
                    yield return ScenarioStep.Ticks(2);

                    // The nudge discards the suggestion (the panel is non-modal): ask again for the new design.
                    foreach (ScenarioStep step in PressButton(root, "AdvisorSuggestButton", true, new ClickResult()))
                    {
                        yield return step;
                    }
                    for (int tick = 0; tick < WaitTicks && (tick < 3 || mixin.AdvisorIsBusy); tick++)
                    {
                        yield return ScenarioStep.Ticks(1);
                    }
                    ctx.Check("apply.suggest-again-after-nudge", mixin.LastSuggestion != null, "the second Suggest after the nudge produced a suggestion",
                        mixin.LastSuggestion == null ? "none: " + mixin.AdvisorExplanationText : "ok");
                    suggestion = mixin.LastSuggestion ?? suggestion;
                }

                ctx.Check("apply.available", mixin.ApplyState == ApplyAvailability.Available && applyButton != null && applyButton.IsEnabled,
                    "Apply is available and the button enabled while the design differs from the suggestion",
                    "state " + mixin.ApplyState + ", button " + (applyButton == null ? "missing" : applyButton.IsEnabled.ToString()));
                // Layout, not just data: every action button must lie inside the popup's content frame
                // (a StretchToParent child inside a CoverChildren row once pushed them below it).
                Widget frame = root.FindChild("AdvisorPopupContent", true);
                var misplaced = new List<string>();
                if (frame == null)
                {
                    misplaced.Add("frame AdvisorPopupContent missing");
                }
                else
                {
                    foreach (string buttonId in new[] { "AdvisorSuggestButton", "AdvisorContextButton", "AdvisorApplyButton" })
                    {
                        Widget button = root.FindChild(buttonId, true);
                        if (button == null)
                        {
                            misplaced.Add(buttonId + " missing");
                        }
                        else if (button.GlobalPosition.X < frame.GlobalPosition.X
                            || button.GlobalPosition.Y < frame.GlobalPosition.Y
                            || button.GlobalPosition.X + button.Size.X > frame.GlobalPosition.X + frame.Size.X + 1f
                            || button.GlobalPosition.Y + button.Size.Y > frame.GlobalPosition.Y + frame.Size.Y + 1f)
                        {
                            misplaced.Add(buttonId + " at y " + (int)button.GlobalPosition.Y + ".." + (int)(button.GlobalPosition.Y + button.Size.Y)
                                + " vs frame y " + (int)frame.GlobalPosition.Y + ".." + (int)(frame.GlobalPosition.Y + frame.Size.Y));
                        }
                    }
                }

                // Footer Close (UI principle 2): inside the frame and clear of every action button.
                Widget footerClose = root.FindChild("AdvisorFooterCloseButton", true);
                var footerProblems = new List<string>();
                if (footerClose == null || frame == null)
                {
                    footerProblems.Add("AdvisorFooterCloseButton or frame missing");
                }
                else
                {
                    float fTop = footerClose.GlobalPosition.Y;
                    float fBottom = fTop + footerClose.Size.Y;
                    if (fTop < frame.GlobalPosition.Y || fBottom > frame.GlobalPosition.Y + frame.Size.Y + 1f)
                    {
                        footerProblems.Add("outside frame: y " + (int)fTop + ".." + (int)fBottom);
                    }

                    foreach (string buttonId in new[] { "AdvisorSuggestButton", "AdvisorContextButton", "AdvisorApplyButton" })
                    {
                        Widget other = root.FindChild(buttonId, true);
                        if (other != null && other.GlobalPosition.Y + other.Size.Y > fTop)
                        {
                            footerProblems.Add(buttonId + " bottom " + (int)(other.GlobalPosition.Y + other.Size.Y) + " > footer top " + (int)fTop);
                        }
                    }
                }

                ctx.Check("popup.footer-close-layout", footerProblems.Count == 0,
                    "AdvisorFooterCloseButton lies inside the frame below Suggest, Context and Apply",
                    footerProblems.Count == 0 ? "ok" : string.Join("; ", footerProblems));
                bool valueTextsClean = mixin.AdvisorAxes.Count > 0 && mixin.AdvisorAxes.All(a => !string.IsNullOrEmpty(a.ValueText)
                    && !a.ValueText.EndsWith(".0", StringComparison.Ordinal) && !a.ValueText.EndsWith(",0", StringComparison.Ordinal));
                ctx.Check("popup.value-text-no-trailing-zero", valueTextsClean, "axis value texts are non-empty and carry no trailing .0",
                    AxesOf(mixin));
                // The sale-value row carries the localized unit ("gold" / "Gold"), derived from the same string the popup uses.
                // WeaponScorer lists SaleValue as the last axis.
                var unitText = new TaleWorlds.Localization.TextObject("{=SmithingSuite_Advisor_GoldAmount}{GOLD} gold", null);
                unitText.SetTextVariable("GOLD", "0");
                string saleUnit = unitText.ToString().Substring(1);
                AdvisorAxisItemVM saleRow = mixin.AdvisorAxes.LastOrDefault();
                ctx.Check("popup.sale-value-unit", saleRow != null && saleUnit.Trim().Length > 0 && saleRow.ValueText.EndsWith(saleUnit, StringComparison.Ordinal),
                    "the last (sale-value) row text ends with the localized gold unit '" + saleUnit.Trim() + "'",
                    saleRow == null ? "no axis rows" : "text '" + saleRow.ValueText + "'");
                ctx.Check("popup.buttons-inside-frame", misplaced.Count == 0,
                    "Suggest, Context and Apply buttons lie inside the popup content frame",
                    misplaced.Count == 0 ? "ok" : string.Join("; ", misplaced));
                GeometryChecks.CheckInside(ctx, "geometry.advisor-popup-inside", root.FindChild("AdvisorPopupContainer", true));
                GeometryChecks.CheckAdvisorClearOfNative(ctx, "geometry.advisor-clear-of-native", root);
                // The forge scene and weapon preview behind the popup appear some time after the screen opens;
                // without this wait the screenshot shows a black background (T-0715).
                yield return ScenarioStep.Ticks(WaitTicks);
                foreach (ScenarioStep step in ctx.Screenshot("advisor-popup"))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(2);
                GeometryChecks.CheckAdvisorTextInSlot(ctx, "geometry.advisor-text", root);
                string suggestedText = mixin.AdvisorExplanationText;
                string suggestedDetail = mixin.AdvisorDetailText;

                // AC15: Apply.
                string designBefore = DesignOf(crafting);
                string spentBefore = Spent(hero, behavior);
                string expected = ExpectedDesign(suggestion);
                ctx.Check("apply.before-differs", designBefore != expected, "design before Apply differs from the suggestion",
                    designBefore == expected ? "identical: " + designBefore : "before " + designBefore + " / suggestion " + expected);

                string axesBefore = AxesOf(mixin);
                var applied = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, "AdvisorApplyButton", true, applied))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(3);
                ctx.Check("apply.click", applied.Clicked, "Apply button AdvisorApplyButton found, enabled and clicked", applied.Note);
                string designAfter = DesignOf(crafting);
                string axesAfter = AxesOf(mixin);
                // W4: the axes must follow Apply, including a scale-only change.
                ctx.Check("apply.axes-refreshed", axesAfter != axesBefore, "advisor axis values changed after Apply",
                    axesAfter == axesBefore ? "unchanged: " + axesAfter : "before " + axesBefore + " / after " + axesAfter);
                ctx.Check("ac15.design-equals-suggestion", designAfter == expected, "design pieces and scales equal the suggestion",
                    "after " + designAfter + " / suggestion " + expected);
                ctx.Check("ac15.sliders-match", SlidersMatch(design, crafting), "the size sliders show the applied scales",
                    "sliders " + design.BladeSize + "/" + design.GuardSize + "/" + design.HandleSize + "/" + design.PommelSize);
                string spentAfter = Spent(hero, behavior);
                ctx.Check("ac15.nothing-spent", spentAfter == spentBefore, "gold, materials and smith stamina unchanged by Apply",
                    spentAfter == spentBefore ? "identical" : "before " + spentBefore + " / after " + spentAfter);
                ctx.Check("ac15.apply-disabled-after", mixin.ApplyState == ApplyAvailability.AlreadyCurrent && applyButton != null && !applyButton.IsEnabled,
                    "Apply is disabled (design equals suggestion) after applying",
                    "state " + mixin.ApplyState + ", button " + (applyButton == null ? "missing" : applyButton.IsEnabled.ToString()));
                foreach (ScenarioStep step in ctx.Screenshot("advisor-applied"))
                {
                    yield return step;
                }

                // AC15: one vanilla Undo restores the previous design.
                design.ExecuteUndo();
                yield return ScenarioStep.Ticks(3);
                string designUndone = DesignOf(crafting);
                ctx.Check("ac15.one-undo-restores", designUndone == designBefore, "one vanilla Undo restores the design from before Apply",
                    "after undo " + designUndone + " / before " + designBefore);
                ctx.Check("ac15.apply-available-again", mixin.ApplyState == ApplyAvailability.Available, "Apply is available again after the Undo",
                    mixin.ApplyState.ToString());
                ctx.Check("ac15.suggestion-text-restored", mixin.AdvisorExplanationText == suggestedText && mixin.AdvisorDetailText == suggestedDetail,
                    "after the Undo the suggestion and its detail line are shown again",
                    "'" + mixin.AdvisorExplanationText + "' / '" + mixin.AdvisorDetailText + "' vs '" + suggestedText + "' / '" + suggestedDetail + "'");
                string spentUndone = Spent(hero, behavior);
                ctx.Check("ac15.undo-spent-nothing", spentUndone == spentBefore, "gold, materials and stamina still unchanged after the Undo",
                    spentUndone == spentBefore ? "identical" : "before " + spentBefore + " / after " + spentUndone);

                // Apply, Apply, Undo: the second Apply is a no-op (AlreadyCurrent) and ONE Undo
                // still restores the design from before the first Apply.
                var appliedFirst = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, "AdvisorApplyButton", true, appliedFirst))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(3);
                ctx.Check("apply.twice-first-click", appliedFirst.Clicked, "the first Apply click went through", appliedFirst.Note);
                string designFirst = DesignOf(crafting);
                Widget applyAfterFirst = root.FindChild("AdvisorApplyButton", true);
                ctx.Check("apply.twice-button-disabled", applyAfterFirst != null && !applyAfterFirst.IsEnabled,
                    "AdvisorApplyButton is disabled after the first Apply (the design equals the suggestion)",
                    applyAfterFirst == null ? "missing" : applyAfterFirst.IsEnabled.ToString());

                // A disabled button is not clickable: the press is recorded as such, nothing is asserted on its result.
                var appliedSecond = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, "AdvisorApplyButton", false, appliedSecond))
                {
                    yield return step;
                }
                ctx.Log("second Apply press while disabled (not clickable): " + appliedSecond.Note);

                // The VM guard (Apply while AlreadyCurrent is a no-op), exercised once by a direct call: the button cannot reach it.
                mixin.ExecuteApplySuggestion();
                yield return ScenarioStep.Ticks(3);
                string designSecond = DesignOf(crafting);
                ctx.Check("apply.twice-second-is-noop", designFirst == expected && designSecond == designFirst && mixin.ApplyState == ApplyAvailability.AlreadyCurrent,
                    "first Apply sets the suggestion, the second (VM guard, button disabled, direct call) changes nothing and the state is AlreadyCurrent",
                    "first " + designFirst + " / second " + designSecond + " / state " + mixin.ApplyState);
                design.ExecuteUndo();
                yield return ScenarioStep.Ticks(3);
                string designTwiceUndone = DesignOf(crafting);
                ctx.Check("apply.twice-one-undo-restores", designTwiceUndone == designBefore, "one Undo after Apply, Apply restores the design from before the first Apply",
                    "after undo " + designTwiceUndone + " / before " + designBefore);

                // K1: a weapon class change makes vanilla build a NEW Crafting object; Apply must write
                // into that one, not into the one the advisor saw earlier.
                Crafting oldCrafting = crafting;
                string oldDesign = DesignOf(oldCrafting);
                Crafting newCrafting = null;
                DesignCandidate classSuggestion = null;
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
                    foreach (ScenarioStep step in PressButton(root, "AdvisorSuggestButton", true, classSuggested))
                    {
                        yield return step;
                    }
                    yield return ScenarioStep.Ticks(3);
                    ctx.Check("apply.class-suggest-click", classSuggested.Clicked, "AdvisorSuggestButton clicked after the class change", classSuggested.Note);
                    for (int tick = 0; tick < WaitTicks && mixin.AdvisorIsBusy; tick++)
                    {
                        yield return ScenarioStep.Ticks(1);
                    }

                    if (mixin.LastSuggestion != null && mixin.LastSuggestion.Pieces.Count > 0 && mixin.LastSuggestion.TemplateId == other.StringId)
                    {
                        newCrafting = state.CraftingLogic;
                        classSuggestion = mixin.LastSuggestion;
                        break;
                    }

                    tried.Add(other.StringId + " (+" + unlocked + " parts): " + mixin.AdvisorExplanationText);
                }

                bool classChanged = newCrafting != null && !ReferenceEquals(newCrafting, oldCrafting)
                    && newCrafting.CurrentCraftingTemplate.StringId == classSuggestion.TemplateId;
                ctx.Check("apply.class-change-new-crafting", classChanged, "switching the weapon class gives a new Crafting object and a legal suggestion for it",
                    newCrafting == null ? "no other weapon class produced a legal suggestion; " + string.Join(" || ", tried) : "same object " + ReferenceEquals(newCrafting, oldCrafting)
                        + ", template " + newCrafting.CurrentCraftingTemplate.StringId);
                if (classChanged)
                {
                    if (mixin.ApplyState == ApplyAvailability.AlreadyCurrent)
                    {
                        DesignPiece blade = classSuggestion.Pieces.FirstOrDefault(p => p.PieceType == 0);
                        design.BladeSize = blade != null && blade.ScalePercentage >= 105 ? -10 : 10;
                        yield return ScenarioStep.Ticks(2);

                        // The nudge discards the suggestion (the panel is non-modal): ask again for the new design.
                        foreach (ScenarioStep step in PressButton(root, "AdvisorSuggestButton", true, new ClickResult()))
                        {
                            yield return step;
                        }
                        for (int tick = 0; tick < WaitTicks && (tick < 3 || mixin.AdvisorIsBusy); tick++)
                        {
                            yield return ScenarioStep.Ticks(1);
                        }
                        ctx.Check("apply.class-suggest-again", mixin.LastSuggestion != null, "the second Suggest after the nudge produced a suggestion",
                            mixin.LastSuggestion == null ? "none: " + mixin.AdvisorExplanationText : "ok");
                        classSuggestion = mixin.LastSuggestion ?? classSuggestion;
                    }

                    var classApplied = new ClickResult();
                    foreach (ScenarioStep step in PressButton(root, "AdvisorApplyButton", true, classApplied))
                    {
                        yield return step;
                    }
                    yield return ScenarioStep.Ticks(3);
                    ctx.Check("apply.class-apply-click", classApplied.Clicked, "AdvisorApplyButton clicked after the class change", classApplied.Note);
                    string classExpected = ExpectedDesign(classSuggestion);
                    string classActual = DesignOf(newCrafting);
                    ctx.Check("apply.after-class-change", classActual == classExpected, "after a class change Apply sets the suggestion on the NEW Crafting",
                        "new crafting " + classActual + " / suggestion " + classExpected);
                    ctx.Check("apply.after-class-change-old-untouched", DesignOf(oldCrafting) == oldDesign, "the stale Crafting object was not written to",
                        "old crafting now " + DesignOf(oldCrafting) + " / before " + oldDesign);
                }

                // T-0739: the panel is non-modal - after the player changes a part no stale suggestion may remain.
                foreach (ScenarioStep step in PressButton(root, "AdvisorSuggestButton", true, new ClickResult()))
                {
                    yield return step;
                }
                for (int tick = 0; tick < WaitTicks && (tick < 3 || mixin.AdvisorIsBusy); tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                }

                DesignCandidate beforeChange = mixin.LastSuggestion;
                string suggestionText = mixin.AdvisorExplanationText;
                int bladeTarget = beforeChange?.Pieces.FirstOrDefault(p => p.PieceType == 0)?.ScalePercentage ?? 100;
                // A size that is neither the current one nor the suggested one.
                design.BladeSize = new[] { 5, -5, 7 }.First(size => size != design.BladeSize && 100 + size != bladeTarget);
                yield return ScenarioStep.Ticks(3);
                applyButton = root.FindChild("AdvisorApplyButton", true);
                ctx.Check("stale.discarded-after-change", beforeChange != null && mixin.LastSuggestion == null
                        && mixin.ApplyState == ApplyAvailability.SuggestionDiscarded && applyButton != null && !applyButton.IsEnabled
                        && mixin.AdvisorExplanationText != suggestionText,
                    "after a part change the suggestion is gone, Apply is disabled and the text is the verdict again",
                    "before " + (beforeChange != null) + ", now " + (mixin.LastSuggestion != null) + ", state " + mixin.ApplyState
                        + ", text '" + mixin.AdvisorExplanationText + "'");

                // T-0739: the docked panel belongs to forging; smelting mode hides it, switching back shows it.
                Widget dock = root.FindChild("SmithingSuiteAdvisorDock", true);
                craftingVm.ExecuteSwitchToSmelting();
                yield return ScenarioStep.Ticks(3);
                bool hiddenOutside = dock != null && !dock.IsVisible;
                craftingVm.ExecuteSwitchToCrafting();
                yield return ScenarioStep.Ticks(3);
                ctx.Check("panel.hidden-outside-crafting", hiddenOutside && dock.IsVisible,
                    "the advisor dock is hidden in smelting mode and visible again in crafting mode",
                    dock == null ? "dock missing" : "hidden " + hiddenOutside + ", after return " + dock.IsVisible);

                // Close the popup and the screen; the map must have focus again.
                var closed = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, "AdvisorCloseButton", true, closed))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(2);
                ctx.Check("close.popup", closed.Clicked && !mixin.AdvisorIsPopupOpen && popup != null && !popup.IsVisible, "popup hidden after clicking AdvisorCloseButton",
                    "open " + mixin.AdvisorIsPopupOpen + ", widget " + (popup == null ? "missing" : popup.IsVisible.ToString()));

                // Reopen and close with the footer button: a real click, the popup must hide again.
                var reopened = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, "SmithingSuiteAdvisorButton", true, reopened))
                {
                    yield return step;
                }
                for (int tick = 0; tick < WaitTicks && !mixin.AdvisorIsPopupOpen; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                }
                var footerClosed = new ClickResult();
                foreach (ScenarioStep step in PressButton(root, "AdvisorFooterCloseButton", true, footerClosed))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(2);
                ctx.Check("close.footer-button", reopened.Clicked && footerClosed.Clicked && !mixin.AdvisorIsPopupOpen && popup != null && !popup.IsVisible,
                    "popup hidden after reopening it and clicking AdvisorFooterCloseButton",
                    "open " + mixin.AdvisorIsPopupOpen + ", widget " + (popup == null ? "missing" : popup.IsVisible.ToString()));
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
                SmeltScenarioSupport.RestoreStep(ctx, "unlocked-parts", () => RelockParts(behavior, unlockedParts, createdLists));
                SmeltScenarioSupport.RestoreStep(ctx, "skill", () => RestoreSkill(hero, skillBefore, skillXpBefore));
                SmeltScenarioSupport.RestoreStep(ctx, "active-smith", () => { if (activeBefore != null) { behavior.SetActiveCraftingHero(activeBefore); } });
            }
        }

        private const int ExtraPartsPerSlot = 3;

        /// <summary>
        /// Opens up to <see cref="ExtraPartsPerSlot"/> more visible, low-tier parts per slot of the template, the way
        /// vanilla's own "unlock all" cheat does (the private _openedPartsDictionary), without the unlock event
        /// or notification. Every part opened is recorded so <see cref="RelockParts"/> can take it away again.
        /// </summary>
        private static int UnlockExtraParts(ICraftingCampaignBehavior behavior, CraftingTemplate template, List<KeyValuePair<CraftingTemplate, CraftingPiece>> record, HashSet<CraftingTemplate> createdLists)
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
            foreach (var group in template.Pieces.Where(p => !p.IsHiddenOnDesigner && !behavior.IsOpened(p, template)).GroupBy(p => p.PieceType))
            {
                foreach (CraftingPiece piece in group.OrderBy(p => p.PieceTier).ThenBy(p => p.StringId, StringComparer.Ordinal).Take(ExtraPartsPerSlot))
                {
                    list.Add(piece);
                    record.Add(new KeyValuePair<CraftingTemplate, CraftingPiece>(template, piece));
                    added++;
                }
            }

            return added;
        }

        private static void RelockParts(ICraftingCampaignBehavior behavior, List<KeyValuePair<CraftingTemplate, CraftingPiece>> record, HashSet<CraftingTemplate> createdLists)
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

        private static string AxesOf(WeaponDesignAdvisorMixin mixin)
        {
            return string.Join(" | ", mixin.AdvisorAxes.Select(a => a.Name + "=" + a.ValueText + "/" + a.FillRatio.ToString("0.000")));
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

        private static readonly string[] ProofButtonIds =
        {
            "SmithingSuiteAdvisorButton", "AdvisorSuggestButton", "AdvisorApplyButton", "AdvisorContextButton", "AdvisorCloseButton", "AdvisorFooterCloseButton"
        };

        // Proof log (SPEC-SLICE11 AC3): every real click left an ADVISOR line with its button id, and the open, suggest and
        // apply lines carry their result. The advisor has no Undo of its own (vanilla's Undo is called directly), so no line.
        private static void CheckProofLog(IScenarioContext ctx, ModLogTail tail, List<string> clicks)
        {
            List<ProofLine> all = tail.ProofLines();
            List<ProofLine> advisor = all.Where(l => l.Tag == "ADVISOR").ToList();
            string summary;
            string diff = ModLogTail.ClickDiff(all, "ADVISOR", clicks, ProofButtonIds, out summary);
            ctx.Check("proof.advisor-click-lines", diff == null && summary != "no click of the known buttons",
                "every real click of an advisor button has an ADVISOR line with button=<widget id>", diff ?? summary);

            ProofLine open = advisor.FirstOrDefault(l => l.Has("action", "open"));
            ctx.Check("proof.advisor-open", open != null && open.Field("axes") != null && open.Field("axes") != "0", "ADVISOR action=open with the axes count",
                open == null ? "no open line (" + advisor.Count + " ADVISOR lines)" : open.Raw);

            List<ProofLine> suggests = advisor.Where(l => l.Has("action", "suggest")).ToList();
            ProofLine found = suggests.FirstOrDefault(l => l.Has("best_found", "yes"));
            float score;
            int evals;
            bool numbers = found != null && float.TryParse(found.Field("score"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out score)
                && int.TryParse(found.Field("evals"), out evals) && evals > 0 && (found.Field("budget_exhausted") == "yes" || found.Field("budget_exhausted") == "no");
            ctx.Check("proof.advisor-suggest", numbers, "ADVISOR action=suggest best_found=yes with score, evals > 0 and budget_exhausted",
                found == null ? "no best_found=yes line (" + suggests.Count + " suggest lines)" : found.Raw);

            ProofLine rated = advisor.FirstOrDefault(l => l.Has("action", "rate") && (l.Field("blade") ?? string.Empty).EndsWith("@110", StringComparison.Ordinal));
            ctx.Check("proof.advisor-rate-size", rated != null, "ADVISOR action=rate with the blade at @110 after the size change",
                rated == null ? "no such line" : rated.Raw);
            ctx.Check("proof.advisor-seed-size", found != null && (found.Field("seed") ?? string.Empty).Contains("@110"),
                "the suggest line's seed carries the changed size @110", found == null ? "no suggest line" : found.Raw);

            ProofLine applied = advisor.FirstOrDefault(l => l.Has("action", "apply") && l.Has("result", "ok"));
            int pieces;
            bool piecesOk = applied != null && int.TryParse(applied.Field("pieces"), out pieces) && pieces > 0;
            int failed = advisor.Count(l => l.Has("action", "apply") && l.Has("result", "failed"));
            ctx.Check("proof.advisor-apply", piecesOk && failed == 0, "ADVISOR action=apply result=ok pieces>0 and no result=failed line",
                (applied == null ? "no ok line" : applied.Raw) + "; failed lines " + failed);

            List<ProofLine> contexts = advisor.Where(l => l.Has("action", "context")).ToList();
            ctx.Check("proof.advisor-context", contexts.Count >= 2 && contexts[0].Field("context") != contexts[1].Field("context"),
                "the two context toggles logged two different contexts (mounted / on-foot)", string.Join(" | ", contexts.Select(l => l.Raw)));
        }

        // The shared helper (CraftingEntry.Press): bounded wait, then a real click.
        private static IEnumerable<ScenarioStep> PressButton(Widget root, string id, bool requireEnabled, ClickResult result)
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

        private static string NameOf(WeaponDesignVM design, DesignPiece piece)
        {
            foreach (CraftingPieceListVM list in design.PieceLists)
            {
                foreach (CraftingPieceVM pieceVm in list.Pieces)
                {
                    CraftingPiece p = pieceVm?.CraftingPiece?.CraftingPiece;
                    if (p != null && p.StringId == piece.PieceId)
                    {
                        return p.Name?.ToString();
                    }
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

        /// <summary>The suggestion in the same format, scales clamped like Apply does.</summary>
        private static string ExpectedDesign(DesignCandidate suggestion)
        {
            return string.Join(" ", suggestion.Pieces.OrderBy(p => p.PieceType)
                .Select(p => p.PieceType + ":" + p.PieceId + "@" + AdvisorApplyPlanner.Clamp(p.ScalePercentage)));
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
