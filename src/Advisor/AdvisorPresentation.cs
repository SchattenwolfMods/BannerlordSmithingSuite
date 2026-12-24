using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;

namespace SmithingSuite.Advisor
{
    /// <summary>The kinds of rows in the Suggest Best tooltip.</summary>
    public enum AdvisorTooltipRowKind
    {
        CombatScore = 0,
        BestAttack = 1,
        DamageAgainstLightArmour = 2,
        DamageAgainstMediumArmour = 3,
        DamageAgainstHeavyArmour = 4,
        SaleValue = 5
    }

    /// <summary>One tooltip row about the design on screen: a key and numbers, never a sentence.</summary>
    public sealed class AdvisorTooltipRow
    {
        public AdvisorTooltipRowKind Kind { get; }

        /// <summary>The number shown; 0 for <see cref="AdvisorTooltipRowKind.BestAttack"/>.</summary>
        public float Value { get; }

        /// <summary>The armour value the damage is for; 0 for the other kinds.</summary>
        public float Armour { get; }

        /// <summary>The attack the damage rows are for.</summary>
        public AttackMode Mode { get; }

        public AdvisorTooltipRow(AdvisorTooltipRowKind kind, float value, float armour = 0f, AttackMode mode = AttackMode.Swing)
        {
            Kind = kind;
            Value = value;
            Armour = armour;
            Mode = mode;
        }
    }

    /// <summary>
    /// Pure presentation functions over engine-free Advisor types: deciding WHAT the crafting advisor says and
    /// sets. They live here so they are unit-tested on the host .NET SDK; the mixin only compiles against the game.
    /// The decisions live here; the WORDS live in <c>SmithingSuite.UI.AdvisorTextRenderer</c>, which turns the
    /// returned keys and numbers into localisable text.
    /// </summary>
    public static class AdvisorPresentation
    {
        /// <summary>
        /// Why a design scored as it did, for the proof log: "damage=26.4/30=0.88*1 speed=...", per combat
        /// axis value / class reference = share * weight.
        /// </summary>
        public static string ProofBreakdown(WeaponScore score)
        {
            return string.Join(" ", score.Axes
                .Where(axis => axis.Kind != AdvisorAxisKind.SaleValue)
                .Select(axis => ProofName(axis.Kind) + "=" + ProofFormat.Number(axis.Value) + "/"
                    + ProofFormat.Number(axis.Reference) + "=" + ProofFormat.Number(axis.Share) + "*"
                    + ProofFormat.Number(axis.Weight)));
        }

        private static string ProofName(AdvisorAxisKind kind)
        {
            switch (kind)
            {
                case AdvisorAxisKind.EffectiveDamage:
                    return "damage";
                case AdvisorAxisKind.AttackSpeed:
                    return "speed";
                case AdvisorAxisKind.Reach:
                    return "reach";
                default:
                    return "handling";
            }
        }

        /// <summary>Turns a finished search into what the click does.</summary>
        /// <param name="current">The design on screen.</param>
        public static SuggestDecision Decide(OptimizationResult result, DesignCandidate current, int skill, bool forOrder)
        {
            // HasLegalResult is the ONLY thing that makes result.Best trustworthy (FINDING 1): without it Best is
            // the unverified seed, whatever its score.
            if (result != null && result.Failed)
            {
                return new SuggestDecision(SuggestOutcome.SearchFailed);
            }

            if (result == null || !result.HasLegalResult || result.Score == null)
            {
                return new SuggestDecision(forOrder ? SuggestOutcome.NoOrderMatch : SuggestOutcome.NothingBuildable);
            }

            ApplyPlan plan = AdvisorApplyPlanner.Plan(result.Best, current);
            return new SuggestDecision(
                plan.Availability == ApplyAvailability.AlreadyCurrent ? SuggestOutcome.NothingBetter : SuggestOutcome.Found,
                plan.Operations, result.BestDifficulty, skill);
        }

        /// <summary>
        /// The tooltip rows for the design on screen, top to bottom. Only what the crafting screen itself does not
        /// show: speed, reach, handling and difficulty are on it already. Empty without a score.
        /// </summary>
        public static IReadOnlyList<AdvisorTooltipRow> TooltipRows(WeaponScore score)
        {
            AxisReason damage = score?.Axes.FirstOrDefault(a => a.Kind == AdvisorAxisKind.EffectiveDamage)?.Reason;
            if (damage == null)
            {
                return new AdvisorTooltipRow[0];
            }

            return new[]
            {
                new AdvisorTooltipRow(AdvisorTooltipRowKind.CombatScore, score.CombatTotal),
                new AdvisorTooltipRow(AdvisorTooltipRowKind.BestAttack, 0f, 0f, damage.Mode),
                new AdvisorTooltipRow(AdvisorTooltipRowKind.DamageAgainstLightArmour, damage.EffectiveAtLight, damage.LightArmour, damage.Mode),
                new AdvisorTooltipRow(AdvisorTooltipRowKind.DamageAgainstMediumArmour, damage.EffectiveAtMedium, damage.MediumArmour, damage.Mode),
                new AdvisorTooltipRow(AdvisorTooltipRowKind.DamageAgainstHeavyArmour, damage.EffectiveAtHeavy, damage.HeavyArmour, damage.Mode),
                new AdvisorTooltipRow(AdvisorTooltipRowKind.SaleValue, score.SaleValue)
            };
        }

        /// <summary>
        /// Maps a vanilla <c>PieceTypes</c> ordinal onto <see cref="AdvisorPieceKind"/>. Kept as an
        /// explicit mapping rather than an unchecked cast so an ordinal outside the four vanilla
        /// slots lands on <see cref="AdvisorPieceKind.Unknown"/> instead of an undefined enum value.
        /// </summary>
        public static AdvisorPieceKind PieceKindFor(int pieceType)
        {
            switch (pieceType)
            {
                case 0: return AdvisorPieceKind.Blade;
                case 1: return AdvisorPieceKind.Guard;
                case 2: return AdvisorPieceKind.Handle;
                case 3: return AdvisorPieceKind.Pommel;
                default: return AdvisorPieceKind.Unknown;
            }
        }
    }
}
