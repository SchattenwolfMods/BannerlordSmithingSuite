namespace SmithingSuite.Logic
{
    /// <summary>Why a wait tick did not run; <see cref="None"/> when it did.</summary>
    public enum WaitSkipReason
    {
        None,
        Off,
        NotWaiting,
        NotInTown,
        CannotCraft,
        Siege,
        Screen,
        SelfDisabled
    }

    public static class WaitSkipReasonExtensions
    {
        /// <summary>
        /// The reason means the wait is over or was left (not waiting / not in the town wait menu, not in a town), so the
        /// pending summary must be reported now. Screen, CannotCraft, Siege, SelfDisabled are transient and keep the wait.
        /// </summary>
        public static bool EndsWait(this WaitSkipReason reason)
        {
            return reason == WaitSkipReason.NotWaiting || reason == WaitSkipReason.NotInTown;
        }
    }

    /// <summary>The engine facts the gate decides on, read by the behavior once per hourly tick. Immutable.</summary>
    public sealed class WaitGateInput
    {
        /// <summary>The MCM toggle.</summary>
        public bool Enabled { get; }

        /// <summary>The player encounter reports IsPlayerWaiting.</summary>
        public bool IsPlayerWaiting { get; }

        /// <summary>The current menu is town_wait_menus and its wait is active.</summary>
        public bool InTownWaitMenu { get; }

        /// <summary>The main party's current settlement is a town (castles and villages are out).</summary>
        public bool InTown { get; }

        /// <summary>The settlement access model allows crafting.</summary>
        public bool CanCraft { get; }

        public bool UnderSiege { get; }

        /// <summary>Any non-map game state (inventory, crafting, overview ...) is active.</summary>
        public bool InventoryOrCraftingScreenOpen { get; }

        /// <summary>The fail-safe switched the feature off for this session.</summary>
        public bool SelfDisabled { get; }

        public WaitGateInput(bool enabled, bool isPlayerWaiting, bool inTownWaitMenu, bool inTown, bool canCraft,
            bool underSiege, bool inventoryOrCraftingScreenOpen, bool selfDisabled)
        {
            Enabled = enabled;
            IsPlayerWaiting = isPlayerWaiting;
            InTownWaitMenu = inTownWaitMenu;
            InTown = inTown;
            CanCraft = canCraft;
            UnderSiege = underSiege;
            InventoryOrCraftingScreenOpen = inventoryOrCraftingScreenOpen;
            SelfDisabled = selfDisabled;
        }
    }

    public sealed class WaitGateDecision
    {
        public bool Run { get; }
        public WaitSkipReason Reason { get; }

        public WaitGateDecision(bool run, WaitSkipReason reason)
        {
            Run = run;
            Reason = reason;
        }
    }

    /// <summary>
    /// Engine-free gate of the smithing-while-waiting tick. The first failing check wins, in this fixed order:
    /// Off (toggle), NotWaiting (player not waiting, or not in the active town wait menu), NotInTown, CannotCraft,
    /// Siege, Screen (a non-map state is open), SelfDisabled (fail-safe tripped). All pass: Run with reason None.
    /// </summary>
    public static class WaitSmithingGate
    {
        public static WaitGateDecision Decide(WaitGateInput input)
        {
            if (!input.Enabled)
            {
                return Skip(WaitSkipReason.Off);
            }

            if (!input.IsPlayerWaiting || !input.InTownWaitMenu)
            {
                return Skip(WaitSkipReason.NotWaiting);
            }

            if (!input.InTown)
            {
                return Skip(WaitSkipReason.NotInTown);
            }

            if (!input.CanCraft)
            {
                return Skip(WaitSkipReason.CannotCraft);
            }

            if (input.UnderSiege)
            {
                return Skip(WaitSkipReason.Siege);
            }

            if (input.InventoryOrCraftingScreenOpen)
            {
                return Skip(WaitSkipReason.Screen);
            }

            if (input.SelfDisabled)
            {
                return Skip(WaitSkipReason.SelfDisabled);
            }

            return new WaitGateDecision(true, WaitSkipReason.None);
        }

        private static WaitGateDecision Skip(WaitSkipReason reason)
        {
            return new WaitGateDecision(false, reason);
        }
    }
}
