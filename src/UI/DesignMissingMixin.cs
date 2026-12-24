using System;
using System.Collections.Generic;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using SmithingSuite.UI.Overview;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace SmithingSuite.UI
{
    /// <summary>
    /// "What this design is missing" line and the "Refine missing" button on the vanilla forging tab (SPEC-SLICE17).
    /// A UIExtenderEx mixin on <see cref="CraftingVM"/> that feeds <c>Prefabs\DesignMissingPanel.xml</c>. The design's
    /// material need is what the red "-n" numbers above the material bar show: <c>PlayerCurrentMaterials[i].ResourceChangeAmount</c>
    /// (negative; vanilla fills it from <c>SmithingModel.GetSmithingCostsForWeaponDesign</c>). The mixin listens to the nine
    /// material items and to <c>IsInCraftingMode</c>. Every change marks the state dirty and raises the property
    /// notifications, and Gauntlet reads the getters back synchronously, so one vanilla refresh (up to 18 changed values)
    /// reads them many times, some on intermediate states. That stays cheap: the design's need is taken from the smithing
    /// model and the stock from the party roster (both identical in every intermediate state, unlike the bar's numbers),
    /// a state with nothing missing returns before any smith is read, and a missing state is planned once per distinct key
    /// (need, stock, reserve; <see cref="DesignPlanCache"/>), i.e. once per real change. Stamina is not in the key: it only
    /// changes together with the stock, and the button plans afresh when clicked.
    ///
    /// Fail-safe like the other mixins: every entry point is wrapped in try/catch and logs; the vanilla screen must keep
    /// working if anything here breaks.
    /// </summary>
    [ViewModelMixin]
    public sealed class DesignMissingMixin : BaseViewModelMixin<CraftingVM>
    {
        private static readonly SmithingConnector Connector = new SmithingConnector();

        private bool _dirty = true;
        private bool _computing;
        private bool _visible;
        private bool _canRefine;
        private string _text = string.Empty;
        private string _hintText = string.Empty;
        private string _disabledHintText = string.Empty;
        private readonly string _buttonText;
        private readonly BasicTooltipViewModel _hint;
        private readonly BasicTooltipViewModel _disabledHint;
        private MaterialStock _cost = new MaterialStock();
        private DesignRefinePlan _plan;
        private readonly DesignPlanCache _cache = new DesignPlanCache();
        private bool _errorLogged;

        public DesignMissingMixin(CraftingVM vm) : base(vm)
        {
            _buttonText = Localized("{=SmithingSuite_DesignMissing_Button}Refine missing");
            _hint = new BasicTooltipViewModel(() => _hintText);
            _disabledHint = new BasicTooltipViewModel(() => _disabledHintText);

            try
            {
                if (vm.PlayerCurrentMaterials != null)
                {
                    foreach (CraftingResourceItemVM item in vm.PlayerCurrentMaterials)
                    {
                        item.PropertyChangedWithIntValue += OnMaterialChanged;
                    }
                }

                vm.PropertyChangedWithBoolValue += OnModeChanged;
            }
            catch (Exception ex)
            {
                SmithingLog.Error("DesignMissingMixin: could not listen to the material bar - " + ex);
            }
        }

        [DataSourceProperty]
        public bool IsDesignMissingVisible
        {
            get { Ensure(); return _visible; }
            set { }
        }

        [DataSourceProperty]
        public string DesignMissingText
        {
            get { Ensure(); return _text; }
            set { }
        }

        [DataSourceProperty]
        public string RefineMissingText
        {
            get { return _buttonText; }
            set { }
        }

        [DataSourceProperty]
        public bool CanRefineMissing
        {
            get { Ensure(); return _canRefine; }
            set { }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel RefineMissingHint
        {
            get { return _hint; }
            set { }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel RefineMissingDisabledHint
        {
            get { return _disabledHint; }
            set { }
        }

        /// <summary>The tooltip texts as the button shows them (for the rig).</summary>
        public string RefineMissingHintText { get { Ensure(); return _hintText; } }

        public string RefineMissingDisabledHintText { get { Ensure(); return _disabledHintText; } }

        private void OnMaterialChanged(object sender, PropertyChangedWithIntValueEventArgs e)
        {
            try
            {
                if (e.PropertyName == "ResourceChangeAmount" || e.PropertyName == "ResourceAmount")
                {
                    MarkDirty();
                }
            }
            catch (Exception ex)
            {
                LogOnce("material change", ex);
            }
        }

        private void OnModeChanged(object sender, PropertyChangedWithBoolValueEventArgs e)
        {
            try
            {
                if (e.PropertyName == "IsInCraftingMode")
                {
                    MarkDirty();
                }
            }
            catch (Exception ex)
            {
                LogOnce("mode change", ex);
            }
        }

        private void MarkDirty()
        {
            _dirty = true;
            OnPropertyChanged(nameof(IsDesignMissingVisible));
            OnPropertyChanged(nameof(DesignMissingText));
            OnPropertyChanged(nameof(CanRefineMissing));
        }

        // A failure that repeats on every refresh is logged once per screen, not 27 times per refresh.
        private void LogOnce(string where, Exception ex)
        {
            if (!_errorLogged)
            {
                _errorLogged = true;
                SmithingLog.Error("DesignMissingMixin: " + where + " failed (logged once) - " + ex);
            }
        }

        // Plans lazily: only when a bound property is read after something changed.
        private void Ensure()
        {
            if (!_dirty || _computing)
            {
                return;
            }

            _computing = true;
            try
            {
                Compute();
            }
            catch (Exception ex)
            {
                _visible = false;
                _canRefine = false;
                _plan = null;
                LogOnce("working out what the design is missing", ex);
            }
            finally
            {
                _dirty = false;
                _computing = false;
            }
        }

        private void Compute()
        {
            _visible = false;
            _canRefine = false;
            _plan = null;
            _text = string.Empty;

            CraftingVM vm = ViewModel;
            if (vm == null || !vm.IsInCraftingMode || vm.PlayerCurrentMaterials == null)
            {
                return;
            }

            // The design's need from the model (what vanilla itself puts on the bar), not from the bar's numbers: those change one by
            // one during a refresh, the model's answer and the party's real stock are the same in every intermediate state. Falls back
            // to the bar when the crafting logic cannot be reached.
            int[] modelCosts = ModelCosts(vm);
            var cost = new MaterialStock();
            foreach (CraftingResourceItemVM item in vm.PlayerCurrentMaterials)
            {
                int material = (int)item.ResourceMaterial;
                int change = modelCosts != null && material < modelCosts.Length ? modelCosts[material] : item.ResourceChangeAmount;
                cost.Set(material, change < 0 ? -change : 0);
            }

            _cost = cost;
            MaterialStock stock = Connector.GetMaterialStock();

            // Nothing missing: done, no smith is read (the common case).
            var key = new System.Text.StringBuilder();
            key.Append(SmithingSuiteConfig.CharcoalReserve);
            key.Append('|').Append(SmithingSuiteConfig.HardwoodReserve).Append('|').Append(SmithingSuiteConfig.OreReserve);
            for (int material = 0; material < MaterialNames.Count; material++)
            {
                key.Append('|').Append(stock.Get(material)).Append(':').Append(cost.Get(material));
            }

            if (!AnyMissing(cost, stock))
            {
                return;
            }

            DesignRefinePlan plan = // Stamina is not in the key on purpose: it changes only together with the stock (a refine, smelt or craft spends both),
            // and a stale stamina in a cached plan is caught by the connector's own re-check when the button runs (the plan is made anew then).
            _cache.GetOrPlan(key.ToString(), () => DesignMissingRunner.PlanNow(Connector, cost));
            if (!plan.HasMissing)
            {
                return;
            }

            _plan = plan;
            _visible = true;
            _canRefine = plan.IsComplete && plan.Actions.Count > 0;
            _text = LineText(plan);
            _hintText = HintText(plan);
            _disabledHintText = _canRefine ? string.Empty : new TextObject(
                    "{=SmithingSuite_DesignMissing_DisabledHint}Cannot refine the missing materials: {WHY}.", null)
                .SetTextVariable("WHY", WhyText(plan)).ToString();
        }

        private static bool AnyMissing(MaterialStock cost, MaterialStock stock)
        {
            for (int material = 0; material < MaterialNames.Count; material++)
            {
                if (stock.Get(material) < cost.Get(material))
                {
                    return true;
                }
            }

            return false;
        }

        private static System.Reflection.FieldInfo s_craftingField;

        // SmithingModel.GetSmithingCostsForWeaponDesign of the design vanilla is showing (CraftingVM._crafting.CurrentWeaponDesign);
        // negative per material. Null when the private field or the design cannot be read.
        private int[] ModelCosts(CraftingVM vm)
        {
            try
            {
                if (s_craftingField == null)
                {
                    s_craftingField = typeof(CraftingVM).GetField("_crafting", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                }

                var crafting = s_craftingField == null ? null : s_craftingField.GetValue(vm) as Crafting;
                if (crafting == null || crafting.CurrentWeaponDesign == null)
                {
                    return null;
                }

                return TaleWorlds.CampaignSystem.Campaign.Current.Models.SmithingModel.GetSmithingCostsForWeaponDesign(crafting.CurrentWeaponDesign);
            }
            catch (Exception ex)
            {
                LogOnce("reading the design cost from the smithing model", ex);
                return null;
            }
        }

        /// <summary>"Missing for this design: 2 Wrought Iron, 1 Charcoal", with the reason after it when refining cannot cover it.</summary>
        internal static string LineText(DesignRefinePlan plan)
        {
            string list = null;
            foreach (KeyValuePair<int, int> missing in plan.MissingList)
            {
                string part = new TextObject("{=SmithingSuite_Overview_Quantity}{COUNT} {NAME}", null)
                    .SetTextVariable("COUNT", missing.Value)
                    .SetTextVariable("NAME", OverviewTextRenderer.MaterialName(missing.Key))
                    .ToString();
                list = list == null
                    ? part
                    : new TextObject("{=SmithingSuite_DesignMissing_Join}{A}, {B}", null).SetTextVariable("A", list).SetTextVariable("B", part).ToString();
            }

            if (plan.IsComplete)
            {
                return new TextObject("{=SmithingSuite_DesignMissing_Line}Missing for this design: {LIST}", null)
                    .SetTextVariable("LIST", list).ToString();
            }

            return new TextObject("{=SmithingSuite_DesignMissing_LineWhy}Missing for this design: {LIST} - {WHY}", null)
                .SetTextVariable("LIST", list)
                .SetTextVariable("WHY", WhyText(plan)).ToString();
        }

        private static string WhyText(DesignRefinePlan plan)
        {
            if (plan.Block == DesignBlockKind.NeedsMaterial)
            {
                string why = new TextObject("{=SmithingSuite_DesignMissing_WhyMaterial}needs {COUNT} more {NAME}", null)
                    .SetTextVariable("COUNT", plan.BlockCount)
                    .SetTextVariable("NAME", OverviewTextRenderer.MaterialName(plan.BlockMaterial)).ToString();
                return plan.AlsoNoStamina
                    ? new TextObject("{=SmithingSuite_DesignMissing_WhyAlsoStamina}{WHY}; not enough stamina for all steps", null).SetTextVariable("WHY", why).ToString()
                    : why;
            }

            if (plan.Block == DesignBlockKind.NoRecipe)
            {
                return Localized("{=SmithingSuite_DesignMissing_WhyRecipe}no smith knows the recipe");
            }

            return Localized("{=SmithingSuite_DesignMissing_WhyStamina}no smith has enough stamina");
        }

        private static string HintText(DesignRefinePlan plan)
        {
            string hint = Localized("{=SmithingSuite_DesignMissing_Hint}Refines exactly what this design is missing, using your smiths' stamina.");
            if (plan.ReserveUsed > 0)
            {
                hint += " " + new TextObject("{=SmithingSuite_DesignMissing_HintReserve}Uses {USED} of your {RESERVE} reserve charcoal.", null)
                    .SetTextVariable("USED", plan.ReserveUsed)
                    .SetTextVariable("RESERVE", plan.Reserve).ToString();
            }

            if (SmithingSuiteConfig.HardwoodReserve > 0 || SmithingSuiteConfig.OreReserve > 0)
            {
                hint += " " + Localized("{=SmithingSuite_DesignMissing_HintIgnored}The Hardwood Reserve and Ore Reserve from the settings file do not apply to this button.");
            }

            return hint;
        }

        /// <summary>The button's command (the attribute registers it in the host view model's command table).</summary>
        [DataSourceMethod]
        public void ExecuteRefineMissing()
        {
            try
            {
                SmithingSuiteMcmSettings.Apply();
                _cache.Clear();
                _dirty = true;
                Ensure();
                DesignRefinePlan plan = _plan;
                ProofLog.Event("UI", "button", "smithingsuite_refine_missing",
                    "result", plan != null && _canRefine ? "clicked" : "denied",
                    "steps", plan == null ? "0" : plan.Actions.Count.ToString(),
                    "reserve_used", plan == null ? "0" : plan.ReserveUsed.ToString());
                if (plan == null || !_canRefine)
                {
                    return;
                }

                if (plan.ReserveUsed > 0 && !SmithingSession.DesignReserveConfirmed)
                {
                    InformationManager.ShowInquiry(new InquiryData(
                        Localized("{=SmithingSuite_DesignMissing_ReserveTitle}Use reserve charcoal?"),
                        new TextObject("{=SmithingSuite_DesignMissing_ReserveText}Refining what this design is missing uses {USED} of your {RESERVE} reserve charcoal (you have {HAVE}). Continue?", null)
                            .SetTextVariable("USED", plan.ReserveUsed)
                            .SetTextVariable("RESERVE", plan.Reserve)
                            .SetTextVariable("HAVE", plan.CharcoalHave).ToString(),
                        true, true,
                        GameTexts.FindText("str_yes").ToString(), GameTexts.FindText("str_no").ToString(),
                        () =>
                        {
                            SmithingSession.DesignReserveConfirmed = true;
                            RunNow();
                        },
                        () => { }));
                    return;
                }

                RunNow();
            }
            catch (Exception ex)
            {
                SmithingLog.Error("DesignMissingMixin: Refine missing failed - " + ex);
            }
        }

        private void RunNow()
        {
            try
            {
                bool ran = DesignMissingRunner.Run(Connector, _cost, new SmithingLogTrace());
                if (ran)
                {
                    CraftingOverviewMixin.RefreshCraftingScreen(ViewModel, true);
                }
            }
            catch (Exception ex)
            {
                SmithingLog.Error("DesignMissingMixin: Refine missing run failed - " + ex);
            }
            finally
            {
                _cache.Clear();
                MarkDirty();
            }
        }

        private static string Localized(string keyedText)
        {
            return new TextObject(keyedText, null).ToString();
        }
    }
}
