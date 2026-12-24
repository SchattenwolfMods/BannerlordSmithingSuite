using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SmithingSuite.Advisor;
using TaleWorlds.Localization;

namespace SmithingSuite.UI
{
    /// <summary>
    /// The one place the crafting advisor's player-visible English lives, and the only place it is
    /// allowed to live.
    ///
    /// WHY the split exists: the advisor's judgement (which axes there are, why each has the value it
    /// has, whether a search result may be presented at all) is deliberately implemented in
    /// <c>SmithingSuite.Advisor</c>, which is engine-free precisely so the test project can compile
    /// and exercise it on the host .NET SDK without a game install - that is what closed the
    /// <c>HasLegalResult</c> refusal bug class, among others. But engine-free also means no
    /// <see cref="TextObject"/>, and vanilla resolves every player-visible string through a
    /// <c>{=id}</c> TextObject. Building the sentences down in the Advisor layer would therefore have
    /// left the advisor permanently English-only in its most visible feature; building them back up
    /// in <c>WeaponDesignAdvisorMixin</c> would have made them untestable again. So the Advisor layer
    /// returns DATA (keys + typed numbers) and this class - which lives on the engine side of the
    /// boundary and is never compiled by the test project - renders that data into localisable text.
    ///
    /// Consequences worth keeping: a translator can change every word below without touching a single
    /// line of tested logic, and conversely the tests assert on keys and numbers, so a copy-edit here
    /// can no longer break them. The English inside each <c>{=id}</c> literal is the FALLBACK used
    /// until a module_strings entry for that id exists.
    /// </summary>
    internal static class AdvisorTextRenderer
    {
        // ---- Suggest Best tooltip -----------------------------------------------------------

        public static string SuggestTitle
        {
            get { return Localized("{=SmithingSuite_Advisor_SuggestBest}Suggest Best"); }
        }

        /// <summary>The one text under the numbers: what a click does, or why the button is off.</summary>
        /// <param name="known">The last decision if it still stands for the design on screen, else <see cref="SuggestDecision.Unknown"/>.</param>
        public static string ActionText(SuggestDecision known, bool undoReadable, bool forOrder, string usageName)
        {
            if (!undoReadable)
            {
                return Localized("{=SmithingSuite_Advisor_NoUndo}Off because the game's Undo history could not be "
                        + "read, so your design could not be restored.");
            }

            switch (known.Outcome)
            {
                case SuggestOutcome.NothingBetter:
                    return Localized("{=SmithingSuite_Advisor_NothingBetter}Nothing better was found than this design.");
                case SuggestOutcome.NoOrderMatch:
                    return Localized("{=SmithingSuite_Advisor_NoOrderMatch}No design found that fills this crafting order "
                        + "(checked without a quality modifier).");
                case SuggestOutcome.NothingBuildable:
                    return Localized("{=SmithingSuite_Advisor_NoImprovement}The search found no buildable design among "
                        + "your unlocked parts.");
                case SuggestOutcome.NoUnlockedParts:
                    return Localized("{=SmithingSuite_Advisor_NoPieces}No unlocked pieces are available to search for "
                        + "this template.");
                case SuggestOutcome.NoPartsForUsage:
                    var text = new TextObject("{=SmithingSuite_Advisor_NoPiecesForUsage}No unlocked piece fits {USAGE} for: "
                        + "{SLOTS}.", null);
                    text.SetTextVariable("USAGE", usageName);
                    text.SetTextVariable("SLOTS", string.Join(", ", known.MissingSlots.Select(PieceKindWord)));
                    return text.ToString();
                default:
                    return forOrder
                        ? Localized("{=SmithingSuite_Advisor_ActionOrder}Sets the best design found that fills this "
                        + "order (checked without a quality modifier). Undo restores your design.")
                        : Localized("{=SmithingSuite_Advisor_Action}Sets the best design found from your unlocked parts, "
                        + "within the smith's skill if possible. Undo restores your design.");
            }
        }

        public static string RowName(AdvisorTooltipRow row, MountedContext context)
        {
            switch (row.Kind)
            {
                case AdvisorTooltipRowKind.CombatScore:
                    var score = new TextObject("{=SmithingSuite_Advisor_Row_CombatScore}Combat score ({CONTEXT})", null);
                    score.SetTextVariable("CONTEXT", ContextWord(context));
                    return score.ToString();
                case AdvisorTooltipRowKind.BestAttack:
                    return Localized("{=SmithingSuite_Advisor_Row_BestAttack}Best attack");
                case AdvisorTooltipRowKind.DamageAgainstLightArmour:
                    return ArmourRow("{=SmithingSuite_Advisor_Row_DamageLight}Damage, light armour ({ARMOUR})", row.Armour);
                case AdvisorTooltipRowKind.DamageAgainstMediumArmour:
                    return ArmourRow("{=SmithingSuite_Advisor_Row_DamageMedium}Damage, medium armour ({ARMOUR})", row.Armour);
                case AdvisorTooltipRowKind.DamageAgainstHeavyArmour:
                    return ArmourRow("{=SmithingSuite_Advisor_Row_DamageHeavy}Damage, heavy armour ({ARMOUR})", row.Armour);
                case AdvisorTooltipRowKind.SaleValue:
                    return Localized("{=SmithingSuite_Advisor_Row_SaleValue}Sale value");
                default:
                    return string.Empty;
            }
        }

