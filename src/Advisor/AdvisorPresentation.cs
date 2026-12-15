using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Advisor
{
    /// <summary>Which of the two things the advisor can say about a finished search.</summary>
    public enum AdvisorSuggestionKey
    {
        /// <summary>A verified, craftable design the player can act on.</summary>
        Suggestion = 0,

        /// <summary>Nothing legal was found - the refusal case (FINDING 1), never a design.</summary>
        NoImprovement = 1,

        /// <summary>
        /// Every design made of unlocked pieces - the current one included - is harder than the
        /// selected smith's crafting skill, so none was offered. Distinct from
        /// <see cref="NoImprovement"/> so the player learns the cause (smith skill, not parts).
        /// </summary>
        NoDesignWithinSkill = 2
    }

    /// <summary>One piece of a suggested design, as the player needs to read it back on the screen.</summary>
    public sealed class SuggestionPiece
    {
        public AdvisorPieceKind Kind { get; }
        public string PieceId { get; }
        public int ScalePercentage { get; }

        /// <summary>Player-facing piece name; empty when unknown - use <see cref="ShownName"/> to read it.</summary>
        public string DisplayName { get; }

        public SuggestionPiece(AdvisorPieceKind kind, string pieceId, int scalePercentage, string displayName = null)
        {
            Kind = kind;
            PieceId = pieceId;
            ScalePercentage = scalePercentage;
            DisplayName = displayName ?? string.Empty;
        }

        /// <summary>
        /// What the player should read: the display name, or the id when the engine gave no usable
        /// name (empty or whitespace). Lives here, not in the renderer, so the fallback is unit-tested.
        /// </summary>
        public string ShownName
        {
            get { return string.IsNullOrWhiteSpace(DisplayName) ? PieceId : DisplayName; }
        }
    }

    /// <summary>
    /// Everything the advisor's headline needs about the design currently on screen. Numbers and a
    /// context enum only - never a sentence, see <see cref="AdvisorPresentation"/>.
    /// </summary>
    public sealed class VerdictData
    {
        public MountedContext Context { get; }
        public float CombatTotal { get; }
        public float SaleValue { get; }

        public VerdictData(MountedContext context, float combatTotal, float saleValue)
        {
            Context = context;
            CombatTotal = combatTotal;
            SaleValue = saleValue;
        }
    }

    /// <summary>
    /// Everything the advisor's suggestion line needs about a finished search - including the
    /// refusal case, which is a <see cref="AdvisorSuggestionKey"/> value rather than a magic empty
    /// result, so a renderer cannot accidentally present an unverified design as a suggestion.
    /// </summary>
    public sealed class SuggestionData
    {
        public AdvisorSuggestionKey Key { get; }

        /// <summary>The suggested design's pieces, ordered by slot. Always empty for <see cref="AdvisorSuggestionKey.NoImprovement"/>.</summary>
        public IReadOnlyList<SuggestionPiece> Pieces { get; }

        public float CombatTotal { get; }
        public float SaleValue { get; }

        /// <summary>
        /// The search stopped early and this is only the best design found so far (AC7). Always
        /// false for <see cref="AdvisorSuggestionKey.NoImprovement"/>: that refusal is unconditional
        /// and carries no "best so far" qualifier, because there is no design to qualify.
        /// </summary>
        public bool BudgetExhausted { get; }

        /// <summary>Difficulty of the suggested design; 0 unless <see cref="Key"/> is <see cref="AdvisorSuggestionKey.Suggestion"/>.</summary>
        public int Difficulty { get; }

        /// <summary>The selected smith's crafting skill the search was capped at (the "/ skill S" part of the text).</summary>
        public int Skill { get; }

        private SuggestionData(AdvisorSuggestionKey key, IReadOnlyList<SuggestionPiece> pieces, float combatTotal, float saleValue, bool budgetExhausted,
            int difficulty, int skill)
        {
            Key = key;
            Pieces = pieces;
            CombatTotal = combatTotal;
            SaleValue = saleValue;
            BudgetExhausted = budgetExhausted;
            Difficulty = difficulty;
            Skill = skill;
        }

        public static SuggestionData ForDesign(IReadOnlyList<SuggestionPiece> pieces, float combatTotal, float saleValue, bool budgetExhausted,
            int difficulty, int skill)
        {
            return new SuggestionData(AdvisorSuggestionKey.Suggestion, pieces, combatTotal, saleValue, budgetExhausted, difficulty, skill);
        }

        public static SuggestionData NoImprovement()
        {
            return new SuggestionData(AdvisorSuggestionKey.NoImprovement, new SuggestionPiece[0], 0f, 0f, false, 0, 0);
        }

        public static SuggestionData NoDesignWithinSkill(int skill)
        {
            return new SuggestionData(AdvisorSuggestionKey.NoDesignWithinSkill, new SuggestionPiece[0], 0f, 0f, false, 0, skill);
        }
    }

    /// <summary>
    /// Pure presentation functions over engine-free Advisor types: deciding WHAT the crafting-advisor
    /// panel says about a <see cref="WeaponScore"/> or <see cref="OptimizationResult"/>. Moved out of
    /// <c>WeaponDesignAdvisorMixin</c> (a structural fix from architecture review) so these functions
    /// compile and are unit-tested on the host .NET SDK - the mixin itself only compiles inside the
    /// game, so nothing that lives there can be exercised by the test project.
    ///
    /// The decisions live here; the WORDS live in <c>SmithingSuite.UI.AdvisorTextRenderer</c>. That
    /// split is what makes the advisor localisable without giving up the tests: this layer may not
    /// reference <c>TextObject</c>, so it returns keys plus typed numbers and the UI boundary renders
    /// them. The refusal guard below is therefore also strictly stronger than it was as prose - a
    /// caller cannot mistake <see cref="AdvisorSuggestionKey.NoImprovement"/> for a design.
    /// </summary>
    public static class AdvisorPresentation
    {
        public static VerdictData BuildVerdict(WeaponScore score, MountedContext context)
        {
            return new VerdictData(context, score.CombatTotal, score.SaleValue);
        }

        public static SuggestionData DescribeSuggestion(OptimizationResult result, int skill)
        {
            // HasLegalResult is the ONLY thing that makes result.Best trustworthy (FINDING 1) - an
            // unverified seed must never be shown as "Suggested", so this checks it before Score at
            // all, rather than trusting a non-null Score to imply legality.
            if (result == null || !result.HasLegalResult || result.Score == null)
            {
                // The skill-specific refusal is only honest when the difficulty cap was the actual
                // reason (result.ExceededDifficultyCap), never a guess from the missing result.
                return result != null && result.ExceededDifficultyCap
                    ? SuggestionData.NoDesignWithinSkill(skill)
                    : SuggestionData.NoImprovement();
            }

            var pieces = result.Best.Pieces
                .OrderBy(p => p.PieceType)
                .Select(p => new SuggestionPiece(PieceKindFor(p.PieceType), p.PieceId, p.ScalePercentage, p.DisplayName))
                .ToList();

            return SuggestionData.ForDesign(pieces, result.Score.CombatTotal, result.Score.SaleValue, result.BudgetExhausted,
                result.BestDifficulty, skill);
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
