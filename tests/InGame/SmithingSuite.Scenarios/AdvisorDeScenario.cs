using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Bannerlord.UIExtenderEx.ViewModels;
using Helpers;
using SmithingSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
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
    /// one per language at 32:9. Runs in its own small suite because the main suite is at the rig's screenshot cap. The active
    /// text language is switched to "Deutsch" BEFORE the crafting screen is opened; the original language is restored in finally.
    /// </summary>
    public sealed class AdvisorDeScenario : IScenario
    {
        private const string TemplateId = "OneHandedSword";
        private const string GermanId = "Deutsch";
        private const int SetupSkill = 250;
        private const int WaitTicks = 180;
        private const int CleanupLoopCap = 5;

        // src/ModuleData/Languages/DE/std_smithingsuite_strings_de.xml: SmithingSuite_Advisor_SuggestBest, _OnFootTitle, _MountedTitle.
        private const string GermanSuggestTitle = "Bestes vorschlagen";
        private const string GermanOnFootTitle = "Kampf zu Fu\u00DF";
        private const string GermanMountedTitle = "Kampf zu Pferd";
        // Same file, SmithingSuite_Advisor_GoldAmount is "{GOLD} Gold".
        private const string GermanGoldSuffix = " Gold";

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

                CraftingHelper.OpenCrafting(template);
                CraftingVM craftingVm = null;
                WeaponDesignAdvisorMixin mixin = null;
                for (int tick = 0; tick < WaitTicks && mixin == null; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                    craftingVm = AdvisorApplyScenario.DataSource(ScreenManager.TopScreen);
                    mixin = craftingVm == null ? null : ViewModelMixins.Get<WeaponDesignAdvisorMixin>(craftingVm.WeaponDesign);
                    if (mixin != null && mixin.LastScore == null)
                    {
                        mixin = null; // advisor data not scored yet
                    }
                }

                ctx.Check("screen.mixin", mixin != null, "crafting screen on top with the advisor mixin attached and scored",
                    mixin != null ? "ok" : "not ready after " + WaitTicks + " ticks, top screen: " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
                Widget root = mixin == null ? null : AdvisorApplyScenario.FindRoot(ScreenManager.TopScreen);
                if (mixin == null || root == null)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(3);
                List<TooltipProperty> suggestTooltip = Rows(mixin.AdvisorSuggestHint);
                string title = suggestTooltip.Count == 0 ? null : suggestTooltip[0].ValueLabel;
                ctx.Check("de.suggest-title", string.Equals(title, GermanSuggestTitle, StringComparison.Ordinal),
                    "the suggest tooltip's title is '" + GermanSuggestTitle + "'", "'" + title + "'");
                string contextTitle = Rows(mixin.AdvisorContextHint).FirstOrDefault()?.ValueLabel;
                string expectedContext = mixin.AdvisorIsMounted ? GermanMountedTitle : GermanOnFootTitle;
                ctx.Check("de.context-title", string.Equals(contextTitle, expectedContext, StringComparison.Ordinal),
                    "the context tooltip's title is '" + expectedContext + "'", "'" + contextTitle + "'");

                // Whole digits with the German unit, never "," and never a trailing ".0". The "." thousands separator is
                // only reached for values of 1000 or more, so this check claims the unit and the whole-number format, not
                // the grouping (AdvisorNumberFormatTests covers the grouping per culture).
                string sale = suggestTooltip.Select(p => p.ValueLabel).FirstOrDefault(v => v != null && v.EndsWith(GermanGoldSuffix, StringComparison.Ordinal));
                string number = sale?.Substring(0, sale.Length - GermanGoldSuffix.Length);
                ctx.Check("de.sale-value-gold-unit", number != null && Regex.IsMatch(number, @"^\d{1,3}(\.\d{3})*$"),
                    "the sale value is '<whole number> Gold' (no ',' and no trailing '.0')",
                    sale == null ? "no such row" : "'" + sale + "'");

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
                SmeltScenarioSupport.RestoreStep(ctx, "skill", () => AdvisorApplyScenario.RestoreSkill(hero, skillBefore, skillXpBefore));
                SmeltScenarioSupport.RestoreStep(ctx, "active-smith", () => { if (activeBefore != null) { behavior.SetActiveCraftingHero(activeBefore); } });
                SmeltScenarioSupport.RestoreStep(ctx, "language", () =>
                {
                    bool restored = MBTextManager.ChangeLanguage(originalLanguage);
                    ctx.Check("restore.language", restored && MBTextManager.ActiveTextLanguage == originalLanguage,
                        "active language back to " + originalLanguage, restored + ", active = " + MBTextManager.ActiveTextLanguage);
                });
            }
        }

        /// <summary>The rows a hover would show (the hint keeps its delegate private).</summary>
        private static List<TooltipProperty> Rows(BasicTooltipViewModel hint)
        {
            FieldInfo field = typeof(BasicTooltipViewModel).GetField("_tooltipProperties", BindingFlags.Instance | BindingFlags.NonPublic);
            var rows = field == null ? null : field.GetValue(hint) as Func<List<TooltipProperty>>;
            if (rows == null)
            {
                throw new InvalidOperationException("BasicTooltipViewModel._tooltipProperties not found or empty");
            }

            return rows();
        }

        private static IEnumerable<ScenarioStep> WaitForMap()
        {
            for (int tick = 0; tick < WaitTicks && !(Game.Current.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState); tick++)
            {
                yield return ScenarioStep.Ticks(1);
            }
        }

        /// <summary>Opens the crafting screen, checks place and hit test of the advisor buttons and takes one screenshot with the suggest tooltip.</summary>
        private static IEnumerable<ScenarioStep> Shoot32x9(IScenarioContext ctx, CraftingTemplate template, string tag)
        {
            CraftingHelper.OpenCrafting(template);
            CraftingVM craftingVm = null;
            WeaponDesignAdvisorMixin mixin = null;
            for (int tick = 0; tick < WaitTicks && mixin == null; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                craftingVm = AdvisorApplyScenario.DataSource(ScreenManager.TopScreen);
                mixin = craftingVm == null ? null : ViewModelMixins.Get<WeaponDesignAdvisorMixin>(craftingVm.WeaponDesign);
                if (mixin != null && mixin.LastScore == null)
                {
                    mixin = null;
                }
            }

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
            mixin.AdvisorSuggestHint.ExecuteBeginHint();
            yield return ScenarioStep.Ticks(10);
            foreach (ScenarioStep step in ctx.Screenshot("advisor-32x9-" + tag))
            {
                yield return step;
            }

            mixin.AdvisorSuggestHint.ExecuteEndHint();
            craftingVm.ExecuteCancel();
            foreach (ScenarioStep step in WaitForMap())
            {
                yield return step;
            }
        }
    }
}
