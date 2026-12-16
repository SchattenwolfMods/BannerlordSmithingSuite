using System.Collections.Generic;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;

namespace SmithingSuite.UI
{
    /// <summary>
    /// Adds the advisor's trigger button to the vanilla crafting screen's bottom-right control
    /// cluster (SPEC-SLICE4-5.md Slice 5).
    ///
    /// XPath anchor: <c>//ListPanel[@Id='RightBottomButtons']/Children</c> in <c>Crafting.xml</c>.
    /// That <c>Id</c> is load-bearing rather than decorative - the <c>NavigationScopeTargeter</c> one
    /// line above it addresses the panel by name (<c>ScopeParent="..\RightBottomButtons"</c>), so
    /// TaleWorlds cannot rename it without editing the same file in the same breath, and the widget
    /// is a real <c>ListPanel</c>: appending a child adds a stacked row instead of landing on top of
    /// something, which is exactly why this cluster was chosen over the Randomize/History/Undo/Redo
    /// one. That cluster's four buttons are absolutely positioned into a full 2x2 grid (columns at
    /// x=22 and x=81, rows at MarginBottom 85 and 35) inside a 140x470 panel whose remaining vertical
    /// space is 139px, of which the cluster already uses 125 - a fifth 54x40 button there would have
    /// to overlap either the piece-type selector above it or the panel edge below it.
    ///
    /// If the XPath ever stops matching, UIExtenderEx logs an error and skips this patch while the
    /// vanilla screen keeps loading (AC15), which is why this class carries no fallback of its own.
    /// </summary>
    [PrefabExtension("Crafting", "//ListPanel[@Id='RightBottomButtons']/Children")]
    public sealed class AdvisorTriggerButtonPrefab : PrefabExtensionInsertPatch
    {
        // Child, not Append: Append inserts as the matched node's NEXT SIBLING (verified against
        // Bannerlord.UIExtenderEx.Components.PrefabComponent), which would place the button next to
        // the <Children> element rather than inside it. See AdvisorPopupPrefab for the same note.
        public override InsertType Type => InsertType.Child;

        // Beyond any realistic child count, so the button always lands after vanilla's two buttons
        // (InsertAsChild clamps to "after the last existing child"). The list stacks bottom-to-top,
        // so last means topmost.
        public override int Index => int.MaxValue;

        [PrefabExtensionFileName]
        public string TriggerButtonFileName => "AdvisorTriggerButton";
    }

    /// <summary>
    /// Adds the advisor popup to the vanilla crafting screen (SPEC-SLICE4-5.md Slice 5).
    ///
    /// XPath anchor: <c>//CraftingScreenWidget/Children</c> in <c>Crafting.xml</c>. This is the
    /// movie's root widget and its element name is the C# widget class the screen instantiates, so
    /// unlike any <c>Id</c> in the file it cannot be renamed without a matching engine change - the
    /// most stable node the document has. Appending last puts this popup immediately after vanilla's
    /// own popup block (NewCraftedWeapon / CraftingOrder / TemplateSelection / History / Hero), which
    /// is both where popups belong on this screen and what makes it draw above everything else.
    ///
    /// Same fallback story as <see cref="AdvisorTriggerButtonPrefab"/>: a missing XPath is logged and
    /// skipped by UIExtenderEx, and the vanilla screen still loads.
    /// </summary>
    [PrefabExtension("Crafting", "//CraftingScreenWidget/Children")]
    public sealed class AdvisorPopupPrefab : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Child;

        public override int Index => int.MaxValue;

        [PrefabExtensionFileName]
        public string PopupFileName => "AdvisorPopup";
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
