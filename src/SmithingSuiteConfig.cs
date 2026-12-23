namespace SmithingSuite
{
    /// <summary>
    /// Diagnostics configuration for in-game testing, mirroring AutoTraderConfig's shape as a
    /// plain static holder. Slice 6 will bridge these into MCM v5 (Options -> Mod Options);
    /// until then they are code defaults only - there is no XML persistence yet.
    /// </summary>
    public static class SmithingSuiteConfig
    {
        /// <summary>
        /// When true, <see cref="Integration.SmithingLog"/> writes a detailed per-phase trace to
        /// the log file (smith pools, candidates, plans, execution results). Default OFF for
        /// release - see Integration.SmithingLog for the file location.
        /// </summary>
        public static bool VerboseLogging { get; set; } = false;

        /// <summary>
        /// When true, <see cref="Integration.ProofLog"/> writes the proof lines (RUN, SMELT, REFINE, RUN-END, DAY,
        /// UI, SLIDER, ADVISOR): what is needed to show from the log that a feature worked. Independent of
        /// <see cref="VerboseLogging"/>; errors and the session header are always written. Default ON in dev and rig
        /// builds, OFF in a public release build (<see cref="Logic.BuildDefaults.ProofLogDefault"/>).
        /// </summary>
        public static bool ProofLog { get; set; } = Logic.BuildDefaults.ProofLogDefault;

        /// <summary>
        /// When true, <see cref="Integration.SmithingLog"/> also posts short phase messages to
        /// the in-game message log, in addition to the existing per-hero Report(...) messages.
        /// Default OFF for release.
        /// </summary>
        public static bool LogToScreen { get; set; } = false;

        /// <summary>
        /// Percentage of a smith's crafting stamina the SMELT phase is allowed to plan against;
        /// the remainder is left untouched for the REFINE phase's fresh snapshot. Fixes the
        /// Slice 6 finding that smelting ran first against an essentially unlimited candidate
        /// list and consumed every point of stamina, leaving refining only the integer-division
        /// remainder (0 capacity in 60 of 70 observed smith-phases in the first in-game run).
        /// Set to 50 (the user's "50/50 is good" decision, 2026-07-26) after that run. Read
        /// through <see cref="Integration.SmithingBehavior"/>, clamped to [0, 100] at the read
        /// site so an out-of-range value (e.g. from a bad save or future MCM input) cannot break
        /// planning. Slice 6's MCM will expose this as "Production: SmeltStaminaSharePercent".
        /// </summary>
        public static int SmeltStaminaSharePercent { get; set; } = 50;

        /// <summary>
        /// Stacks whose base item value is at or above this are never smelted; 0 switches the
        /// limit off (SPEC-SLICE7 D3, default off). Bridged from MCM
        /// "Production: Max Smelt Value" and passed to the run as
        /// <see cref="Logic.SmeltGuardRules.MaxSmeltValue"/> by <see cref="Integration.SmithingBehavior"/>.
        /// </summary>
        public static int MaxSmeltValue { get; set; } = 0;

        /// <summary>
        /// Stacks of this modifier quality or better are never smelted by the mod (default Masterwork). Bridged from MCM
        /// "Production: Protect from smelting: quality".
        /// </summary>
        public static Logic.SmeltQualityProtection ProtectFromQuality { get; set; } = Logic.SmeltGuardRules.DefaultQualityProtection;

        /// <summary>Weapons the player smithed are never smelted by the mod. MCM "Production: Keep my own crafted weapons".</summary>
        public static bool KeepCraftedWeapons { get; set; } = true;

        /// <summary>
        /// Refine goal (SPEC-SLICE15 D1): true = Balanced (default; lowest iron tier below its target first),
        /// false = Highest tier (the behaviour before Slice 15). Bridged from MCM "Production: Balanced Refining".
        /// </summary>
        public static bool RefineBalanced { get; set; } = true;

        /// <summary>Bars wanted per iron tier Iron1..Iron6 when <see cref="RefineBalanced"/> (D2). MCM "Target Bars per Tier".</summary>
        public static int TargetBarsPerTier { get; set; } = 10;

        /// <summary>Charcoal no automatic action takes the stock below, in both goals (D3); 0 = just in time. MCM "Charcoal Reserve".</summary>
        public static int CharcoalReserve { get; set; } = 5;

        /// <summary>Percent of the lower tier's target each iron tier keeps (SPEC-SLICE19); 100 = flat. MCM "Tier Curve (% of lower tier)".</summary>
        public static int TierCurvePercent { get; set; } = 100;

        /// <summary>Hardwood no automatic action or bulk refine step takes the stock below, in both goals (SPEC-SLICE19); wins over the charcoal reserve. MCM "Hardwood Reserve".</summary>
        public static int HardwoodReserve { get; set; } = 0;

        /// <summary>Iron ore no automatic action or bulk refine step takes the stock below, in both goals (Slice 20). MCM "Ore Reserve".</summary>
        public static int OreReserve { get; set; } = 0;

        /// <summary>When true, smiths in the party refine automatically every in-game hour while the player waits in a town. Off by default. MCM "Smith While Waiting".</summary>
        public static bool WaitSmithingEnabled { get; set; } = false;

        /// <summary>When true, the wait run also smelts weapons (irreversible); false = refine only. MCM "Also Smelt While Waiting".</summary>
        public static bool WaitSmithingAlsoSmelt { get; set; } = false;

        /// <summary>Crafting stamina each smith keeps for manual smithing during the wait run (0..100). MCM "Keep Stamina for Manual Smithing".</summary>
        public static int WaitSmithingKeepStamina { get; set; } = 0;

        /// <summary>
        /// When true, holding Enter on the smithing screen repeats smelting, refining or crafting (SPEC-SLICE18 D9); false keeps
        /// Enter exactly vanilla. Read by <see cref="UI.HoldEnterController"/> on every tick (the mixin only attaches it). MCM "General: Hold Enter to repeat".
        /// </summary>
        public static bool HoldEnterRepeat { get; set; } = true;

        /// <summary>
        /// When true, <see cref="Integration.TravelStaminaBehavior"/> tops up the player party's
        /// heroes' crafting stamina every in-game hour while they are travelling (outside any
        /// settlement) - vanilla only regenerates this stamina for heroes standing in a
        /// settlement. This is the mod's FIRST deliberate departure from vanilla economics (every
        /// earlier slice deliberately avoided changing them); the user found the vanilla
        /// restriction unmotivated ("Stamina sollte auch generiert werden, wenn man von A nach B
        /// reist") and asked for it, on the explicit condition that it stays switchable - see
        /// SPEC-SLICE6.md section C. Default ON per the user's request (2026-07-26). Slice 6's
        /// MCM will expose this as "Travel: TravelStaminaEnabled".
        /// </summary>
        public static bool TravelStaminaEnabled { get; set; } = true;

        /// <summary>
        /// Multiplier applied to the vanilla-mirrored hourly recovery rate granted while
        /// travelling (see <see cref="TravelStaminaEnabled"/>). 1.0 (default) means travelling
        /// recovers stamina at exactly the same rate resting in a settlement does; values above
        /// or below that scale the balance change up or down without touching the underlying
        /// formula. Read through <see cref="Integration.TravelStaminaBehavior"/>. Slice 6's MCM
        /// will expose this as "Travel: TravelStaminaMultiplier" (0.0-2.0).
        /// </summary>
        public static float TravelStaminaMultiplier { get; set; } = 1.0f;

        /// <summary>
        /// Hard cap on <see cref="Advisor.IDesignEvaluator.Evaluate"/> calls per
        /// <see cref="Advisor.DesignOptimizer.Optimize"/> search - see
        /// <see cref="Advisor.OptimizerOptions.EvaluationBudget"/>. Not yet read by any caller
        /// (the advisor's inline UI is Slice 5 TODOs 10-12, out of scope here); Slice 6 only
        /// exposes it in MCM ahead of that UI so the value is already user-configurable and the
        /// two land in the same change. Default 500 is a middle ground against the search sizes
        /// exercised by <c>DesignOptimizerTests</c> (100-200 for typical cases).
        /// </summary>
        public static int AdvisorEvaluationBudget { get; set; } = 500;

        /// <summary>
        /// Hard wall-clock cap, in milliseconds, on one <see cref="Advisor.DesignOptimizer.Optimize"/>
        /// search - bridged into <see cref="Advisor.OptimizerOptions.ShouldAbort"/> by
        /// <c>WeaponDesignAdvisorMixin.ExecuteSuggestBest</c>, the only caller allowed to own the
        /// <see cref="System.Diagnostics.Stopwatch"/> that measures it.
        ///
        /// Exists because <see cref="AdvisorEvaluationBudget"/> alone cannot bound wall time: each
        /// evaluation is a real <c>Crafting.GenerateItem</c> engine call, "orders of magnitude
        /// slower than comparing scores" (SPEC-SLICE4-5.md), and its per-call cost is unknown and
        /// machine-dependent - several hundred synchronous engine calls on the render thread is a
        /// visible freeze no count budget alone can prevent. Default 50ms is roughly three frames
        /// at 60fps - a hitch, not a freeze. When the search aborts on this clock rather than
        /// converging or exhausting the count budget, it returns the best design found so far,
        /// labelled as such via <see cref="Advisor.OptimizationResult.BudgetExhausted"/>.
        /// </summary>
        public static int AdvisorTimeBudgetMs { get; set; } = 50;
    }
}
