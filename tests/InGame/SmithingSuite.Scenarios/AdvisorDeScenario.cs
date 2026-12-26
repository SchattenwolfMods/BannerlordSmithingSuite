using System;
using System.Collections.Generic;
using System.Linq;
using Bannerlord.UIExtenderEx.ViewModels;
using Helpers;
using SmithingSuite.Advisor;
using SmithingSuite.Config;
using SmithingSuite.Integration;
using SmithingSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.WeaponDesign;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Proves the advisor's tooltips in German and takes a screenshot of the suggest tooltip (<c>advisor-tooltip-de</c>), then
    /// per language at 32:9: the suggest tooltip, the context button's tooltip and the progress line of a running search
    /// (slowed down through the frame budget, then cancelled). Runs in its own small suite because the main suite is at the rig's screenshot cap. The active
    /// text language is switched to "Deutsch" BEFORE the crafting screen is opened; the original language is restored in finally.
    /// </summary>
    public sealed class AdvisorDeScenario : IScenario
    {
        private const string TemplateId = "OneHandedSword";
        private const string GermanId = "Deutsch";
        private const int SetupSkill = 250;
        private const int WaitTicks = 180;
        private const int CleanupLoopCap = 5;
        private const string PikeTemplateId = "TwoHandedPolearm";
        private const string PikeUsageId = "TwoHandedPolearm_Pike";
        private const string ModeLineId = "SmithingSuiteAdvisorModeLine";
        private const string LimitToggleId = "SmithingSuiteAdvisorLimitToggle";
        private const string LimitRowId = "SmithingSuiteAdvisorLimitRow";

        // src/ModuleData/Languages/DE/std_smithingsuite_strings_de.xml: SmithingSuite_Advisor_SuggestBest, _OnFootTitle, _MountedTitle.
        private const string GermanSuggestTitle = "Bestes vorschlagen";
        private const string GermanOnFootTitle = "Kampf zu Fu\u00DF";
        private const string GermanMountedTitle = "Kampf zu Pferd";
        // Same file, the start of SmithingSuite_Advisor_Action, _OnFootText/_MountedText and _Progress.
        private const string GermanActionStart = "Setzt den besten gefundenen Entwurf";
        private const string GermanContextTextStart = "Bestes vorschlagen bewertet";
        private const string GermanProgressStart = "Suche ";

        public string Id => "smithing.advisor-de";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            Hero hero = Hero.MainHero;
            ICraftingCampaignBehavior behavior = Campaign.Current.GetCampaignBehavior<ICraftingCampaignBehavior>();
            CraftingTemplate template = MBObjectManager.Instance.GetObject<CraftingTemplate>(TemplateId);
            ctx.Check("setup.behavior", behavior != null && template != null, "ICraftingCampaignBehavior registered and template " + TemplateId + " exists",
                behavior != null && template != null ? "ok" : "missing");
            if (behavior == null || template == null)
            {
                yield break;
            }

            bool exists = MBTextManager.LanguageExistsInCurrentConfiguration(GermanId, true);
            ctx.Check("setup.german-installed", exists, "language '" + GermanId + "' registered in this game", exists ? "ok" : "missing");
            if (!exists)
            {
                yield break;
            }

            string originalLanguage = MBTextManager.ActiveTextLanguage;
            int skillBefore = hero.GetSkillValue(DefaultSkills.Crafting);
            float skillXpBefore = hero.HeroDeveloper.GetSkillXp(DefaultSkills.Crafting);
            Hero activeBefore = behavior.GetActiveCraftingHero();
            var unlockedParts = new List<KeyValuePair<CraftingTemplate, CraftingPiece>>();
            var createdLists = new HashSet<CraftingTemplate>();
            bool limitBefore = SmithingSuiteConfig.AdvisorOnlyCraftable;
            try
            {
                bool switched = MBTextManager.ChangeLanguage(GermanId);
                ctx.Check("setup.switch-to-german", switched && MBTextManager.ActiveTextLanguage == GermanId,
                    "ChangeLanguage(Deutsch) true, active = Deutsch", switched + ", active = " + MBTextManager.ActiveTextLanguage);
                if (!switched)
                {
                    yield break;
                }

                Settlement town = TownFixture.FindTown(TownFixture.IsAtPeaceWithPlayer);
                if (town == null)
                {
                    throw new InvalidOperationException("no town that is not besieged, has no map event and is not at war with the player");
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                hero.HeroDeveloper.SetInitialSkillLevel(DefaultSkills.Crafting, SetupSkill);
                behavior.SetActiveCraftingHero(hero);

                var opened = new OpenedAdvisor();
                foreach (ScenarioStep step in OpenAdvisor(template, opened))
                {
                    yield return step;
                }

                CraftingVM craftingVm = opened.Vm;
                WeaponDesignAdvisorMixin mixin = opened.Mixin;
                ctx.Check("screen.mixin", mixin != null, "crafting screen on top with the advisor mixin attached and scored",
                    mixin != null ? "ok" : "not ready after " + WaitTicks + " ticks, top screen: " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
                Widget root = mixin == null ? null : AdvisorApplyScenario.FindRoot(ScreenManager.TopScreen);
                if (mixin == null || root == null)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(3);
                string expectedContext = mixin.AdvisorIsMounted ? GermanMountedTitle : GermanOnFootTitle;
                CheckGermanHint(ctx, "de.suggest-hint", mixin.AdvisorSuggestHint, GermanSuggestTitle, GermanActionStart);
                CheckGermanHint(ctx, "de.context-hint", mixin.AdvisorContextHint, expectedContext, GermanContextTextStart);

                // Same reason as in AdvisorApplyScenario: the forge scene appears late (T-0715).
                yield return ScenarioStep.Ticks(WaitTicks);
                // The hover is raised on the hint's view model, so no mouse is needed.
                mixin.AdvisorSuggestHint.ExecuteBeginHint();
                yield return ScenarioStep.Ticks(10);
                foreach (ScenarioStep step in ctx.Screenshot("advisor-tooltip-de"))
                {
                    yield return step;
                }
                mixin.AdvisorSuggestHint.ExecuteEndHint();

                craftingVm.ExecuteCancel();
                foreach (ScenarioStep step in WaitForMap())
                {
                    yield return step;
                }

                foreach (ScenarioStep step in CheckCraftableOnly(ctx, hero, template))
                {
                    yield return step;
                }

                // Both languages again at 32:9 (2560x720 has the UI units of 5120x1440). Kept in this small suite
                // because the main one is at the screenshot cap.
                using (DisplaySession display = ctx.Display())
                {
                    foreach (ScenarioStep step in display.Switch(2560, 720))
                    {
                        yield return step;
                    }

                    foreach (string language in new[] { GermanId, originalLanguage })
                    {
                        MBTextManager.ChangeLanguage(language);
                        foreach (ScenarioStep step in Shoot32x9(ctx, template, language == GermanId ? "de" : "en"))
                        {
                            yield return step;
                        }
                    }

                    foreach (ScenarioStep step in display.Restore())
                    {
                        yield return step;
                    }
                }

                foreach (ScenarioStep step in PikeGetsASuggestion(ctx, behavior, unlockedParts, createdLists))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }
            }
            finally
            {
                // Every restore step is guarded on its own, so a failing one cannot leave the next scenarios in German.
                SmeltScenarioSupport.RestoreStep(ctx, "crafting-state", () =>
                {
                    for (int pops = 0; pops < CleanupLoopCap && Game.Current.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.CraftingState; pops++)
                    {
                        Game.Current.GameStateManager.PopState();
                    }
                });
                TownFixture.LeaveTownNow();
                SmeltScenarioSupport.RestoreStep(ctx, "unlocked-parts", () => AdvisorApplyScenario.RelockParts(behavior, unlockedParts, createdLists));
                SmeltScenarioSupport.RestoreStep(ctx, "skill", () => AdvisorApplyScenario.RestoreSkill(hero, skillBefore, skillXpBefore));
                SmeltScenarioSupport.RestoreStep(ctx, "craftable-only", () =>
                {
                    if (SmithingSuiteConfig.AdvisorOnlyCraftable != limitBefore)
                    {
                        SmithingSuiteConfig.AdvisorOnlyCraftable = limitBefore;
                        UserSettings.SetInGame(SmithingSuiteUserSettings.AdvisorOnlyCraftable, limitBefore);
                    }
                });
                SmeltScenarioSupport.RestoreStep(ctx, "active-smith", () => { if (activeBefore != null) { behavior.SetActiveCraftingHero(activeBefore); } });
                SmeltScenarioSupport.RestoreStep(ctx, "language", () =>
                {
                    bool restored = MBTextManager.ChangeLanguage(originalLanguage);
                    ctx.Check("restore.language", restored && MBTextManager.ActiveTextLanguage == originalLanguage,
                        "active language back to " + originalLanguage, restored + ", active = " + MBTextManager.ActiveTextLanguage);
                });
            }
        }

        private static void CheckGermanHint(IScenarioContext ctx, string checkId, BasicTooltipViewModel hint, string title, string textStart)
        {
            string shown = AdvisorApplyScenario.HintText(hint);
            ctx.Check(checkId, AdvisorApplyScenario.IsNameAndText(shown) && shown.StartsWith(title + "\n" + textStart, StringComparison.Ordinal),
                "the hover is '" + title + "' and one German text below it", "'" + shown.Replace("\n", " / ") + "'");
        }

        private static IEnumerable<ScenarioStep> WaitForMap()
        {
            for (int tick = 0; tick < WaitTicks && !(Game.Current.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState); tick++)
            {
                yield return ScenarioStep.Ticks(1);
            }
        }

        private sealed class OpenedAdvisor
        {
            public CraftingVM Vm;
            public WeaponDesignAdvisorMixin Mixin;
        }

        /// <summary>Opens the crafting screen and waits until the advisor has scored the design; the mixin stays null otherwise.</summary>
        private static IEnumerable<ScenarioStep> OpenAdvisor(CraftingTemplate template, OpenedAdvisor result)
        {
            CraftingHelper.OpenCrafting(template);
            for (int tick = 0; tick < WaitTicks && result.Mixin == null; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                result.Vm = AdvisorApplyScenario.DataSource(ScreenManager.TopScreen);
                WeaponDesignAdvisorMixin mixin = result.Vm == null ? null : ViewModelMixins.Get<WeaponDesignAdvisorMixin>(result.Vm.WeaponDesign);
                if (mixin != null && mixin.LastScore != null)
                {
                    result.Mixin = mixin;
                }
            }
        }

        /// <summary>
        /// "Craftable only" at the rig's own 16:9 resolution: a real press ticks it; a smith without skill then gets
        /// "nothing within skill" and the design stays; with skill <see cref="SetupSkill"/> (the last round) the
        /// suggestion stays within it. The 32:9 pass that follows checks the panel's geometry with the box ticked.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckCraftableOnly(IScenarioContext ctx, Hero hero, CraftingTemplate template)
        {
            foreach (int skill in new[] { 0, SetupSkill })
            {
                hero.HeroDeveloper.SetInitialSkillLevel(DefaultSkills.Crafting, skill);
                var opened = new OpenedAdvisor();
                foreach (ScenarioStep step in OpenAdvisor(template, opened))
                {
                    yield return step;
                }

                WeaponDesignAdvisorMixin mixin = opened.Mixin;
                Widget root = mixin == null ? null : AdvisorApplyScenario.FindRoot(ScreenManager.TopScreen);
                ctx.Check("limit.screen-" + skill, root != null, "crafting screen with the advisor, skill " + skill,
                    root != null ? "ok" : "not ready");
                if (root == null)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(WaitTicks);
                GeometryChecks.CheckInside(ctx, "geometry.advisor-16x9-" + skill, root.FindChild(GeometryChecks.AdvisorPlateId, true));
                GeometryChecks.CheckWithin(ctx, "geometry.limit-label-16x9-" + skill, root.FindChild(LimitRowId, true),
                    root.FindChild(LimitToggleId, true));
                GeometryChecks.CheckHit(ctx, "limit.hit-" + skill, root.FindChild(LimitToggleId, true));
                if (!mixin.AdvisorOnlyCraftable)
                {
                    var pressed = new ClickResult();
                    foreach (ScenarioStep step in AdvisorApplyScenario.PressButton(root, LimitToggleId, true, pressed))
                    {
                        yield return step;
                    }

                    yield return ScenarioStep.Ticks(3);
                }

                ctx.Check("limit.ticked-" + skill, mixin.AdvisorOnlyCraftable, "a press on the checkbox ticks it and it stays ticked",
                    "ticked " + mixin.AdvisorOnlyCraftable);
                var clicked = new ClickResult();
                foreach (ScenarioStep step in AdvisorApplyScenario.Search(root, mixin, clicked))
                {
                    yield return step;
                }

                SuggestDecision decision = mixin.LastDecision;
                bool asExpected = decision != null && (skill == 0
                    ? decision.Outcome == SuggestOutcome.NoneWithinSkill && decision.Operations.Count == 0
                    : (decision.Outcome == SuggestOutcome.Found || decision.Outcome == SuggestOutcome.NothingBetter)
                        && decision.Difficulty <= skill);
                ctx.Check("limit.suggestion-" + skill, clicked.Clicked && asExpected,
                    skill == 0 ? "nothing within skill 0, design unchanged" : "a suggestion with difficulty at most " + skill,
                    AdvisorApplyScenario.Describe(decision) + ", difficulty " + decision?.Difficulty + "; " + clicked.Note);
                opened.Vm.ExecuteCancel();
                foreach (ScenarioStep step in WaitForMap())
                {
                    yield return step;
                }
            }
        }

        /// <summary>
        /// The pike's only guard and pommel are the game's "no guard" and "no pommel". They have no mesh and must still
        /// count as unlocked parts. All pike parts are unlocked, the screen starts with the lowest ones.
        /// </summary>
        private static IEnumerable<ScenarioStep> PikeGetsASuggestion(IScenarioContext ctx, ICraftingCampaignBehavior behavior,
            List<KeyValuePair<CraftingTemplate, CraftingPiece>> unlocked, HashSet<CraftingTemplate> createdLists)
        {
            CraftingTemplate template = MBObjectManager.Instance.GetObject<CraftingTemplate>(PikeTemplateId);
            int usage = template == null ? -1 : template.GetIndexOfUsageDataWithId(PikeUsageId);
            ctx.Check("pike.usage", usage >= 0, "template " + PikeTemplateId + " has the usage " + PikeUsageId, "index " + usage);
            if (usage < 0)
            {
                yield break;
            }

            var pikeParts = new HashSet<CraftingPiece>(template.WeaponDescriptions[usage].AvailablePieces);
            AdvisorApplyScenario.UnlockExtraParts(behavior, template, unlocked, createdLists, pikeParts.Contains);
            var opened = new OpenedAdvisor();
            foreach (ScenarioStep step in OpenAdvisor(template, opened))
            {
                yield return step;
            }

            var state = Game.Current.GameStateManager.ActiveState as TaleWorlds.CampaignSystem.GameState.CraftingState;
            Widget root = opened.Mixin == null ? null : AdvisorApplyScenario.FindRoot(ScreenManager.TopScreen);
            ctx.Check("pike.screen", root != null && state != null, "crafting screen with the advisor for the pike's template",
                root != null ? "ok" : "not ready");
            if (root == null || state == null)
            {
                yield break;
            }

            WeaponDesignVM design = opened.Vm.WeaponDesign;
            foreach (var slot in template.Pieces.Where(p => pikeParts.Contains(p) && behavior.IsOpened(p, template))
                .GroupBy(p => p.PieceType))
            {
                CraftingPiece lowest = slot.OrderBy(p => p.PieceTier).ThenBy(p => p.StringId, StringComparer.Ordinal).First();
                design.SwitchToPiece(WeaponDesignElement.CreateUsablePiece(lowest));
            }

            design.RefreshItem();
            yield return ScenarioStep.Ticks(3);
            int weapon = IndexOfUsage(state.CraftingLogic, PikeUsageId);
            var selector = design.SecondaryUsageSelector;
            int position = selector.ItemList.Select(i => i.UsageIndex).ToList().IndexOf(weapon);
            if (weapon >= 0 && position >= 0)
            {
                selector.SelectedIndex = position;
            }

            yield return ScenarioStep.Ticks(3);
            ctx.Check("pike.selected", weapon >= 0 && position >= 0 && selector.SelectedIndex == position,
                "the design is a pike and Pike is selected", "weapon " + weapon + ", selector position " + position);
            var clicked = new ClickResult();
            foreach (ScenarioStep step in AdvisorApplyScenario.Search(root, opened.Mixin, clicked))
            {
                yield return step;
            }

            SuggestDecision decision = opened.Mixin.LastDecision;
            ctx.Check("pike.suggestion", clicked.Clicked && decision != null && decision.Outcome == SuggestOutcome.Found
                    && IndexOfUsage(state.CraftingLogic, PikeUsageId) >= 0,
                "Suggest Best finds a better pike", AdvisorApplyScenario.Describe(decision) + "; " + clicked.Note);
            opened.Vm.ExecuteCancel();
            foreach (ScenarioStep step in WaitForMap())
            {
                yield return step;
            }
        }

        private static int IndexOfUsage(Crafting crafting, string usageId)
        {
            ItemObject item = crafting.GetCurrentCraftedItemObject();
            return item?.WeaponComponent == null ? -1 : item.Weapons.ToList().FindIndex(w => w.WeaponDescriptionId == usageId);
        }

        /// <summary>
        /// Opens the crafting screen, checks place and hit test of the advisor buttons and takes the screenshots: both
        /// tooltips, then the progress line of a search.
        /// </summary>
        private static IEnumerable<ScenarioStep> Shoot32x9(IScenarioContext ctx, CraftingTemplate template, string tag)
        {
            var opened = new OpenedAdvisor();
            foreach (ScenarioStep step in OpenAdvisor(template, opened))
            {
                yield return step;
            }

            CraftingVM craftingVm = opened.Vm;
            WeaponDesignAdvisorMixin mixin = opened.Mixin;
            Widget root = mixin == null ? null : AdvisorApplyScenario.FindRoot(ScreenManager.TopScreen);
            ctx.Check("32x9.screen-" + tag, root != null, "crafting screen with the advisor at 32:9", root != null ? "ok" : "not ready");
            if (root == null)
            {
                yield break;
            }

            yield return ScenarioStep.Ticks(WaitTicks);
            GeometryChecks.CheckInside(ctx, "geometry.advisor-32x9-" + tag, root.FindChild(GeometryChecks.AdvisorPlateId, true));
            GeometryChecks.CheckAdvisorButtons(ctx, "geometry.advisor-32x9-" + tag, root);
            GeometryChecks.CheckHit(ctx, "32x9.suggest-hit-" + tag, root.FindChild(GeometryChecks.AdvisorSuggestId, true));
            GeometryChecks.CheckHit(ctx, "32x9.context-hit-" + tag, root.FindChild(GeometryChecks.AdvisorContextId, true));
            GeometryChecks.CheckHit(ctx, "32x9.limit-hit-" + tag, root.FindChild(LimitToggleId, true));
            GeometryChecks.CheckWithin(ctx, "geometry.limit-label-32x9-" + tag, root.FindChild(LimitRowId, true),
                root.FindChild(LimitToggleId, true));
            mixin.AdvisorSuggestHint.ExecuteBeginHint();
            yield return ScenarioStep.Ticks(10);
            foreach (ScenarioStep step in ctx.Screenshot("advisor-32x9-" + tag))
            {
                yield return step;
            }

            mixin.AdvisorSuggestHint.ExecuteEndHint();
            yield return ScenarioStep.Ticks(2);
            mixin.AdvisorContextHint.ExecuteBeginHint();
            yield return ScenarioStep.Ticks(10);
            foreach (ScenarioStep step in ctx.Screenshot("advisor-context-tooltip-32x9-" + tag))
            {
                yield return step;
            }

            mixin.AdvisorContextHint.ExecuteEndHint();
            yield return ScenarioStep.Ticks(2);
            CheckModeLine(ctx, mixin, root, tag);
            string modeBefore = mixin.AdvisorModeLine;
            mixin.ExecuteToggleMountedContext();
            yield return ScenarioStep.Ticks(3);
            ctx.Check("32x9.mode-line-follows-" + tag, mixin.AdvisorModeLine != modeBefore, "the context button changes the line under the buttons",
                "'" + modeBefore + "' then '" + mixin.AdvisorModeLine + "'");
            CheckModeLine(ctx, mixin, root, tag + "-other");
            mixin.ExecuteToggleMountedContext();
            yield return ScenarioStep.Ticks(2);
            foreach (ScenarioStep step in ShootSearching(ctx, mixin, root, tag))
            {
                yield return step;
            }

            craftingVm.ExecuteCancel();
            foreach (ScenarioStep step in WaitForMap())
            {
                yield return step;
            }
        }

        /// <summary>The mode line is on screen inside the plate and names the chosen mode.</summary>
        private static void CheckModeLine(IScenarioContext ctx, WeaponDesignAdvisorMixin mixin, Widget root, string tag)
        {
            Widget line = root.FindChild(ModeLineId, true);
            bool visible = line != null && line.IsRecursivelyVisible();
            string text = mixin.AdvisorModeLine;
            bool german = tag.StartsWith("de", StringComparison.Ordinal);
            string expected = mixin.AdvisorIsMounted ? GermanMountedTitle : GermanOnFootTitle;
            ctx.Check("32x9.mode-line-" + tag, visible && (german ? text == expected : !string.IsNullOrEmpty(text)),
                "the active mode is written under the buttons" + (german ? " in German" : string.Empty), "'" + text + "', visible " + visible);
            if (visible)
            {
                GeometryChecks.CheckWithin(ctx, "geometry.mode-line-32x9-" + tag, line, root.FindChild(GeometryChecks.AdvisorPlateId, true));
            }
        }

        /// <summary>Starts a slowed search by a click, takes one screenshot with the progress line and cancels it again.</summary>
        private static IEnumerable<ScenarioStep> ShootSearching(IScenarioContext ctx, WeaponDesignAdvisorMixin mixin, Widget root, string tag)
        {
            int frameBudgetBefore = SmithingSuiteConfig.AdvisorFrameBudgetMs;
            float footReachBefore = ScoreWeights.OnFootReachWeight;
            float mountedReachBefore = ScoreWeights.MountedReachWeight;
            // The craftable-only check has already searched this design; a cached answer comes at once and shows no
            // progress line. A weight no search used so far keeps this one running.
            float nonce = (DateTime.UtcNow.Ticks % 9973 + 1) / 1000000f;
            ScoreWeights.OnFootReachWeight = footReachBefore + nonce;
            ScoreWeights.MountedReachWeight = mountedReachBefore + nonce;
            SmithingSuiteConfig.AdvisorFrameBudgetMs = AdvisorApplyScenario.SlowFrameBudgetMs;
            try
            {
                var clicked = new ClickResult();
                foreach (ScenarioStep step in AdvisorApplyScenario.PressButton(root, GeometryChecks.AdvisorSuggestId, true, clicked))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(2);
                Widget progress = root.FindChild(AdvisorApplyScenario.ProgressId, true);
                bool visible = progress != null && progress.IsRecursivelyVisible();
                string line = mixin.AdvisorProgressLine;
                ctx.Check("32x9.searching-" + tag, clicked.Clicked && mixin.AdvisorIsSearching && visible && !string.IsNullOrEmpty(line)
                        && (tag != "de" || line.StartsWith(GermanProgressStart, StringComparison.Ordinal)),
                    "a running search shows its progress line" + (tag == "de" ? " in German" : string.Empty),
                    "searching " + mixin.AdvisorIsSearching + ", line '" + line + "', visible " + visible + "; " + clicked.Note);
                if (visible)
                {
                    GeometryChecks.CheckWithin(ctx, "geometry.progress-32x9-" + tag, progress, root.FindChild(GeometryChecks.AdvisorPlateId, true));
                }

                foreach (ScenarioStep step in ctx.Screenshot("advisor-searching-32x9-" + tag))
                {
                    yield return step;
                }

                if (mixin.AdvisorIsSearching)
                {
                    mixin.ExecuteSuggestBest(); // a second click cancels, nothing is set
                    yield return ScenarioStep.Ticks(2);
                }
            }
            finally
            {
                SmithingSuiteConfig.AdvisorFrameBudgetMs = frameBudgetBefore;
                ScoreWeights.OnFootReachWeight = footReachBefore;
                ScoreWeights.MountedReachWeight = mountedReachBefore;
            }
        }
    }
}
