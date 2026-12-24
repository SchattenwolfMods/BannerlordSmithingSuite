using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SmithingSuite.Advisor;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CraftingSystem;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// The real <see cref="IDesignEvaluator"/> (Slice 5, SPEC-SLICE4-5.md TODO 9): builds the actual
    /// crafted item via <c>Crafting.GenerateItem</c> - the same call the vanilla crafting screen uses
    /// for its live preview - and reads the engine-computed stats back into the engine-free
    /// <see cref="WeaponStats"/> the Advisor scores. This is the ONLY class that lets the search seam
    /// (<see cref="IDesignEvaluator"/>) touch a TaleWorlds API; <c>Advisor/*.cs</c> stays engine-free.
    ///
    /// CONTRACT (this runs inside a live campaign, inside <see cref="DesignSearch"/>): a design that cannot be
    /// built - missing template, unknown piece id, an incomplete design the engine could not fill in - is
    /// <see cref="UnusableEvaluation"/>: zeroed stats with <see cref="int.MaxValue"/> difficulty, never a
    /// legal answer. An unexpected exception is logged and passed on: the search counts it, so a search in
    /// which every evaluation throws reports a failure instead of "nothing found". Failures are logged at
    /// most once per search, so a broken search does not spam the log.
    /// </summary>
    public sealed class EngineDesignEvaluator : IDesignEvaluator
    {
        // Mirrors TaleWorlds.Core.CraftingPiece.PieceTypes.NumberOfPieceTypes (Blade/Guard/Handle/
        // Pommel) - see DesignPiece.PieceType's doc for why the Advisor layer keeps this as a plain
        // int rather than referencing the engine enum.
        private const int PieceTypeCount = 4;

        private static readonly WeaponStats ZeroStats = new WeaponStats(
            0f, 0f, DamageKind.Cut, 0f, 0f, DamageKind.Cut, 0f, 0f, 0f, 0, 0);

        // A design the search can never select (its difficulty is above any smithing skill) - the
        // defensive return value for every resolution failure below.
        private static readonly DesignEvaluation UnusableEvaluation = new DesignEvaluation(ZeroStats, int.MaxValue);

        // Logged once per search (not once per call, see class doc) - the search can
        // hit the same failure on every remaining evaluation once something is wrong. Deliberately
        // an INSTANCE field, not static (FINDING 2): a fresh EngineDesignEvaluator is constructed
        // per search, and a static flag would stay tripped for the rest of the game
        // session, silently swallowing a genuinely different failure an hour later.
        private bool _hasLoggedFailure;

        private readonly string _usageId;

        private readonly Func<ItemObject, float> _orderShortfall;

        /// <param name="usageId">The usage to rate (<see cref="UsageSelection"/>); null = the primary one.</param>
        /// <param name="orderShortfall">How far a built item is from the order (<see cref="OrderCheck"/>); null = no order.</param>
        public EngineDesignEvaluator(string usageId = null, Func<ItemObject, float> orderShortfall = null)
        {
            _usageId = usageId;
            _orderShortfall = orderShortfall;
        }

        /// <summary>
        /// Vanilla's order checks without a quality modifier, or null without an order. Only call it
        /// with an item that has the order's usage: vanilla throws otherwise.
        /// </summary>
        internal static Func<ItemObject, float> OrderCheck(CraftingOrder order)
        {
            if (order == null)
            {
                return null;
            }

            return item =>
            {
                order.CheckForBonusesAndPenalties(item, null, out float crafted, out float required,
                    out bool thrust, out bool swing);
                return OrderRule.Shortfall(crafted, required, thrust, swing);
            };
        }

        /// <summary>
        /// Everything <see cref="OrderCheck"/> holds a design against, as text: the damage types and stat values of the
        /// order's weapon. Null without an order.
        /// </summary>
        internal static string OrderRequirements(CraftingOrder order)
        {
            if (order == null)
            {
                return null;
            }

            List<CraftingStatData> stats = order.GetStatDataForItem(order.PreCraftedWeaponDesignItem, out WeaponComponentData weapon);
            return "swing=" + weapon.SwingDamageType + ";thrust=" + weapon.ThrustDamageType + ";" + string.Join(";", stats
                .Where(s => s.IsValid)
                .Select(s => s.Type + "=" + s.CurValue.ToString("R", CultureInfo.InvariantCulture)));
        }

        /// <summary>The item's usage ids in weapon order; null without a weapon.</summary>
        internal static string[] UsageIds(ItemObject item)
        {
            return item?.WeaponComponent == null ? null : item.Weapons.Select(w => w.WeaponDescriptionId).ToArray();
        }

        /// <summary>The item's weapon for this usage, or null when the item lacks it.</summary>
        internal static WeaponComponentData WeaponFor(ItemObject item, string usageId)
        {
            int index = UsageSelection.IndexFor(UsageIds(item), usageId);
            return index < 0 ? null : item.Weapons[index];
        }

        public DesignEvaluation Evaluate(DesignCandidate candidate)
        {
            try
            {
                return EvaluateCore(candidate);
            }
            catch (Exception ex)
            {
                LogFailureOnce("unexpected exception - " + ex.Message, isException: true);
                throw;
            }
        }

        public int Difficulty(DesignCandidate candidate)
        {
            try
            {
                WeaponDesign design = BuildDesign(candidate);
                return design == null
                    ? int.MaxValue
                    : Campaign.Current.Models.SmithingModel.CalculateWeaponDesignDifficulty(design);
            }
            catch (Exception ex)
            {
                LogFailureOnce("unexpected exception - " + ex.Message, isException: true);
                throw;
            }
        }

        // The engine's design object for a candidate, or null (logged once) when it cannot be built.
        private WeaponDesign BuildDesign(DesignCandidate candidate)
        {
            if (candidate == null)
            {
                LogFailureOnce("candidate was null");
                return null;
            }

            // Live campaign only - the search's own tests use a fake evaluator and never reach this class.
            if (Campaign.Current == null)
            {
                LogFailureOnce("Campaign.Current is null");
                return null;
            }

            CraftingTemplate template = CraftingTemplate.GetTemplateFromId(candidate.TemplateId);
            if (template == null)
            {
                LogFailureOnce("unknown template id '" + candidate.TemplateId + "'");
                return null;
            }

            WeaponDesignElement[] elements;
            if (!TryBuildElements(candidate, out elements))
            {
                LogFailureOnce("could not resolve one or more piece ids for template '" + candidate.TemplateId + "'");
                return null;
            }

            return new WeaponDesign(template, new TextObject(string.Empty), elements);
        }

        private DesignEvaluation EvaluateCore(DesignCandidate candidate)
        {
            WeaponDesign design = BuildDesign(candidate);
            if (design == null)
            {
                return UnusableEvaluation;
            }

            ItemObject item = null;
            Crafting.GenerateItem(design, design.WeaponName, null, null, ref item);

            // GenerateItem degrades quietly on an incomplete design (e.g. a slot the template
            // requires was left invalid): it returns an item with no WeaponComponent rather than
            // throwing. That is exactly the "not craftable as given" case the spec calls out.
            if (item?.WeaponComponent?.PrimaryWeapon == null)
            {
                LogFailureOnce("engine produced no weapon component for template '" + candidate.TemplateId + "'");
                return UnusableEvaluation;
            }

            // A design without the searched usage is not an answer - an expected rejection, not a failure.
            WeaponComponentData weapon = WeaponFor(item, _usageId);
            if (weapon == null)
            {
                return UnusableEvaluation;
            }

            var stats = ToWeaponStats(weapon, item);

            int difficulty = Campaign.Current.Models.SmithingModel.CalculateWeaponDesignDifficulty(design);

            float shortfall = _orderShortfall == null ? 0f : _orderShortfall(item);

            return new DesignEvaluation(stats, difficulty, shortfall);
        }

        /// <summary>
        /// Maps engine-computed weapon/item numbers into the engine-free <see cref="WeaponStats"/>
        /// carrier. Internal (not private) so <c>UI.WeaponDesignAdvisorMixin</c>'s cheap per-frame
        /// refresh - which reads <c>WeaponDesignVM.CraftedItemObject</c> directly instead of calling
        /// <c>Crafting.GenerateItem</c> - can reuse the exact same mapping this evaluator uses for its
        /// own (expensive) generate-and-evaluate path, rather than a second copy that could silently
        /// drift out of sync (e.g. the <see cref="DamageTypes.Invalid"/> handling).
        /// </summary>
        internal static WeaponStats ToWeaponStats(WeaponComponentData weapon, ItemObject item)
        {
            DamageKind? swingKind = MapDamageType(weapon.SwingDamageType);
            DamageKind? thrustKind = WeaponStats.ThrustKind(MapDamageType(weapon.ThrustDamageType), swingKind,
                IsThrown(weapon.WeaponClass));

            // A damage number without a damage type is not an attack: it counts as 0, and the kind only
            // fills the field.
            return new WeaponStats(
                weapon.SwingSpeed,
                swingKind.HasValue ? weapon.SwingDamage : 0f,
                swingKind ?? DamageKind.Cut,
                weapon.ThrustSpeed,
                thrustKind.HasValue ? weapon.ThrustDamage : 0f,
                thrustKind ?? DamageKind.Cut,
                weapon.Handling,
                weapon.WeaponLength,
                item.Weight,
                (int)item.Tier,
                item.Value);
        }

        private static bool IsThrown(WeaponClass weaponClass)
        {
            return weaponClass == WeaponClass.ThrowingAxe || weaponClass == WeaponClass.ThrowingKnife
                || weaponClass == WeaponClass.Javelin;
        }

        /// <summary>
        /// Resolves every <see cref="DesignPiece"/> in the candidate to a real, valid
        /// <see cref="CraftingPiece"/> and places it at its <see cref="DesignPiece.PieceType"/> slot,
        /// scaled via <see cref="WeaponDesignElement.CreateUsablePiece"/> - the engine's own lever for
        /// "the length of the individual pieces" the user asked the advisor to optimise. Slots the
        /// candidate does not mention are filled with <see cref="WeaponDesignElement.GetInvalidPieceForType"/>,
        /// matching how <c>Crafting.Init()</c> itself builds an incomplete design. Returns false - and
        /// resolves nothing further - the moment any piece id or slot index cannot be trusted, so the
        /// caller never builds a <see cref="WeaponDesign"/> out of half-resolved pieces.
        /// </summary>
        private static bool TryBuildElements(DesignCandidate candidate, out WeaponDesignElement[] elements)
        {
            var built = new WeaponDesignElement[PieceTypeCount];
            for (int i = 0; i < PieceTypeCount; i++)
            {
                built[i] = WeaponDesignElement.GetInvalidPieceForType((CraftingPiece.PieceTypes)i);
            }

            foreach (DesignPiece designPiece in candidate.Pieces)
            {
                if (designPiece == null || string.IsNullOrEmpty(designPiece.PieceId))
                {
                    elements = null;
                    return false;
                }

                if (designPiece.PieceType < 0 || designPiece.PieceType >= PieceTypeCount)
                {
                    elements = null;
                    return false;
                }

                CraftingPiece piece = MBObjectManager.Instance.GetObject<CraftingPiece>(designPiece.PieceId);
                if (piece == null || !piece.IsValid)
                {
                    elements = null;
                    return false;
                }

                built[designPiece.PieceType] = WeaponDesignElement.CreateUsablePiece(piece, designPiece.ScalePercentage);
            }

            elements = built;
            return true;
        }

        /// <summary>
        /// TaleWorlds.Core.DamageTypes to <see cref="DamageKind"/>. <c>DamageTypes.Invalid</c>, which a
        /// real design can produce (e.g. a blade with no thrust, see CraftingTemplate.GetStatDatas),
        /// gives null.
        /// </summary>
        private static DamageKind? MapDamageType(DamageTypes damageType)
        {
            switch (damageType)
            {
                case DamageTypes.Cut:
                    return DamageKind.Cut;
                case DamageTypes.Pierce:
                    return DamageKind.Pierce;
                case DamageTypes.Blunt:
                    return DamageKind.Blunt;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Real exceptions (<paramref name="isException"/>) go to <see cref="SmithingLog.Error"/> and are
        /// always written. Expected fallbacks (unknown template id from another mod, null candidate,
        /// no campaign, ...) stay verbose-only trace lines via <see cref="SmithingLog.Line"/>.
        /// </summary>
        private void LogFailureOnce(string reason, bool isException = false)
        {
            if (_hasLoggedFailure)
            {
                return;
            }

            _hasLoggedFailure = true;
            string message = "EngineDesignEvaluator: " + reason;
            if (isException)
            {
                // Evaluate() runs inside the "Suggest best" search, entirely outside
                // any SmithingBehavior run; Error() flushes immediately so this one-shot diagnosis
                // reaches disk.
                SmithingLog.Error(message);
                return;
            }

            SmithingLog.Line(message);
            // Same reason as above: no run block is open, so flush or the line may never reach disk.
            SmithingLog.Flush();
        }
    }
}
