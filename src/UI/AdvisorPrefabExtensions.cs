using System.Collections.Generic;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;

namespace SmithingSuite.UI
{
    /// <summary>
    /// Adds the advisor's two buttons to the vanilla crafting screen, as a third row under Undo/Redo.
    ///
    /// XPath anchor: the part tab box in <c>Crafting.xml</c>, found as the parent of its button cluster
    /// <c>ControlButtons</c>. The box itself has no <c>Id</c>; that of the cluster is load-bearing, because the
    /// <c>NavigationScopeTargeter</c> one line above it addresses it by name (<c>ScopeParent="..\ControlButtons"</c>).
    /// Append inserts the fragment as the box's next sibling: it draws right above the box and below everything vanilla
    /// declares later, its popups included. Why it is a plate of its own and not a row inside the box:
    /// see <c>AdvisorButtons.xml</c>.
    ///
    /// If the XPath ever stops matching, UIExtenderEx logs an error and skips this patch while the
    /// vanilla screen keeps loading (AC15), which is why this class carries no fallback of its own.
    /// </summary>
    [PrefabExtension("Crafting", "//Widget[Children/Widget[@Id='ControlButtons']]")]
    public sealed class AdvisorButtonsPrefab : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Append;

        [PrefabExtensionFileName]
        public string AdvisorButtonsFileName => "AdvisorButtons";
    }

    /// <summary>
    /// Adds the "Smithy overview" button to the vanilla crafting screen (SPEC-SLICE10 E2, R-W2/R-W3).
    ///
    /// XPath anchor: <c>//ListPanel[@Id='CharacterSelection']</c> (the smith card, bottom left). Append inserts
    /// the fragment as that node's next sibling, i.e. a child of <c>CraftingScreenWidget</c> that sits before the
    /// vanilla popups in draw order, so the popups stay on top. It is not a child of the list (that would push the
    /// card and break its gamepad scope) and not in <c>RightBottomButtons</c> (visible only in the forging mode).
    /// The fragment positions itself absolutely above the card (see <c>SmithingSuiteOverviewButton.xml</c>).
    ///
    /// A non-matching XPath is logged by UIExtenderEx and skipped; the vanilla screen still loads.
    /// </summary>
    [PrefabExtension("Crafting", "//ListPanel[@Id='CharacterSelection']")]
    public sealed class OverviewButtonPrefab : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Append;

        [PrefabExtensionFileName]
        public string OverviewButtonFileName => "SmithingSuiteOverviewButton";
    }

    /// <summary>
    /// Adds the "Missing for this design" line and the "Refine missing" button above the vanilla material bar
    /// (SPEC-SLICE17 D1/D2/D7). Same anchor and insertion type as <see cref="OverviewButtonPrefab"/> (next sibling of the
    /// smith card, so it draws before the vanilla popups); the fragment positions itself relative to the material bar
    /// (see <c>DesignMissingPanel.xml</c>). A non-matching XPath is logged by UIExtenderEx and skipped.
    /// </summary>
    [PrefabExtension("Crafting", "//ListPanel[@Id='CharacterSelection']")]
    public sealed class DesignMissingPanelPrefab : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Append;

        [PrefabExtensionFileName]
        public string DesignMissingPanelFileName => "DesignMissingPanel";
    }

    /// <summary>
    /// Points the vanilla main action button at <see cref="BulkActionMixin.ExecuteMainActionBulk"/> (Slice 16, D5).
    ///
    /// XPath anchor: <c>//ButtonWidget[@Id='MainActionButtonWidget']</c> in <c>Crafting.xml</c> (1.5.7: Command.Click is
    /// "ExecuteMainAction"). The patch only
    /// sets one attribute; every other binding of the button stays vanilla. A plain click still ends in vanilla's
    /// <c>ExecuteMainAction</c>. If the XPath stops matching, UIExtenderEx logs it and the vanilla button keeps working.
    /// </summary>
    [PrefabExtension("Crafting", "//ButtonWidget[@Id='MainActionButtonWidget']")]
    public sealed class BulkMainActionButtonPrefab : PrefabExtensionSetAttributePatch
    {
        public override List<Attribute> Attributes => new List<Attribute>
        {
            new Attribute("Command.Click", BulkActionMixin.MainActionCommand)
        };
    }

    /// <summary>
    /// The "Shift: up to 5x - Ctrl: as many as possible" tooltip on the main action button (Slice 16, D4): a hint widget
    /// as the last child of the button (draws and hovers on top, takes no clicks). Fragment: <c>SmithingSuiteBulkHint.xml</c>.
    /// </summary>
    [PrefabExtension("Crafting", "//ButtonWidget[@Id='MainActionButtonWidget']/Children")]
    public sealed class BulkHintPrefab : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Child;

        public override int Index => int.MaxValue;

        [PrefabExtensionFileName]
        public string BulkHintFileName => "SmithingSuiteBulkHint";
    }
}
