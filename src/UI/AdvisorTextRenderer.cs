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
        // ---- Suggest Best hint: its name, then one sentence ---------------------------------

        public static string SuggestTitle
        {
            get { return Localized("{=SmithingSuite_Advisor_SuggestBest}Suggest Best"); }
        }

        /// <summary>The one text under the name: what a click does, or why the button is off.</summary>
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
                case SuggestOutcome.NoneWithinSkill:
                    return Localized("{=SmithingSuite_Advisor_NoneWithinSkill}No design found up to this smith's skill. "
                        + "Clear the Craftable only box to get the best one.");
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
                        + "order, within the smith's skill if one does (checked without a quality modifier). Undo brings "
                        + "your design back.")
                        : Localized("{=SmithingSuite_Advisor_Action}Sets the best design found from your unlocked parts. "
                        + "Undo brings yours back.");
            }
        }

        // ---- "Craftable only" switch ---------------------------------------------------------

        public static string LimitLabel
        {
            get { return Localized("{=SmithingSuite_Advisor_LimitLabel}Craftable only"); }
        }

        public static string LimitTitle
        {
            get { return Localized("{=SmithingSuite_Advisor_LimitTitle}Only what this smith can craft"); }
        }

        public static string LimitText
        {
            get { return Localized("{=SmithingSuite_Advisor_LimitText}When ticked, Suggest Best leaves out designs harder "
                        + "than the smith's crafting skill, the game's limit for smithing without penalty. Quality "
                        + "still varies."); }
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
                case SuggestOutcome.NoneWithinSkill:
                    text = new TextObject("{=SmithingSuite_Advisor_Msg_NoneWithinSkill}Crafting advisor: nothing found up to "
                        + "skill {SKILL}, design unchanged.", null);
                    text.SetTextVariable("SKILL", decision.Skill.ToString());
                    return text.ToString();
                case SuggestOutcome.NothingBetter:
                    return NoBetter(Localized("{=SmithingSuite_Advisor_Reason_Best}this one is the best found"));
                case SuggestOutcome.NoOrderMatch:
                    return NoBetter(Localized("{=SmithingSuite_Advisor_Reason_Order}none found fills this order"));
                case SuggestOutcome.NothingBuildable:
                case SuggestOutcome.NoUnlockedParts:
                    return NoBetter(Localized("{=SmithingSuite_Advisor_Reason_Parts}your unlocked parts give none"));
                case SuggestOutcome.NoPartsForUsage:
                    text = new TextObject("{=SmithingSuite_Advisor_Reason_Usage}an unlocked part is missing for {USAGE}",
                        null);
                    text.SetTextVariable("USAGE", usageName);
                    return NoBetter(text.ToString());
                case SuggestOutcome.SearchFailed:
                    return SearchFailed;
                default:
                    return null;
            }
        }

        private static string NoBetter(string reason)
        {
            var text = new TextObject("{=SmithingSuite_Advisor_Msg_NoBetter}No better design: {REASON}", null);
            text.SetTextVariable("REASON", reason);
            return text.ToString();
        }

        public static string SearchFailed
        {
            get { return Localized("{=SmithingSuite_Advisor_Msg_SearchFailed}Crafting advisor: search failed, design "
                        + "unchanged. See smithingsuite.log."); }
        }

        // ---- Running search: tooltip and the line under the buttons -------------------------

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