        public static string RowValue(AdvisorTooltipRow row)
        {
            switch (row.Kind)
            {
                case AdvisorTooltipRowKind.CombatScore:
                    return Whole(row.Value);
                case AdvisorTooltipRowKind.BestAttack:
                    return ModeWord(row.Mode);
                case AdvisorTooltipRowKind.SaleValue:
                    var text = new TextObject("{=SmithingSuite_Advisor_GoldAmount}{GOLD} gold", null);
                    text.SetTextVariable("GOLD", Gold(row.Value));
                    return text.ToString();
                default:
                    return AdvisorNumberFormat.Stat(row.Value, GameCulture());
            }
        }

        private static string ArmourRow(string keyedText, float armour)
        {
            var text = new TextObject(keyedText, null);
            text.SetTextVariable("ARMOUR", Whole(armour));
            return text.ToString();
        }

        // ---- On foot / mounted tooltip ------------------------------------------------------

        public static string ContextTitle(MountedContext context)
        {
            return context == MountedContext.Mounted
                ? Localized("{=SmithingSuite_Advisor_MountedTitle}Fighting mounted")
                : Localized("{=SmithingSuite_Advisor_OnFootTitle}Fighting on foot");
        }

        public static string ContextText(MountedContext context)
        {
            return context == MountedContext.Mounted
                ? Localized("{=SmithingSuite_Advisor_MountedText}Suggest Best rates the design for fighting on "
                        + "horseback. Click to switch to on foot.")
                : Localized("{=SmithingSuite_Advisor_OnFootText}Suggest Best rates the design for fighting on "
                        + "foot. Click to switch to mounted.");
        }

        // ---- Chat messages: one line, at most 90 characters, at most one per click ------------

        /// <summary>What the click led to, or null when the change on screen says it all.</summary>
        public static string Message(SuggestDecision decision, string usageName)
        {
            TextObject text;
            switch (decision.Outcome)
            {
                case SuggestOutcome.Found:
                    if (!decision.NeedsMoreSkill)
                    {
                        return null;
                    }

                    text = new TextObject("{=SmithingSuite_Advisor_Msg_AboveSkill}Crafting advisor: this design needs skill "
                        + "{DIFFICULTY}, this smith has {SKILL}.", null);
                    text.SetTextVariable("DIFFICULTY", decision.Difficulty.ToString());
                    text.SetTextVariable("SKILL", decision.Skill.ToString());
                    return text.ToString();
                case SuggestOutcome.NothingBetter:
                    return Localized("{=SmithingSuite_Advisor_Msg_NothingBetter}Crafting advisor: nothing better found "
                        + "than this design.");
                case SuggestOutcome.NoOrderMatch:
                    return Localized("{=SmithingSuite_Advisor_Msg_NoOrderMatch}Crafting advisor: no design found that "
                        + "fills this order.");
                case SuggestOutcome.NothingBuildable:
                case SuggestOutcome.NoUnlockedParts:
                    return Localized("{=SmithingSuite_Advisor_Msg_NoDesign}Crafting advisor: no design found from your "
                        + "unlocked parts.");
                case SuggestOutcome.NoPartsForUsage:
                    text = new TextObject("{=SmithingSuite_Advisor_Msg_NoPartForUsage}Crafting advisor: an unlocked part is "
                        + "missing for {USAGE}.", null);
                    text.SetTextVariable("USAGE", usageName);
                    return text.ToString();
                case SuggestOutcome.SearchFailed:
                    return SearchFailed;
                default:
                    return null;
            }
        }

        public static string AllWeightsZero
        {
            get { return Localized("{=SmithingSuite_Advisor_Msg_WeightsZero}Crafting advisor: all score weights are 0. "
                        + "Raise one in the mod options."); }
        }

        public static string SearchFailed
        {
            get { return Localized("{=SmithingSuite_Advisor_Msg_SearchFailed}Crafting advisor: search failed, design "
                        + "unchanged. See smithingsuite.log."); }
        }

        public static string Cancelled
        {
            get { return Localized("{=SmithingSuite_Advisor_Msg_Cancelled}Crafting advisor: search cancelled, design "
                        + "unchanged."); }
        }

        // ---- Running search: tooltip and the two lines under the buttons --------------------

