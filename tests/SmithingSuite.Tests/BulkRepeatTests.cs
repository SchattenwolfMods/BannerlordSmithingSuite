using System.Collections.Generic;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>Slice 16 (AC1): the repeat count logic of Shift / Ctrl, bulk smelt selection, modifier source and the BULK proof line.</summary>
    public class BulkRepeatTests
    {
        /// <summary>A stepper with a finite supply; each step uses one unit and records how often it was asked.</summary>
        private sealed class Supply : IBulkStepper
        {
            private readonly BulkStop _whenEmpty;
            private readonly bool _stepProgresses;

            public Supply(int units, BulkStop whenEmpty = BulkStop.Materials, bool stepProgresses = true)
            {
                Units = units;
                _whenEmpty = whenEmpty;
                _stepProgresses = stepProgresses;
            }

            public int Units { get; private set; }

            public int Steps { get; private set; }

            public BulkStop? WhyBlocked()
            {
                return Units > 0 ? (BulkStop?)null : _whenEmpty;
            }

            public bool Step()
            {
                Steps++;
                if (_stepProgresses)
                {
                    Units--;
                }

                return _stepProgresses;
            }
        }

        [Theory]
        [InlineData(BulkModifier.None, 1)]
        [InlineData(BulkModifier.Shift, 5)]
        [InlineData(BulkModifier.Ctrl, BulkRepeat.CtrlCeiling)]
        public void Cap_is_one_five_or_the_ceiling(BulkModifier modifier, int expected)
        {
            Assert.Equal(expected, BulkRepeat.Cap(modifier));
        }

        [Fact]
        public void Shift_caps_at_five_even_with_more_supply()
        {
            var supply = new Supply(20);
            BulkResult result = BulkRepeat.Run(BulkModifier.Shift, supply);
            Assert.Equal(5, result.Done);
            Assert.Equal(BulkStop.Cap, result.Stop);
            Assert.Equal(5, supply.Steps);
        }

        [Fact]
        public void Shift_stops_early_when_the_supply_runs_out_and_names_the_reason()
        {
            BulkResult result = BulkRepeat.Run(BulkModifier.Shift, new Supply(3, BulkStop.Stamina));
            Assert.Equal(3, result.Done);
            Assert.Equal(BulkStop.Stamina, result.Stop);
        }

        [Fact]
        public void Ctrl_runs_until_the_first_impossible_step()
        {
            var supply = new Supply(23, BulkStop.Materials);
            BulkResult result = BulkRepeat.Run(BulkModifier.Ctrl, supply);
            Assert.Equal(23, result.Done);
            Assert.Equal(BulkStop.Materials, result.Stop);
            Assert.Equal(23, supply.Steps);
        }

        [Fact]
        public void Ctrl_with_nothing_possible_does_zero_steps()
        {
            var supply = new Supply(0, BulkStop.Items);
            BulkResult result = BulkRepeat.Run(BulkModifier.Ctrl, supply);
            Assert.Equal(0, result.Done);
            Assert.Equal(BulkStop.Items, result.Stop);
            Assert.Equal(0, supply.Steps);
        }

        [Fact]
        public void A_plain_run_is_exactly_one_step()
        {
            var supply = new Supply(9);
            BulkResult result = BulkRepeat.Run(BulkModifier.None, supply);
            Assert.Equal(1, result.Done);
            Assert.Equal(1, supply.Steps);
        }

        [Fact]
        public void A_step_that_changes_nothing_ends_the_loop_instead_of_spinning()
        {
            var supply = new Supply(9, stepProgresses: false);
            BulkResult result = BulkRepeat.Run(BulkModifier.Ctrl, supply);
            Assert.Equal(0, result.Done);
            Assert.Equal(BulkStop.NoProgress, result.Stop);
            Assert.Equal(1, supply.Steps);
        }

        [Fact]
        public void Ctrl_stops_at_the_ceiling_with_a_supply_that_never_ends()
        {
            BulkResult result = BulkRepeat.Run(BulkModifier.Ctrl, new Supply(int.MaxValue));
            Assert.Equal(BulkRepeat.CtrlCeiling, result.Done);
            Assert.Equal(BulkStop.Cap, result.Stop);
        }

        [Theory]
        [InlineData(false, false, BulkModifier.None)]
        [InlineData(true, false, BulkModifier.Shift)]
        [InlineData(false, true, BulkModifier.Ctrl)]
        [InlineData(true, true, BulkModifier.Ctrl)]
        public void Ctrl_wins_over_Shift(bool shift, bool ctrl, BulkModifier expected)
        {
            Assert.Equal(expected, BulkRepeat.Resolve(shift, ctrl));
        }

        [Fact]
        public void Modifier_source_is_the_override_first_then_the_source_then_none()
        {
            ModifierKeys.Override = null;
            ModifierKeys.Source = null;
            try
            {
                Assert.Equal(BulkModifier.None, ModifierKeys.Read());
                ModifierKeys.Source = ModifierKeys.Fixed(BulkModifier.Shift);
                Assert.Equal(BulkModifier.Shift, ModifierKeys.Read());
                ModifierKeys.Override = ModifierKeys.Fixed(BulkModifier.Ctrl);
                Assert.Equal(BulkModifier.Ctrl, ModifierKeys.Read());
                ModifierKeys.Override = ModifierKeys.Fixed(BulkModifier.None);
                Assert.Equal(BulkModifier.None, ModifierKeys.Read());
            }
            finally
            {
                ModifierKeys.Override = null;
                ModifierKeys.Source = null;
            }
        }

        private static BulkSmeltStack Stack(string key, string itemId, string name, int count, bool locked = false)
        {
            return Guarded(key, itemId, name, count, locked);
        }

        private static BulkSmeltStack Guarded(string key, string itemId, string name, int count, bool locked = false,
            bool crafted = false, ItemQualityLevel quality = ItemQualityLevel.Common, int value = 100, int maxValue = 0)
        {
            var candidate = new SmeltCandidate(itemId, name, count, locked, value, "", false, key,
                SmeltCandidate.VanillaCharcoalDelta, crafted, quality, false);
            return new BulkSmeltStack(candidate, name, new SmeltGuardRules(maxValue));
        }

        [Fact]
        public void Bulk_smelt_skips_every_stack_the_automation_guard_protects()
        {
            var stacks = new[]
            {
                Guarded("fine", "k", "Fine", 1, quality: ItemQualityLevel.Fine),
                Guarded("master", "k", "Masterwork", 1, quality: ItemQualityLevel.Masterwork),
                Guarded("legend", "k", "Legendary", 1, quality: ItemQualityLevel.Legendary),
                Guarded("own", "k", "Crafted", 1, crafted: true),
                Guarded("rich", "k", "Expensive", 1, value: 501, maxValue: 500),
                Guarded("locked", "k", "Locked", 1, locked: true),
                Guarded("plain", "k", "Plain", 2, value: 500, maxValue: 500),
                Guarded("poor", "k", "Rusty", 1, quality: ItemQualityLevel.Poor)
            };

            List<BulkSmeltStack> eligible = BulkSmeltSelection.Eligible(stacks, "k");

            // Quality and own work protect nothing: only the value limit and the lock do (value == limit is not above it).
            Assert.Equal(new[] { "fine", "master", "legend", "own", "plain", "poor" }, eligible.ConvertAll(s => s.Key).ToArray());
            Assert.Equal(7, BulkSmeltSelection.Planned(eligible, BulkModifier.Ctrl));
            Assert.True(stacks[4].IsProtected);
            Assert.True(stacks[5].IsProtected);
            Assert.False(stacks[0].IsProtected);
        }

        [Fact]
        public void Bulk_smelt_takes_only_the_selected_kind_and_skips_locked_stacks()
        {
            var stacks = new List<BulkSmeltStack>
            {
                Stack("falchion", "falchion", "Falchion", 3),
                Stack("falchion_fine", "falchion", "Fine Falchion", 2, locked: true),
                Stack("axe", "axe", "Axe", 9),
                Stack("falchion_masterwork", "falchion", "Masterwork Falchion", 4)
            };

            List<BulkSmeltStack> eligible = BulkSmeltSelection.Eligible(stacks, "falchion");

            Assert.Equal(new[] { "falchion", "falchion_masterwork" }, eligible.ConvertAll(s => s.Key).ToArray());
            Assert.Equal(7, BulkSmeltSelection.Total(eligible));
        }

        [Fact]
        public void Bulk_smelt_with_only_locked_stacks_has_nothing_left()
        {
            var stacks = new[] { Stack("falchion", "falchion", "Falchion", 3, locked: true) };
            Assert.Null(BulkSmeltSelection.First(stacks, "falchion"));
            Assert.Empty(BulkSmeltSelection.Eligible(stacks, "falchion"));
        }

        [Fact]
        public void Bulk_smelt_ignores_empty_stacks_and_null_input()
        {
            Assert.Empty(BulkSmeltSelection.Eligible(new[] { Stack("a", "a", "A", 0) }, "a"));
            Assert.Empty(BulkSmeltSelection.Eligible(null, "a"));
            Assert.Equal(0, BulkSmeltSelection.Total(null));
        }

        [Fact]
        public void Bulk_smelt_loop_stops_with_items_when_no_unlocked_stack_of_the_kind_is_left()
        {
            // Two unlocked stacks of 2 and 1 pieces, one locked stack that must stay: Ctrl smelts exactly 3, then "items".
            var counts = new Dictionary<string, int> { { "a", 2 }, { "b", 1 } };
            var stepper = new StackStepper(counts);
            BulkResult result = BulkRepeat.Run(BulkModifier.Ctrl, stepper);
            Assert.Equal(3, result.Done);
            Assert.Equal(BulkStop.Items, result.Stop);
        }

        private sealed class StackStepper : IBulkStepper
        {
            private readonly Dictionary<string, int> _counts;

            public StackStepper(Dictionary<string, int> counts)
            {
                _counts = counts;
            }

            private List<BulkSmeltStack> Stacks()
            {
                var list = new List<BulkSmeltStack>();
                foreach (KeyValuePair<string, int> entry in _counts)
                {
                    list.Add(Guarded(entry.Key, "kind", entry.Key, entry.Value));
                }

                list.Add(Guarded("locked", "kind", "Locked", 5, locked: true));
                return list;
            }

            public BulkStop? WhyBlocked()
            {
                return BulkSmeltSelection.First(Stacks(), "kind") == null ? BulkStop.Items : (BulkStop?)null;
            }

            public bool Step()
            {
                string key = BulkSmeltSelection.First(Stacks(), "kind").Key;
                _counts[key]--;
                return true;
            }
        }

        [Fact]
        public void Shift_smelts_in_list_order_even_when_a_later_stack_was_selected_and_the_dialog_names_that_order()
        {
            // The player selected the second stack ("Fine Falchion"), the list starts with "Falchion". The bulk step always
            // takes the first eligible stack, so the pieces go in list order - the same order Summary names.
            var stacks = new List<BulkSmeltStack>
            {
                Stack("a", "k", "Falchion", 3),
                Stack("b", "k", "Fine Falchion", 4)
            };
            var smelted = new List<string>();
            string named = BulkSmeltSelection.Summary(BulkSmeltSelection.Eligible(stacks, "k"), 5);
            string firstKey = BulkSmeltSelection.First(stacks, "k").Key;
            var stepper = new OrderStepper(stacks, smelted);

            BulkRepeat.Run(BulkModifier.Shift, stepper);

            Assert.Equal(new[] { "a", "a", "a", "b", "b" }, smelted.ToArray());
            Assert.Equal("3x Falchion, 2x Fine Falchion", named);
            Assert.Equal("a", firstKey);
        }

        private sealed class OrderStepper : IBulkStepper
        {
            private readonly List<BulkSmeltStack> _stacks;
            private readonly List<string> _smelted;

            public OrderStepper(List<BulkSmeltStack> stacks, List<string> smelted)
            {
                _stacks = stacks;
                _smelted = smelted;
            }

            public BulkStop? WhyBlocked()
            {
                return BulkSmeltSelection.First(_stacks, "k") == null ? BulkStop.Items : (BulkStop?)null;
            }

            public bool Step()
            {
                BulkSmeltStack first = BulkSmeltSelection.First(_stacks, "k");
                _smelted.Add(first.Key);
                int index = _stacks.IndexOf(first);
                _stacks[index] = Guarded(first.Key, first.ItemId, first.Name, first.Count - 1, first.IsProtected);
                return true;
            }
        }

        [Fact]
        public void Stop_codes_are_the_lower_case_names_including_error()
        {
            Assert.Equal("error", BulkRepeat.StopCode(BulkStop.Error));
            Assert.Equal("reserve", BulkRepeat.StopCode(BulkStop.Reserve));
        }

        [Fact]
        public void Two_stacks_with_the_same_name_one_locked_only_the_unlocked_one_is_taken_and_named()
        {
            // Same item, same display name (a locked Fine stack next to a plain one): identity is the stack key, not the name.
            var stacks = new List<BulkSmeltStack>
            {
                Stack("maul_fine", "maul", "Makeshift Maul", 4, locked: true),
                Stack("maul", "maul", "Makeshift Maul", 2)
            };

            List<BulkSmeltStack> eligible = BulkSmeltSelection.Eligible(stacks, "maul");

            Assert.Equal(new[] { "maul" }, eligible.ConvertAll(x => x.Key).ToArray());
            Assert.Equal(2, BulkSmeltSelection.Total(eligible));
            Assert.Equal(2, BulkSmeltSelection.Planned(eligible, BulkModifier.Ctrl));
            Assert.Equal("2x Makeshift Maul", BulkSmeltSelection.Summary(eligible, 2));
            Assert.Equal("maul", BulkSmeltSelection.First(stacks, "maul").Key);

            // Once the unlocked stack is used up nothing of the kind is left, although a same-named locked stack remains.
            Assert.Null(BulkSmeltSelection.First(new[] { Stack("maul", "maul", "Makeshift Maul", 0), stacks[0] }, "maul"));
        }

        [Fact]
        public void Planned_is_capped_for_shift_and_complete_for_ctrl()
        {
            var eligible = new[] { Stack("a", "k", "Falchion", 3), Stack("b", "k", "Fine Falchion", 4) };
            Assert.Equal(5, BulkSmeltSelection.Planned(eligible, BulkModifier.Shift));
            Assert.Equal(7, BulkSmeltSelection.Planned(eligible, BulkModifier.Ctrl));
            Assert.Equal(2, BulkSmeltSelection.Planned(new[] { Stack("a", "k", "Falchion", 2) }, BulkModifier.Shift));
        }

        [Fact]
        public void Summary_names_count_and_item_per_stack_and_honours_the_planned_total()
        {
            var eligible = new[] { Stack("a", "k", "Falchion", 3), Stack("b", "k", "Fine Falchion", 4) };
            Assert.Equal("3x Falchion, 4x Fine Falchion", BulkSmeltSelection.Summary(eligible, 7));
            Assert.Equal("3x Falchion, 2x Fine Falchion", BulkSmeltSelection.Summary(eligible, 5));
            Assert.Equal("2x Falchion", BulkSmeltSelection.Summary(eligible, 2));
            Assert.Equal(string.Empty, BulkSmeltSelection.Summary(eligible, 0));
        }

        [Fact]
        public void Bulk_proof_line_has_action_target_mode_asked_done_stop_and_stamina()
        {
            Assert.Equal(
                "[08:00:00.000] [PROOF] BULK action=refine recipe=\"Wood 2 -> Charcoal 3\" mode=ctrl asked=all done=4 stop=materials stamina=80->56",
                ProofFormat.Bulk("08:00:00.000", "refine", "Wood 2 -> Charcoal 3", BulkModifier.Ctrl, 4, BulkStop.Materials, 80, 56));
            Assert.Equal(
                "[08:00:00.000] [PROOF] BULK action=smelt item=Falchion mode=shift asked=5 done=5 stop=cap stamina=90->40",
                ProofFormat.Bulk("08:00:00.000", "smelt", "Falchion", BulkModifier.Shift, 5, BulkStop.Cap, 90, 40));
        }
    }
}
