using System;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using SmithingSuite.Integration;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;

namespace SmithingSuite.UI
{
    /// <summary>
    /// Attaches a <see cref="HoldEnterController"/> to every crafting view model (Slice 18, D7) and detaches it when the view
    /// model is finalized. No bindings, no prefab: the controller is ticked from the submodule.
    /// </summary>
    [ViewModelMixin]
    public sealed class HoldEnterMixin : BaseViewModelMixin<CraftingVM>
    {
        private readonly HoldEnterController _controller;

        public HoldEnterMixin(CraftingVM vm) : base(vm)
        {
            try
            {
                // MCM changes made since the last run take effect when the crafting screen opens (D9).
                SmithingSuiteMcmSettings.Apply();
                _controller = new HoldEnterController(vm);
                HoldEnterController.Attach(_controller);
            }
            catch (Exception ex)
            {
                SmithingLog.Error("HoldEnterMixin: attaching hold Enter failed, Enter stays vanilla - " + ex);
            }
        }

        public override void OnFinalize()
        {
            HoldEnterController.Detach(_controller);
            base.OnFinalize();
        }
    }
}
