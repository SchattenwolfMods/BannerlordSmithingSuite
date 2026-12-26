using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Helpers;
using SmithingSuite.Config;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;
using Path = System.IO.Path;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Setup, measurement and restore helpers shared by the Slice 7 scenarios (SM-4 charcoal
    /// limit, SM-5 smelt guards). Kept separate from the older scenarios, which carry their own
    /// private copies, so those stay untouched.
    /// </summary>
    internal static class SmeltScenarioSupport
    {
        // Same slot range SmithingConnector.GetMaterialStock reads: CraftingMaterials IronOre(0) .. Charcoal(8).
        public const int CraftingMaterialCount = 9;
        public const int WoodOrdinal = (int)CraftingMaterials.Wood;
        public const int CharcoalOrdinal = (int)CraftingMaterials.Charcoal;

        public static HashSet<ItemObject> GetCraftingMaterials(SmithingModel smithingModel)
        {
            var materials = new HashSet<ItemObject>();
            for (int ordinal = 0; ordinal < CraftingMaterialCount; ordinal++)
            {
                ItemObject material = smithingModel.GetCraftingMaterialItem((CraftingMaterials)ordinal);
                if (material != null)
                {
                    materials.Add(material);
                }
            }

            return materials;
        }

        public static List<Hero> GetSmiths()
        {
            return CraftingHelper.GetAvailableHeroesForCrafting().Where(h => h != null).ToList();
        }

        /// <summary>
        /// Runs SmithingRun.Execute directly (no window or message plumbing), with the
        /// exact run options the overview window uses (including the MCM -> config bridge of the value limit).
        /// </summary>
        public static RunReport Run(ISmithingConnector connector, ISmithingTrace trace)
        {
            SmithingLog.BeginRun("TestRig");
            try
            {
                return SmithingRun.Execute(connector, SmithingBehavior.CreateRunOptions(), trace ?? new SmithingLogTrace());
            }
            finally
            {
                SmithingLog.EndRun();
            }
        }

        public static int SumSmelted(RunReport report)
        {
            return report.Entries.Sum(entry => entry.Smelted);
        }

        public static int SumRefined(RunReport report)
        {
            return report.Entries.Sum(entry => entry.Refined);
        }

        /// <summary>
        /// The inventory lock key, in the convention SmithingConnector.BuildLockKey uses (proven by
        /// the shipping AutoTrader): item id, with the modifier id appended without a separator.
        /// </summary>
        public static string LockKey(ItemObject item, ItemModifier modifier)
        {
            return modifier == null ? item.StringId : item.StringId + modifier.StringId;
        }

        public static HashSet<string> GetLockedKeys()
        {
            IEnumerable<string> locks = Campaign.Current.GetCampaignBehavior<IViewDataTracker>()?.GetInventoryLocks();
            return locks == null ? new HashSet<string>() : new HashSet<string>(locks);
        }

        /// <summary>
        /// Every registered weapon an ordinary smelt would accept, in object-manager order (stable
        /// for a game version, so the pick is deterministic): it is ready, not unique, sold by merchants (the mod keeps the others), has a WeaponDesign, is not
        /// player-made, is not locked in the save, costs exactly one charcoal per smelt and passes
        /// <paramref name="filter"/>. The charcoal delta and every other material are read from
        /// the vanilla smithing model, not assumed.
        /// </summary>
        public static List<ItemObject> FindOrdinaryWeapons(SmithingModel smithingModel, Func<ItemObject, int[], bool> filter)
        {
            HashSet<string> locked = GetLockedKeys();
            var weapons = new List<ItemObject>();
            foreach (ItemObject item in MBObjectManager.Instance.GetObjectTypeList<ItemObject>())
            {
                // Not ready / unique items are skipped: half-initialised or story items are no
                // stand-in for "ordinary loot".
                if (item == null || !item.IsReady || item.IsUniqueItem || item.NotMerchandise || item.WeaponDesign == null
                    || item.IsCraftedByPlayer || locked.Contains(item.StringId))
                {
                    continue;
                }

                int[] output = smithingModel.GetSmeltingOutputForItem(item);
                if (output == null || output.Length < CraftingMaterialCount || output[CharcoalOrdinal] != -1)
                {
                    continue;
                }

                if (filter == null || filter(item, output))
                {
                    weapons.Add(item);
                }
            }

            return weapons;
        }

        public static int CountStack(ItemRoster roster, ItemObject item, ItemModifier modifier)
        {
            int count = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                EquipmentElement element = roster[i].EquipmentElement;
                if (element.Item == item && element.ItemModifier == modifier)
                {
                    count += roster[i].Amount;
                }
            }

            return count;
        }

        /// <summary>Every stack of the item, whatever its modifier.</summary>
        public static int CountItem(ItemRoster roster, ItemObject item)
        {
            int count = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                if (roster[i].EquipmentElement.Item == item)
                {
                    count += roster[i].Amount;
                }
            }

            return count;
        }

        public static int CountSmeltables(ItemRoster roster)
        {
            int count = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                ItemObject item = roster[i].EquipmentElement.Item;
                if (item != null && item.WeaponDesign != null)
                {
                    count += roster[i].Amount;
                }
            }

            return count;
        }

        public static ItemModifier FindFineModifier()
        {
            return MBObjectManager.Instance.GetObjectTypeList<ItemModifier>()
                .FirstOrDefault(modifier => modifier != null && modifier.ItemQuality == ItemQuality.Fine);
        }

        /// <summary>A Fine-or-better modifier other than <paramref name="other"/>, so both can be listed as separate stacks of one item.</summary>
        public static ItemModifier FindOtherFineOrBetterModifier(ItemModifier other)
        {
            return MBObjectManager.Instance.GetObjectTypeList<ItemModifier>()
                .FirstOrDefault(modifier => modifier != null && modifier != other && modifier.ItemQuality >= ItemQuality.Fine);
        }

        /// <summary>
        /// Runs one restore step of a scenario's finally block on its own, so a step that throws
        /// does not skip the ones after it; the failure is reported as a failed check
        /// "restore.&lt;name&gt;" instead of escaping.
        /// </summary>
        public static void RestoreStep(IScenarioContext ctx, string name, Action restore)
        {
            try
            {
                restore();
            }
            catch (Exception ex)
            {
                ctx.Check("restore." + name, false, "restored without error", ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    /// <summary>
    /// Pins the refine settings of Slices 15 and 19 (Balanced Refining, Charcoal Reserve, Tier Curve, Hardwood Reserve)
    /// to the behaviour before them (highest tier first, reserve 0, no curve, no Hardwood reserve), so a scenario written
    /// for that behaviour keeps testing exactly what it tested; smith-while-waiting is off and smelting not paused.
    /// These values live in the settings file, so they are set on <see cref="SmithingSuiteConfig"/> only (MCM does not
    /// hold them any more) and nothing is written to disk. <see cref="Pin"/> when setting up, <see cref="Restore"/> in
    /// the restore path; restoring an unpinned pin just writes the starting values back.
    /// </summary>
    internal sealed class RefinePolicyPin
    {
        private readonly bool _balancedBefore = SmithingSuiteConfig.RefineBalanced;
        private readonly int _reserveBefore = SmithingSuiteConfig.CharcoalReserve;
        private readonly int _curveBefore = SmithingSuiteConfig.TierCurvePercent;
        private readonly int _hardwoodBefore = SmithingSuiteConfig.HardwoodReserve;
        private readonly int _oreBefore = SmithingSuiteConfig.OreReserve;
        private readonly bool _waitEnabledBefore = SmithingSuiteConfig.WaitSmithingEnabled;
        private readonly bool _waitSmeltBefore = SmithingSuiteConfig.WaitSmithingAlsoSmelt;
        private readonly int _waitKeepBefore = SmithingSuiteConfig.WaitSmithingKeepStamina;
        private readonly bool _pausedBefore = SmithingSuiteConfig.SmeltingPaused;
        private readonly bool _allPausedBefore = SmithingSuiteConfig.AutomationPaused;

        public void Pin()
        {
            SmithingSuiteConfig.RefineBalanced = false;
            SmithingSuiteConfig.CharcoalReserve = 0;
            SmithingSuiteConfig.TierCurvePercent = 100;
            SmithingSuiteConfig.HardwoodReserve = 0;
            SmithingSuiteConfig.OreReserve = 0;
            SmithingSuiteConfig.WaitSmithingEnabled = false;
            SmithingSuiteConfig.WaitSmithingAlsoSmelt = false;
            SmithingSuiteConfig.WaitSmithingKeepStamina = 0;
            SmithingSuiteConfig.SmeltingPaused = false;
            SmithingSuiteConfig.AutomationPaused = false;
        }

        public void Restore()
        {
            SmithingSuiteConfig.RefineBalanced = _balancedBefore;
            SmithingSuiteConfig.CharcoalReserve = _reserveBefore;
            SmithingSuiteConfig.TierCurvePercent = _curveBefore;
            SmithingSuiteConfig.HardwoodReserve = _hardwoodBefore;
            SmithingSuiteConfig.OreReserve = _oreBefore;
            SmithingSuiteConfig.WaitSmithingEnabled = _waitEnabledBefore;
            SmithingSuiteConfig.WaitSmithingAlsoSmelt = _waitSmeltBefore;
            SmithingSuiteConfig.WaitSmithingKeepStamina = _waitKeepBefore;
            SmithingSuiteConfig.SmeltingPaused = _pausedBefore;
            SmithingSuiteConfig.AutomationPaused = _allPausedBefore;
        }
    }

    /// <summary>
    /// Keeps a scenario's in-game changes (slider, wait menu entries) out of the player's settings file: while active,
    /// <see cref="UserSettings.SetInGame"/> writes into a fresh temp folder. The mod has no public switch for this, so
    /// the loaded file behind <see cref="UserSettings"/> is swapped by reflection and put back by <see cref="Restore"/>.
    /// A scenario must not click anything that stores a setting unless <see cref="Active"/> is true.
    /// </summary>
    internal sealed class SettingsFileSandbox
    {
        private static readonly FieldInfo FileField = typeof(UserSettings).GetField("_file", BindingFlags.NonPublic | BindingFlags.Static);

        private readonly string _directory;
        private readonly object _before;

        private SettingsFileSandbox(string directory, object before)
        {
            _directory = directory;
            _before = before;
            Active = true;
        }

        public bool Active { get; private set; }

        /// <summary>The file in the temp folder that takes the values stored in game.</summary>
        public string InGamePath => Path.Combine(_directory, "SchattenwolfMods", SmithingSuiteUserSettings.ModuleId + ".ingame.json");

        /// <summary>Null when the field is gone: then nothing that stores a setting may be clicked.</summary>
        public static SettingsFileSandbox Start(IScenarioContext ctx)
        {
            ctx.Check("setup.settings-sandbox", FileField != null, "UserSettings._file found", FileField != null ? "ok" : "missing");
            if (FileField == null)
            {
                return null;
            }

            string directory = Path.Combine(Path.GetTempPath(), "smithingsuite-rig-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            UserConfigFile file = UserConfigFile.Load(directory, SmithingSuiteUserSettings.ModuleId,
                SmithingSuiteUserSettings.Keys(text => text), null);
            var sandbox = new SettingsFileSandbox(directory, FileField.GetValue(null));
            FileField.SetValue(null, file);
            return sandbox;
        }

        public void Restore()
        {
            if (!Active)
            {
                return;
            }

            FileField.SetValue(null, _before);
            Active = false;
            Directory.Delete(_directory, true);
        }
    }

    /// <summary>
    /// Takes every smeltable weapon and every crafting material out of the party roster, so a
    /// scenario starts from exactly the stock it puts in, and puts the original stock back
    /// afterwards (whatever the scenario added or produced is removed first). Unlike SM-2 this does
    /// not leave the roster emptied for good.
    /// </summary>
    internal sealed class SmithingInputStash
    {
        private readonly ItemRoster _roster;
        private readonly HashSet<ItemObject> _materials;
        private readonly List<KeyValuePair<EquipmentElement, int>> _stashed = new List<KeyValuePair<EquipmentElement, int>>();
        private bool _restored;

        public SmithingInputStash(ItemRoster roster, HashSet<ItemObject> materials)
        {
            _roster = roster;
            _materials = materials;
            _stashed.AddRange(RemoveAll());
        }

        public int StashedCount => _stashed.Sum(entry => entry.Value);

        /// <summary>Removes the scenario's own smithing inputs again, without restoring yet.</summary>
        public int Clear()
        {
            return RemoveAll().Sum(entry => entry.Value);
        }

        /// <summary>Idempotent, so it can sit in a finally block after an explicit call.</summary>
        public void Restore()
        {
            if (_restored)
            {
                return;
            }

            _restored = true;
            RemoveAll();
            foreach (KeyValuePair<EquipmentElement, int> entry in _stashed)
            {
                _roster.AddToCounts(entry.Key, entry.Value);
            }
        }

        public int CountLeft()
        {
            int count = 0;
            for (int i = 0; i < _roster.Count; i++)
            {
                if (IsSmithingInput(_roster[i].EquipmentElement.Item))
                {
                    count += _roster[i].Amount;
                }
            }

            return count;
        }

        private List<KeyValuePair<EquipmentElement, int>> RemoveAll()
        {
            var removed = new List<KeyValuePair<EquipmentElement, int>>();
            // Backwards: AddToCounts fills the slot of a stack that drops to 0 with the roster's last
            // element, which a forward loop would then skip (same as SM-2).
            for (int i = _roster.Count - 1; i >= 0; i--)
            {
                ItemRosterElement element = _roster[i];
                if (IsSmithingInput(element.EquipmentElement.Item) && element.Amount > 0)
                {
                    removed.Add(new KeyValuePair<EquipmentElement, int>(element.EquipmentElement, element.Amount));
                    _roster.AddToCounts(element.EquipmentElement, -element.Amount);
                }
            }

            return removed;
        }

        private bool IsSmithingInput(ItemObject item)
        {
            return item != null && (item.WeaponDesign != null || _materials.Contains(item));
        }
    }

    /// <summary>
    /// Deterministic stamina: the main hero at max, every other smith at 0, so exactly one smith
    /// acts and the expected values only depend on that hero's vanilla costs and formulas. The
    /// original stamina of every smith is restored afterwards.
    /// </summary>
    internal sealed class SoloSmithStamina
    {
        private readonly ICraftingCampaignBehavior _crafting;
        private readonly Dictionary<Hero, int> _before;

        public SoloSmithStamina(ICraftingCampaignBehavior crafting, List<Hero> smiths)
        {
            _crafting = crafting;
            _before = smiths.ToDictionary(h => h, h => crafting.GetHeroCraftingStamina(h));
        }

        public void Apply(Hero soloSmith)
        {
            foreach (Hero hero in _before.Keys)
            {
                _crafting.SetHeroCraftingStamina(hero, hero == soloSmith ? _crafting.GetMaxHeroCraftingStamina(hero) : 0);
            }
        }

        public void Restore()
        {
            foreach (KeyValuePair<Hero, int> entry in _before)
            {
                _crafting.SetHeroCraftingStamina(entry.Key, entry.Value);
            }
        }
    }

    /// <summary>
    /// One executed connector action as the scenario observed it from the live party roster.
    /// </summary>
    internal sealed class ObservedAction
    {
        public bool IsSmelt { get; set; }
        public string HeroId { get; set; }

        /// <summary>Stack key for a smelt, "[index]" for a refine.</summary>
        public string Target { get; set; }

        public bool Succeeded { get; set; }
        public int CharcoalBefore { get; set; }
        public int CharcoalAfter { get; set; }
        public int WoodBefore { get; set; }
        public int WoodAfter { get; set; }

        /// <summary>
        /// The value of <see cref="RecordingConnector.StaminaProbe"/> right before the action ran,
        /// or null when no probe is set.
        /// </summary>
        public int? ProbedStaminaBefore { get; set; }

        public int CharcoalDelta => CharcoalAfter - CharcoalBefore;
        public int WoodDelta => WoodAfter - WoodBefore;

        public override string ToString()
        {
            return (IsSmelt ? "smelt " : "refine ") + HeroId + " -> " + Target + (Succeeded ? " OK" : " FAIL")
                + " charcoal " + CharcoalBefore + "->" + CharcoalAfter + ", wood " + WoodBefore + "->" + WoodAfter;
        }
    }

    /// <summary>
    /// Wraps the real <see cref="SmithingConnector"/> and records, around every executed smelt and
    /// refine, the live charcoal and wood counts read straight from the party roster (not through
    /// the connector). Pure pass-through otherwise, so the run behaves exactly like the menu run.
    /// This is what lets SM-4 prove "no smelt without charcoal" per action: the roster removes a
    /// stack that would go below 0, so a smelt paid with missing charcoal would show up as a
    /// charcoal change of 0 instead of the model's -1.
    /// </summary>
    internal sealed class RecordingConnector : ISmithingConnector
    {
        private readonly ISmithingConnector _inner = new SmithingConnector();
        private readonly ItemRoster _roster;
        private readonly ItemObject _charcoal;
        private readonly ItemObject _wood;

        public RecordingConnector(ItemRoster roster, SmithingModel smithingModel)
        {
            _roster = roster;
            _charcoal = smithingModel.GetCraftingMaterialItem(CraftingMaterials.Charcoal);
            _wood = smithingModel.GetCraftingMaterialItem(CraftingMaterials.Wood);
        }

        public List<ObservedAction> Actions { get; } = new List<ObservedAction>();

        /// <summary>
        /// Optional: read right before every executed action and stored in
        /// <see cref="ObservedAction.ProbedStaminaBefore"/> (e.g. one hero's live stamina), so a
        /// scenario can see what a phase of the replayed plan had spent at its boundary.
        /// </summary>
        public Func<int> StaminaProbe { get; set; }

        public IReadOnlyList<SmithSnapshot> GetSmiths()
        {
            return _inner.GetSmiths();
        }

        public IReadOnlyList<SmeltCandidate> GetSmeltCandidates()
        {
            return _inner.GetSmeltCandidates();
        }

        public MaterialStock GetMaterialStock()
        {
            return _inner.GetMaterialStock();
        }

        public bool ExecuteSmelt(string heroId, string stackKey)
        {
            return Observe(true, heroId, stackKey, () => _inner.ExecuteSmelt(heroId, stackKey));
        }

        public bool ExecuteRefine(string heroId, int formulaIndex)
        {
            return Observe(false, heroId, "[" + formulaIndex + "]", () => _inner.ExecuteRefine(heroId, formulaIndex));
        }

        public void Report(string message, ReportTone tone = ReportTone.Neutral)
        {
            _inner.Report(message, tone);
        }

        private bool Observe(bool isSmelt, string heroId, string target, Func<bool> execute)
        {
            var action = new ObservedAction
            {
                IsSmelt = isSmelt,
                HeroId = heroId,
                Target = target,
                CharcoalBefore = SmeltScenarioSupport.CountItem(_roster, _charcoal),
                WoodBefore = SmeltScenarioSupport.CountItem(_roster, _wood),
                ProbedStaminaBefore = StaminaProbe?.Invoke()
            };

            action.Succeeded = execute();
            action.CharcoalAfter = SmeltScenarioSupport.CountItem(_roster, _charcoal);
            action.WoodAfter = SmeltScenarioSupport.CountItem(_roster, _wood);
            Actions.Add(action);
            return action.Succeeded;
        }
    }
}