        public static string Searching
        {
            get { return Localized("{=SmithingSuite_Advisor_Searching}Searching your unlocked parts, highest tier first. "
                        + "The best design is set at the end. Click to cancel."); }
        }

        public static string ProgressLine(int percent)
        {
            var text = new TextObject("{=SmithingSuite_Advisor_Progress}Searching {PERCENT}%", null);
            text.SetTextVariable("PERCENT", percent.ToString());
            return text.ToString();
        }

        public static string BestLine(float score)
        {
            var text = new TextObject("{=SmithingSuite_Advisor_ProgressBest}Best: {SCORE}", null);
            text.SetTextVariable("SCORE", Whole(score));
            return text.ToString();
        }

        public static string CraftingUnreadable
        {
            get { return Localized("{=SmithingSuite_Advisor_Msg_Unreadable}Crafting advisor: the crafting screen could "
                        + "not be read."); }
        }

        public static string SetFailed
        {
            get { return Localized("{=SmithingSuite_Advisor_Msg_SetFailed}Crafting advisor: could not set the design, "
                        + "nothing was changed."); }
        }

        /// <summary>The design changed and was not put back, but Undo reaches the old one.</summary>
        public static string SetFailedUndo
        {
            get { return Localized("{=SmithingSuite_Advisor_Msg_SetFailedUndo}Crafting advisor: could not set the "
                        + "design. Press Undo to get yours back."); }
        }

        /// <summary>The design may have changed and Undo cannot be relied on.</summary>
        public static string SetFailedCheck
        {
            get { return Localized("{=SmithingSuite_Advisor_Msg_SetFailedCheck}Crafting advisor: could not set the "
                        + "design. Please check your design."); }
        }

        // ---- Words for enum values ----------------------------------------------------------

        private static string PieceKindWord(AdvisorPieceKind kind)
        {
            switch (kind)
            {
                case AdvisorPieceKind.Blade:
                    return Localized("{=SmithingSuite_Advisor_Piece_Blade}Blade");
                case AdvisorPieceKind.Guard:
                    return Localized("{=SmithingSuite_Advisor_Piece_Guard}Guard");
                case AdvisorPieceKind.Handle:
                    return Localized("{=SmithingSuite_Advisor_Piece_Handle}Handle");
                case AdvisorPieceKind.Pommel:
                    return Localized("{=SmithingSuite_Advisor_Piece_Pommel}Pommel");
                case AdvisorPieceKind.Unknown:
                default:
                    return Localized("{=SmithingSuite_Advisor_Piece_Unknown}Piece");
            }
        }

        private static string ModeWord(AttackMode mode)
        {
            return mode == AttackMode.Thrust
                ? Localized("{=SmithingSuite_Advisor_Mode_Thrust}Thrust")
                : Localized("{=SmithingSuite_Advisor_Mode_Swing}Swing");
        }

        private static string ContextWord(MountedContext context)
        {
            return context == MountedContext.Mounted
                ? Localized("{=SmithingSuite_Advisor_Context_Mounted}mounted")
                : Localized("{=SmithingSuite_Advisor_Context_OnFoot}on foot");
        }

        // ---- Number formatting --------------------------------------------------------------
        //
        // Numbers are pre-formatted into string variables rather than passed as numeric ones because no advisor
        // sentence carries a COUNT: every number here is a measurement, so none of them drives a plural form.

        /// <summary>
        /// The number culture of the GAME language (MBTextManager.ActiveTextLanguage, e.g. "English" or
        /// "Deutsch"), not the OS culture, so numbers match the surrounding text. Languages without a
        /// mapping, or any failure, fall back to the invariant culture.
        /// </summary>
        private static CultureInfo GameCulture()
        {
            try
            {
                switch (MBTextManager.ActiveTextLanguage)
                {
                    case "Deutsch":
                        return CultureInfo.GetCultureInfo("de-DE");
                    case "English":
                        return CultureInfo.GetCultureInfo("en-US");
                    default:
                        return CultureInfo.InvariantCulture;
                }
            }
            catch (System.Exception)
            {
                return CultureInfo.InvariantCulture;
            }
        }

        private static string Whole(float value)
        {
            return value.ToString("F0", GameCulture());
        }

        /// <summary>
        /// Gold is always a whole number of denars from the engine, and was previously printed by
        /// plain concatenation - keep that exact formatting so the line does not gain or lose digits.
        /// </summary>
        private static string Gold(float value)
        {
            return AdvisorNumberFormat.Gold(value, GameCulture());
        }

        /// <summary>
        /// Every string this renderer produces goes through here: the advisor's prefabs carry no
        /// literal display text (vanilla prefabs carry none either), so the "{=id}Fallback" form is
        /// what makes these translatable without a module_strings entry having to exist yet.
        /// </summary>
        private static string Localized(string keyedText)
        {
            return new TextObject(keyedText, null).ToString();
        }
    }
}
