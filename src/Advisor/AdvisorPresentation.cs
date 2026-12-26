using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;

namespace SmithingSuite.Advisor
{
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
        /// <param name="onlyCraftable">The "craftable only" tick: a design above the skill is then never set.</param>
        public static SuggestDecision Decide(OptimizationResult result, DesignCandidate current, int skill, bool forOrder,
            bool onlyCraftable = false)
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

            // Without the tick only an order has a limit, and there it is a preference: the design is set anyway and
            // the chat line names the skill it needs.
            if (result.ExceededDifficultyCap && (onlyCraftable || !forOrder))
            {
                return new SuggestDecision(SuggestOutcome.NoneWithinSkill, skill: skill);
            }

            ApplyPlan plan = AdvisorApplyPlanner.Plan(result.Best, current);
            return new SuggestDecision(
                plan.Availability == ApplyAvailability.AlreadyCurrent ? SuggestOutcome.NothingBetter : SuggestOutcome.Found,
                plan.Operations, result.BestDifficulty, skill);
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
