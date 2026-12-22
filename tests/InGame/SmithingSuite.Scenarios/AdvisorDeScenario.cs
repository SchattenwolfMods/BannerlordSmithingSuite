using System;
using System.Collections.Generic;
using System.Linq;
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
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Proves the advisor popup in German and takes ONE screenshot of it (<c>advisor-popup-de</c>). Runs in its own
    /// small suite because the main suite is at the rig's screenshot cap. The active text language is switched to
    /// "Deutsch" BEFORE the crafting screen is opened (texts and number formats are resolved when the advisor is
    /// built), the popup is opened with a real click, checked against the German strings and closed with the footer
    /// button; the original language is restored in finally.
    /// </summary>
    public sealed class AdvisorDeScenario : IScenario
    {
        private const string TemplateId = "OneHandedSword";
        private const string GermanId = "Deutsch";
        private const int SetupSkill = 250;
        private const int WaitTicks = 180;
        private const int CleanupLoopCap = 5;

        // src/ModuleData/Languages/DE/std_smithingsuite_strings_de.xml: SmithingSuite_Advisor_Close (line 30).
        private const string GermanClose = "Schlie\u00DFen";
        // Same file, SmithingSuite_Advisor_Title (line 22); English literal is "Crafting Advisor".
        private const string GermanTitle = "Schmiedeberater";
        private const string EnglishTitle = "Crafting Advisor";
        // Same file, SmithingSuite_Advisor_GoldAmount (line 31) is "{GOLD} Gold".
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
                    if (mixin != null && mixin.AdvisorAxes.Count == 0)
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

                var opened = new ClickResult();
                foreach (ScenarioStep step in CraftingEntry.Press(root, "SmithingSuiteAdvisorButton", true, opened))
                {
                    yield return step;
                }
                for (int tick = 0; tick < WaitTicks && !mixin.AdvisorIsPopupOpen; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                }

                yield return ScenarioStep.Ticks(3);
                Widget popup = root.FindChild("SmithingSuiteAdvisorPopup", true);
                ctx.Check("popup.present", opened.Clicked && mixin.AdvisorIsPopupOpen && popup != null && popup.IsVisible,
                    "popup open and visible after clicking the trigger button", "open " + mixin.AdvisorIsPopupOpen + ", " + opened.Note);

                string closeText = mixin.AdvisorFooterCloseText;
                ctx.Check("de.close-text", string.Equals(closeText, GermanClose, StringComparison.Ordinal),
                    "footer close button text is '" + GermanClose + "'", "'" + closeText + "'");

                string title = mixin.AdvisorTitleText;
                ctx.Check("de.title-differs-from-english", string.Equals(title, GermanTitle, StringComparison.Ordinal)
                    && !string.Equals(title, EnglishTitle, StringComparison.Ordinal),
                    "popup title is '" + GermanTitle + "', not the English '" + EnglishTitle + "'", "'" + title + "'");

                // WeaponScorer lists SaleValue as the last axis.
                AdvisorAxisItemVM saleRow = mixin.AdvisorAxes.LastOrDefault();
                string sale = saleRow == null ? null : saleRow.ValueText;
                string number = sale != null && sale.EndsWith(GermanGoldSuffix, StringComparison.Ordinal)
                    ? sale.Substring(0, sale.Length - GermanGoldSuffix.Length) : null;
                // Whole digits with the German unit, never "," and never a trailing ".0". The "." thousands separator is
                // only reached for values of 1000 or more, so this check claims the unit and the whole-number format, not
                // the grouping (AdvisorNumberFormatTests covers the grouping per culture).
                bool wholeWithUnit = number != null && Regex.IsMatch(number, @"^\d{1,3}(\.\d{3})*$");
                ctx.Check("de.sale-value-gold-unit", wholeWithUnit,
                    "sale value text is '<whole number> Gold' (no ',' and no trailing '.0')",
                    sale == null ? "no axis rows" : "'" + sale + "'");

                // The two long texts of the explanation slot, in German: first the suggestion, then the effective-damage
                // reason. Suggest Best spends nothing.
                var suggested = new ClickResult();
                foreach (ScenarioStep step in CraftingEntry.Press(root, "AdvisorSuggestButton", true, suggested))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(3);
                for (int tick = 0; tick < WaitTicks && mixin.AdvisorIsBusy; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                }
                ctx.Check("de.suggestion", suggested.Clicked && mixin.LastSuggestion != null && mixin.LastSuggestion.Pieces.Count > 0,
                    "Suggest Best clicked and a suggestion with pieces shown",
                    suggested.Note + ", '" + mixin.AdvisorExplanationText + "'");
                yield return ScenarioStep.Ticks(3);
                GeometryChecks.CheckAdvisorTextInSlot(ctx, "geometry.advisor-text-de", root);

                // Same reason as in AdvisorApplyScenario: the forge scene behind the popup appears late (T-0715).
                yield return ScenarioStep.Ticks(WaitTicks);
                foreach (ScenarioStep step in ctx.Screenshot("advisor-suggestion-de"))
                {
                    yield return step;
                }

                // Effective Damage is the first axis. The hover is raised on the row's view model, so no mouse is needed.
                AdvisorAxisItemVM damageRow = mixin.AdvisorAxes.FirstOrDefault();
                damageRow?.Hint.ExecuteBeginHint();
                yield return ScenarioStep.Ticks(10);
                ctx.Check("de.damage-reason", damageRow != null && !string.IsNullOrEmpty(damageRow.Reason),
                    "the Effective Damage row has a reason for its hover hint", "'" + damageRow?.Reason + "'");
                foreach (ScenarioStep step in ctx.Screenshot("advisor-popup-de"))
                {
                    yield return step;
                }
                damageRow?.Hint.ExecuteEndHint();

                var footerClosed = new ClickResult();
                foreach (ScenarioStep step in CraftingEntry.Press(root, "AdvisorFooterCloseButton", true, footerClosed))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(2);
                ctx.Check("close.footer-button", footerClosed.Clicked && !mixin.AdvisorIsPopupOpen && popup != null && !popup.IsVisible,
                    "popup hidden after clicking AdvisorFooterCloseButton",
                    "open " + mixin.AdvisorIsPopupOpen + ", widget " + (popup == null ? "missing" : popup.IsVisible.ToString()));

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

        private static IEnumerable<ScenarioStep> WaitForMap()
        {
            for (int tick = 0; tick < WaitTicks && !(Game.Current.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState); tick++)
            {
                yield return ScenarioStep.Ticks(1);
            }
        }

        /// <summary>Opens the advisor on a suggestion, checks it stays inside its frame and takes one screenshot.</summary>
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
                if (mixin != null && mixin.AdvisorAxes.Count == 0)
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

            foreach (string button in new[] { "SmithingSuiteAdvisorButton", "AdvisorSuggestButton" })
            {
                var click = new ClickResult();
                foreach (ScenarioStep step in CraftingEntry.Press(root, button, true, click))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(3);
                ctx.Check("32x9." + button + "-" + tag, click.Clicked, button + " clicked", click.Note);
            }

            yield return ScenarioStep.Ticks(WaitTicks);
            GeometryChecks.CheckInside(ctx, "geometry.advisor-32x9-" + tag, root.FindChild("AdvisorPopupContainer", true));
            GeometryChecks.CheckAdvisorClearOfNative(ctx, "geometry.advisor-clear-32x9-" + tag, root);
            GeometryChecks.CheckAdvisorTextInSlot(ctx, "geometry.advisor-text-32x9-" + tag, root);
            foreach (ScenarioStep step in ctx.Screenshot("advisor-32x9-" + tag))
            {
                yield return step;
            }

            mixin.ExecuteCloseAdvisorFooter();
            craftingVm.ExecuteCancel();
            foreach (ScenarioStep step in WaitForMap())
            {
                yield return step;
            }
        }
    }
}
