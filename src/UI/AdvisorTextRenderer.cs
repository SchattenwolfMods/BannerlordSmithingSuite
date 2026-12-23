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
        // ---- Popup chrome -------------------------------------------------------------------

        public static string Title
        {
            get { return Localized("{=SmithingSuite_Advisor_Title}Crafting Advisor"); }
        }

        public static string SuggestButton
        {
            get { return Localized("{=SmithingSuite_Advisor_SuggestBest}Suggest Best"); }
        }

        public static string NoDesign
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_NoDesign}No design to score yet - pick "
                    + "pieces for this weapon and the advisor will rate what you are building.");
            }
        }

        public static string NoUnlockedPieces
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_NoPieces}No unlocked pieces are available "
                    + "to search for this template.");
            }
        }

        public static string TriggerHint
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_TriggerHint}Open the crafting advisor: "
                    + "scored axes with a plain-language reason for each, for the design you are "
                    + "building right now.");
            }
        }

        public static string SuggestHint
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_SuggestHint}Search this template's "
                    + "unlocked pieces and suggest the best found within your smith's skill, or else the "
                    + "closest design above it. Runs under a time budget.");
            }
        }

        public static string ContextHint
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_ContextHint}Switch the scoring weights "
                    + "between fighting on foot and fighting from horseback.");
            }
        }

        public static string CloseHint
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_CloseHint}Close the advisor and go back "
                    + "to the design.");
            }
        }

        public static string FooterCloseButton
        {
            get { return Localized("{=SmithingSuite_Advisor_Close}Close"); }
        }

        /// <summary>Caption over the axis rows: they rate the design on screen, not a suggestion.</summary>
        public static string CurrentDesignCaption
        {
            get { return Localized("{=SmithingSuite_Advisor_CurrentDesign}Your current design"); }
        }

        /// <summary>The same caption naming the usage the rows rate; plain without a usage name.</summary>
        public static string CurrentDesignCaptionFor(string usageName)
        {
            if (string.IsNullOrEmpty(usageName))
            {
                return CurrentDesignCaption;
            }

            var text = new TextObject("{=SmithingSuite_Advisor_CurrentDesignUsage}Your current design - {USAGE}", null);
            text.SetTextVariable("USAGE", usageName);
            return text.ToString();
        }

        public static string NoPiecesForUsage(string usageName, IReadOnlyList<AdvisorPieceKind> slots)
        {
            var text = new TextObject("{=SmithingSuite_Advisor_NoPiecesForUsage}No unlocked piece fits {USAGE} for: {SLOTS}.", null);
            text.SetTextVariable("USAGE", usageName);
            text.SetTextVariable("SLOTS", string.Join(", ", slots.Select(PieceKindWord)));
            return text.ToString();
        }

        public static string ApplyButton
        {
            get { return Localized("{=SmithingSuite_Advisor_Apply}Apply"); }
        }

        /// <summary>The Apply button's hint: what it does when available, otherwise why it is disabled.</summary>
        public static string ApplyHint(ApplyAvailability availability)
        {
            switch (availability)
            {
                case ApplyAvailability.Available:
                    return Localized("{=SmithingSuite_Advisor_ApplyHint}Set the suggested pieces and sizes on "
                        + "your design. Nothing is spent, and one Undo restores your previous design.");
                case ApplyAvailability.TemplateMismatch:
                    return Localized("{=SmithingSuite_Advisor_ApplyHint_OtherTemplate}The suggestion was made "
                        + "for another weapon type. Press Suggest Best again.");
                case ApplyAvailability.AlreadyCurrent:
                    return Localized("{=SmithingSuite_Advisor_ApplyHint_AlreadyCurrent}Your design already "
                        + "matches the suggestion.");
                case ApplyAvailability.OtherSmith:
                    return Localized("{=SmithingSuite_Advisor_ApplyHint_OtherSmith}The suggestion was made for "
                        + "another smith. Press Suggest Best again.");
                case ApplyAvailability.NoCrafting:
                    return Localized("{=SmithingSuite_Advisor_ApplyHint_NoCrafting}The crafting screen could not "
                        + "be read, so nothing can be applied right now.");
                case ApplyAvailability.UndoUnavailable:
                    return Localized("{=SmithingSuite_Advisor_ApplyHint_NoUndo}Apply is off because the game's "
                        + "Undo history could not be read, so your previous design could not be kept.");
                case ApplyAvailability.Invalid:
                    return Localized("{=SmithingSuite_Advisor_ApplyHint_Invalid}The suggestion cannot be set "
                        + "on this design. Press Suggest Best again.");
                case ApplyAvailability.SuggestionDiscarded:
                    return Localized("{=SmithingSuite_Advisor_ApplyHint_Discarded}The earlier suggestion was "
                        + "discarded. Press Suggest Best again.");
                case ApplyAvailability.NothingFound:
                    return Localized("{=SmithingSuite_Advisor_ApplyHint_NothingFound}The last search found no "
                        + "design to apply.");
                case ApplyAvailability.NoSuggestion:
                default:
                    return Localized("{=SmithingSuite_Advisor_ApplyHint_NoSuggestion}No suggestion to apply "
                        + "yet. Press Suggest Best first.");
            }
        }

        public static string ApplyFailed
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_ApplyFailed}The suggestion could not be applied. "
                    + "Your design is unchanged.");
            }
        }

        public static string AllWeightsZero(MountedContext context)
        {
            var text = new TextObject("{=SmithingSuite_Advisor_AllWeightsZero}All score weights ({CONTEXT}) are 0, "
                + "so nothing can be ranked. Raise one in the mod options.", null);
            text.SetTextVariable("CONTEXT", ContextWord(context));
            return text.ToString();
        }

        public static string SearchFailed
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_SearchFailed}The search failed. Your design is "
                    + "unchanged; details are in smithingsuite.log.");
            }
        }

        public static string ApplyFailedNotRestored
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_ApplyFailedNotRestored}The suggestion could not be "
                    + "applied and the design could not be restored - press Undo.");
            }
        }

        public static string ApplyFailedNoUndo
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_ApplyFailedNoUndo}The suggestion could not be applied "
                    + "and your design may have changed. Undo cannot restore it - please check your design.");
            }
        }

        public static string ApplyDoneStaleDisplay
        {
            get
            {
                return Localized("{=SmithingSuite_Advisor_ApplyDoneStale}Applied. The advisor display may be out "
                    + "of date - press Suggest Best to refresh.");
            }
        }

        /// <summary>The context toggle button's own caption - distinct from <see cref="ContextWord"/>, which reads mid-sentence.</summary>
        public static string ContextButtonLabel(MountedContext context)
        {
            return context == MountedContext.Mounted
                ? Localized("{=SmithingSuite_Advisor_ContextButton_Mounted}Context: Mounted")
                : Localized("{=SmithingSuite_Advisor_ContextButton_OnFoot}Context: On Foot");
        }

        // ---- Axes ---------------------------------------------------------------------------

        public static string AxisName(AdvisorAxisKind kind)
        {
            switch (kind)
            {
                case AdvisorAxisKind.EffectiveDamage:
                    return Localized("{=SmithingSuite_Advisor_Axis_EffectiveDamage}Effective Damage");
                case AdvisorAxisKind.AttackSpeed:
                    return Localized("{=SmithingSuite_Advisor_Axis_AttackSpeed}Attack Speed");
                case AdvisorAxisKind.Reach:
                    return Localized("{=SmithingSuite_Advisor_Axis_Reach}Reach");
                case AdvisorAxisKind.Handling:
                    return Localized("{=SmithingSuite_Advisor_Axis_Handling}Handling");
                case AdvisorAxisKind.SaleValue:
                    return Localized("{=SmithingSuite_Advisor_Axis_SaleValue}Sale Value");
                default:
                    // An axis kind added to the enum but not yet given a caption here degrades to an
                    // unlabelled row next to a still-correct number, rather than throwing inside the
                    // mixin's fail-safe and taking the whole popup down with it.
                    return string.Empty;
            }
        }

        public static string Reason(AxisReason reason)
        {
            if (reason == null)
            {
                return string.Empty;
            }

            switch (reason.Key)
            {
                case AdvisorReasonKey.EffectiveDamageAcrossArmourTiers:
                    return EffectiveDamageReason(reason);
                case AdvisorReasonKey.AttackSpeedOfChosenMode:
                    return AttackSpeedReason(reason);
                case AdvisorReasonKey.ReachFromWeaponLength:
                    return ReachReason(reason);
                case AdvisorReasonKey.HandlingBetweenAttacks:
                    return HandlingReason(reason);
                case AdvisorReasonKey.SaleValueKeptSeparate:
                    return SaleValueReason(reason);
                default:
                    // Same degradation policy as AxisName: no explanation beats no popup.
                    return string.Empty;
            }
        }

        private static string EffectiveDamageReason(AxisReason reason)
        {
            var text = new TextObject(
                "{=SmithingSuite_Advisor_Reason_EffectiveDamage}Best mode: {MODE}, {RAW_DAMAGE} {DAMAGE_TYPE} damage.\n"
                + "Light armour ({ARMOUR_LIGHT}): {EFFECTIVE_LIGHT} effective\n"
                + "Medium armour ({ARMOUR_MEDIUM}, scored): {EFFECTIVE_MEDIUM} effective\n"
                + "Heavy armour ({ARMOUR_HEAVY}): {EFFECTIVE_HEAVY} effective", null);
            text.SetTextVariable("MODE", ModeWord(reason.Mode));
            text.SetTextVariable("RAW_DAMAGE", Whole(reason.RawDamage));
            text.SetTextVariable("DAMAGE_TYPE", DamageTypeWord(reason.DamageType));
            text.SetTextVariable("EFFECTIVE_LIGHT", Precise(reason.EffectiveAtLight));
            text.SetTextVariable("EFFECTIVE_MEDIUM", Precise(reason.EffectiveAtMedium));
            text.SetTextVariable("EFFECTIVE_HEAVY", Precise(reason.EffectiveAtHeavy));
            text.SetTextVariable("ARMOUR_LIGHT", Whole(reason.LightArmour));
            text.SetTextVariable("ARMOUR_MEDIUM", Whole(reason.MediumArmour));
            text.SetTextVariable("ARMOUR_HEAVY", Whole(reason.HeavyArmour));
            return text.ToString();
        }

        private static string AttackSpeedReason(AxisReason reason)
        {
            var text = new TextObject(
                "{=SmithingSuite_Advisor_Reason_AttackSpeed}{MODE} speed is {SPEED} - shown for the "
                + "mode with the best damage against medium armour.", null);
            text.SetTextVariable("MODE", ModeWord(reason.Mode));
            text.SetTextVariable("SPEED", Whole(reason.Stat));
            return text.ToString();
        }

        private static string ReachReason(AxisReason reason)
        {
            var text = new TextObject(
                "{=SmithingSuite_Advisor_Reason_Reach}Weapon length is {LENGTH} - more reach means "
                + "hitting the opponent before they can hit back.", null);
            text.SetTextVariable("LENGTH", Whole(reason.Stat));
            return text.ToString();
        }

        private static string HandlingReason(AxisReason reason)
        {
            var text = new TextObject(
                "{=SmithingSuite_Advisor_Reason_Handling}Handling is {HANDLING} - how quickly the "
                + "weapon can be redirected between attacks.", null);
            text.SetTextVariable("HANDLING", Whole(reason.Stat));
            return text.ToString();
        }

        private static string SaleValueReason(AxisReason reason)
        {
            var text = new TextObject(
                "{=SmithingSuite_Advisor_Reason_SaleValue}Sells for {GOLD} gold. Not part of the combat score.", null);
            text.SetTextVariable("GOLD", Gold(reason.Stat));
            return text.ToString();
        }

        // ---- Verdict and suggestion ---------------------------------------------------------

        public static string Verdict(VerdictData verdict)
        {
            var text = new TextObject(
                "{=SmithingSuite_Advisor_Verdict}Combat score ({CONTEXT}): {COMBAT_TOTAL}", null);
            text.SetTextVariable("CONTEXT", ContextWord(verdict.Context));
            text.SetTextVariable("COMBAT_TOTAL", Whole(verdict.CombatTotal));
            return text.ToString();
        }

        /// <summary>The line under the verdict: where the reasons are.</summary>
        public static string VerdictDetail
        {
            get { return Localized("{=SmithingSuite_Advisor_VerdictDetail}Point at a row to see why."); }
        }

        /// <summary>The headline of a search result: the suggested pieces, or why there are none.</summary>
        public static string Suggestion(SuggestionData suggestion)
        {
            if (suggestion.Key == AdvisorSuggestionKey.NoOrderMatch)
            {
                return Localized("{=SmithingSuite_Advisor_NoOrderMatch}No design found that fills this "
                    + "crafting order (checked without a quality modifier).");
            }

            if (suggestion.Key == AdvisorSuggestionKey.NoImprovement)
            {
                return Localized("{=SmithingSuite_Advisor_NoImprovement}The search found no buildable "
                    + "design among your unlocked parts.");
            }

            var text = new TextObject("{=SmithingSuite_Advisor_Suggestion}Best found: {PIECES}.", null);
            text.SetTextVariable("PIECES", PieceList(suggestion.Pieces));
            return text.ToString();
        }

        /// <summary>The numbers of a suggested design; empty when the search suggests nothing.</summary>
        public static string SuggestionDetail(SuggestionData suggestion)
        {
            if (suggestion.Key != AdvisorSuggestionKey.Suggestion)
            {
                return string.Empty;
            }

            var text = suggestion.Difficulty > suggestion.Skill
                ? new TextObject(
                    "{=SmithingSuite_Advisor_SuggestionAboveSkill}Needs crafting skill {DIFFICULTY}, this smith has "
                    + "{SKILL}: quality will suffer. Combat score {COMBAT_TOTAL}, sale value {GOLD} gold{BUDGET_NOTE}.", null)
                : new TextObject(
                    "{=SmithingSuite_Advisor_SuggestionResult}Combat score {COMBAT_TOTAL}, sale value {GOLD} gold, "
                    + "difficulty {DIFFICULTY} / skill {SKILL}{BUDGET_NOTE}.", null);
            text.SetTextVariable("DIFFICULTY", suggestion.Difficulty.ToString());
            text.SetTextVariable("SKILL", suggestion.Skill.ToString());
            text.SetTextVariable("COMBAT_TOTAL", Whole(suggestion.CombatTotal));
            text.SetTextVariable("GOLD", Gold(suggestion.SaleValue));
            // The separating space is concatenated OUTSIDE the localised literal: a "{=id}" value
            // that begins with whitespace is a needlessly fragile thing to rely on, and a translator
            // should not have to preserve a leading space to keep the sentence spaced correctly.
            text.SetTextVariable("BUDGET_NOTE", suggestion.BudgetExhausted
                ? " " + Localized("{=SmithingSuite_Advisor_BudgetExhausted}(search budget exhausted - best found so far)")
                : string.Empty);

            // Concatenated for the same reason as the budget note above.
            return suggestion.ForOrder
                ? text + " " + Localized("{=SmithingSuite_Advisor_OrderMet}Fills the crafting order (checked without a quality modifier).")
                : text.ToString();
        }

        private static string PieceList(IReadOnlyList<SuggestionPiece> pieces)
        {
            return string.Join(", ", pieces.Select(RenderPiece));
        }

        /// <summary>One piece; its size is named only when it is not the normal 100 %.</summary>
        private static string RenderPiece(SuggestionPiece piece)
        {
            var text = new TextObject(piece.ScalePercentage == 100
                ? "{=SmithingSuite_Advisor_SuggestionPiece}{PIECE_KIND} {PIECE_NAME}"
                : "{=SmithingSuite_Advisor_SuggestionPieceScaled}{PIECE_KIND} {PIECE_NAME} ({SCALE}%)", null);
            text.SetTextVariable("PIECE_KIND", PieceKindWord(piece.Kind));
            // Display name, id when the engine gave none (SuggestionPiece.ShownName).
            text.SetTextVariable("PIECE_NAME", piece.ShownName);
            text.SetTextVariable("SCALE", piece.ScalePercentage.ToString());
            return text.ToString();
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
                ? Localized("{=SmithingSuite_Advisor_Mode_Thrust}thrust")
                : Localized("{=SmithingSuite_Advisor_Mode_Swing}swing");
        }

        private static string ContextWord(MountedContext context)
        {
            return context == MountedContext.Mounted
                ? Localized("{=SmithingSuite_Advisor_Context_Mounted}mounted")
                : Localized("{=SmithingSuite_Advisor_Context_OnFoot}on foot");
        }

        private static string DamageTypeWord(DamageKind kind)
        {
            switch (kind)
            {
                case DamageKind.Cut:
                    return Localized("{=SmithingSuite_Advisor_DamageType_Cut}Cut");
                case DamageKind.Pierce:
                    return Localized("{=SmithingSuite_Advisor_DamageType_Pierce}Pierce");
                case DamageKind.Blunt:
                    return Localized("{=SmithingSuite_Advisor_DamageType_Blunt}Blunt");
                default:
                    // An engine damage type outside the three the armour model covers (e.g. vanilla's
                    // Invalid = -1): name nothing rather than print a raw ordinal at the player.
                    return string.Empty;
            }
        }

        // ---- Number formatting --------------------------------------------------------------
        //
        // The format specifiers below are the ones the advisor already used before these strings
        // became TextObjects, so the rendered text does not change. Numbers are pre-formatted into
        // string variables rather than passed as numeric ones because no advisor sentence carries a
        // COUNT: every number here is a measurement (damage, speed, length, armour value, gold,
        // percentage), so none of them drives a plural form or any other numeric condition.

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

        private static string Precise(float value)
        {
            return value.ToString("F1", GameCulture());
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
        /// The value column of one axis row: whole numbers without ".0", the sale value as whole gold with
        /// its unit (UI principle 3). Plain text, because the advisor's TextWidget has no icon markup.
        /// </summary>
        public static string AxisValue(AdvisorAxisKind kind, float value)
        {
            if (kind == AdvisorAxisKind.SaleValue)
            {
                var text = new TextObject("{=SmithingSuite_Advisor_GoldAmount}{GOLD} gold", null);
                text.SetTextVariable("GOLD", Gold(value));
                return text.ToString();
            }

            return AdvisorNumberFormat.Stat(value, GameCulture());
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
