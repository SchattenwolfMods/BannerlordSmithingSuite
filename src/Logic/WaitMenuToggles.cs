namespace SmithingSuite.Logic
{
    /// <summary>The two switches the town wait menu offers for smithing while waiting.</summary>
    public enum WaitToggle
    {
        Smithing,
        AlsoSmelt
    }

    /// <summary>Where the two switches live: the MCM settings in game, a fake in the tests.</summary>
    public interface IWaitToggleStore
    {
        bool Smithing { get; set; }

        bool AlsoSmelt { get; set; }

        /// <summary>Persists both values; false when nothing could be written.</summary>
        bool Save();
    }

    /// <summary>
    /// Engine-free rules of the wait-menu entries: when they show, what they say and what a click changes. The texts are
    /// raw "{=id}Fallback" strings for a TextObject; the tooltips carry the ids and texts of the MCM hints.
    /// </summary>
    public static class WaitMenuToggles
    {
        /// <summary>
        /// Towns only (castles share the wait menu). The smelt entry shows only while smithing is on. Without settings
        /// (MCM page not registered) there is nothing a click could store, so neither shows.
        /// </summary>
        public static bool IsVisible(WaitToggle which, bool hasSettings, bool inTown, bool smithingOn)
        {
            return hasSettings && inTown && (which == WaitToggle.Smithing || smithingOn);
        }

        public static string Label(WaitToggle which, bool on)
        {
            if (which == WaitToggle.Smithing)
            {
                return on
                    ? "{=SmithingSuite_WaitMenu_SmithingOn}Smithing while waiting: on"
                    : "{=SmithingSuite_WaitMenu_SmithingOff}Smithing while waiting: off";
            }

            return on
                ? "{=SmithingSuite_WaitMenu_AlsoSmeltOn}Also smelt weapons: on"
                : "{=SmithingSuite_WaitMenu_AlsoSmeltOff}Also smelt weapons: off";
        }

        public static string Tooltip(WaitToggle which)
        {
            return which == WaitToggle.Smithing
                ? "{=SmithingSuite_WaitMenu_Smithing_Tip}While you wait in a town, the smiths in your party refine automatically with their stamina every hour, " +
                  "using the same plan as the town menu option 'Smelt and refine automatically'. Towns only. Off by default."
                : "{=SmithingSuite_WaitMenu_AlsoSmelt_Tip}Smelting cannot be undone: the weapons are destroyed for their materials. " +
                  "On: the wait run also smelts weapons, using the rules of the town menu option 'Smelt and refine automatically' and the weapons you left out in the Smithy overview (that list is empty after every load). Off: refine only.";
        }

        /// <summary>
        /// Flips the clicked switch and persists it. Switching smithing on also switches smelting off, whatever was
        /// stored: smelting is irreversible, so from this menu it only runs after its own click. Returns whether it was saved.
        /// </summary>
        public static bool Flip(IWaitToggleStore store, WaitToggle which)
        {
            if (which == WaitToggle.Smithing)
            {
                store.Smithing = !store.Smithing;
                if (store.Smithing)
                {
                    store.AlsoSmelt = false;
                }
            }
            else
            {
                store.AlsoSmelt = !store.AlsoSmelt;
            }

            return store.Save();
        }
    }
}
