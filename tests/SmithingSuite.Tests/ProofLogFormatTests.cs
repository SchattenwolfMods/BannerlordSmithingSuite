using System;
using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>The proof log's formatters (Slice 11): line shape, quoting, grouping, run and day lines.</summary>
    public class ProofLogFormatTests
    {
        private const string Ts = "08:00:00.000";

        private static SmithSnapshot Smith(string id, string name, int stamina, int smeltCost = 10, int refineCost = 5)
            => new SmithSnapshot(id, name, stamina, 100, smeltCost, refineCost, null);

        [Fact]
        public void Line_has_timestamp_proof_tag_tag_and_key_value_pairs()
        {
            Assert.Equal("[08:00:00.000] [PROOF] UI button=ExecuteButton result=ok",
                ProofFormat.Line(Ts, "UI", "button", "ExecuteButton", "result", "ok"));
        }

        [Theory]
        [InlineData("plain", "plain")]
        [InlineData("two words", "\"two words\"")]
        [InlineData("", "\"\"")]
        [InlineData("say \"hi\"", "\"say 'hi'\"")]
        [InlineData("a\r\nb", "\"a  b\"")]
        [InlineData("80->65", "80->65")]
        public void Value_quotes_only_what_needs_it_and_never_breaks_the_line(string input, string expected)
        {
            Assert.Equal(expected, ProofFormat.Value(input));
        }

        [Fact]
        public void Line_stays_one_line_even_for_hostile_values()
        {
            string line = ProofFormat.Line(Ts, "UI", "result", "a\nb\r\nc");

            Assert.DoesNotContain("\n", line);
            Assert.DoesNotContain("\r", line);
        }

        [Fact]
        public void Number_ignores_the_current_culture()
        {
            var previous = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("1.2", ProofFormat.Number(1.2f));
                Assert.Equal("1", ProofFormat.Number(1.0f));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = previous;
            }
        }

        [Fact]
        public void RunStart_names_source_settlement_share_smiths_and_left_out_count()
        {
            string line = ProofFormat.RunStart(Ts, "menu-auto", "Epicrotea", 50,
                new[] { Smith("h1", "Arya", 80), Smith("h2", "Bo Dun", 12) }, 2);

            Assert.Equal("[08:00:00.000] [PROOF] RUN source=menu-auto settlement=Epicrotea share=50 smiths=\"Arya 80/100, Bo Dun 12/100\" leftout=2", line);
        }

        [Fact]
        public void ActionGroup_formats_smelt_with_item_and_refine_with_recipe()
        {
            Assert.Equal("[08:00:00.000] [PROOF] SMELT hero=Arya item=\"Iron Sword\" x=3 stamina=80->50",
                ProofFormat.ActionGroup(Ts, "SMELT", "Arya", "Iron Sword", 3, 80, 50));
            Assert.Equal("[08:00:00.000] [PROOF] REFINE hero=Arya recipe=\"Wood 2 -> Charcoal 3\" x=2 stamina=50->40",
                ProofFormat.ActionGroup(Ts, "REFINE", "Arya", "Wood 2 -> Charcoal 3", 2, 50, 40));
        }

        [Fact]
        public void RunEnd_lists_counts_spent_and_only_the_changed_materials()
        {
            MaterialStock before = TestStock.Of((2, 10), (8, 4), (7, 5));
            MaterialStock after = TestStock.Of((2, 12), (8, 3), (7, 5));

            string line = ProofFormat.RunEnd(Ts, 3, 2, 40, 5, 0, before, after, null);

            Assert.Equal("[08:00:00.000] [PROOF] RUN-END smelted=3 refined=2 spent=40 planned=5 refused=0 mats=Iron2:10->12,Charcoal:4->3", line);
        }

        [Fact]
        public void RunEnd_without_a_run_carries_the_reason_the_player_saw_and_no_materials()
        {
            string line = ProofFormat.RunEnd(Ts, 0, 0, 0, 0, 0, null, null, "Nothing to do this time.");

            Assert.Equal("[08:00:00.000] [PROOF] RUN-END smelted=0 refined=0 spent=0 planned=0 refused=0 note=\"Nothing to do this time.\"", line);
        }

        [Fact]
        public void MaterialChanges_is_empty_when_nothing_changed()
        {
            Assert.Equal(string.Empty, ProofFormat.MaterialChanges(TestStock.Of((2, 1)), TestStock.Of((2, 1))));
        }

        [Fact]
        public void MaterialNames_describe_skips_the_dummy_slots()
        {
            var formula = new RefineFormulaSnapshot(0, 7, 2, 0, 0, 8, 3, 0, 0);

            Assert.Equal("Wood 2 -> Charcoal 3", MaterialNames.Describe(formula));
        }

        [Fact]
        public void ActionLog_folds_consecutive_identical_actions_of_one_smith_with_stamina_before_and_after()
        {
            var arya = Smith("h1", "Arya", 80);
            var bo = Smith("h2", "Bo", 60);
            var log = new ProofActionLog();

            log.Add(arya, true, "Iron Sword");
            log.Add(bo, true, "Iron Sword");
            log.Add(arya, true, "Iron Sword");
            log.Add(arya, true, "Axe");
            log.Add(arya, false, "Wood 2 -> Charcoal 3");
            log.Add(arya, false, "Wood 2 -> Charcoal 3");

            string[] lines = log.Format(Ts).ToArray();
            Assert.Equal(new[]
            {
                "[08:00:00.000] [PROOF] SMELT hero=Arya item=\"Iron Sword\" x=2 stamina=80->60",
                "[08:00:00.000] [PROOF] SMELT hero=Bo item=\"Iron Sword\" x=1 stamina=60->50",
                "[08:00:00.000] [PROOF] SMELT hero=Arya item=Axe x=1 stamina=60->50",
                "[08:00:00.000] [PROOF] REFINE hero=Arya recipe=\"Wood 2 -> Charcoal 3\" x=2 stamina=50->40",
            }, lines);
        }

        [Fact]
        public void Day_without_activity_writes_nothing()
        {
            var day = new DayAccumulator();

            Assert.Null(day.Format(Ts));
        }

        [Fact]
        public void Day_sums_runs_travel_and_material_deltas_then_resets()
        {
            var day = new DayAccumulator();
            day.AddRun(3, 2, 40, TestStock.Of((2, 10), (8, 4)), TestStock.Of((2, 12), (8, 3)));
            day.AddRun(1, 0, 10, TestStock.Of((2, 12), (8, 3)), TestStock.Of((2, 13), (8, 2)));
            day.AddTravel("h1", 5);
            day.AddTravel("h2", 7);
            day.AddTravel("h1", 5);

            string line = day.Format(Ts);

            Assert.Equal("[08:00:00.000] [PROOF] DAY runs=2 smelts=4 refines=2 spent=50 travel_heroes=2 travel_stamina=17 mats=Iron2:+3,Charcoal:-2", line);
            Assert.Null(day.Format(Ts));
        }

        [Fact]
        public void Day_ignores_runs_that_did_nothing_and_writes_travel_alone()
        {
            var day = new DayAccumulator();
            day.AddRun(0, 0, 0, null, null);
            day.AddTravel("h1", 6);

            Assert.Equal("[08:00:00.000] [PROOF] DAY travel_heroes=1 travel_stamina=6", day.Format(Ts));
        }

        [Fact]
        public void No_formatter_leaks_a_drive_path_or_the_windows_user()
        {
            var lines = new List<string>
            {
                LogMarkers.FormatSessionStart(Ts, "1.0.0", "abc1234", true, false, true),
                ProofFormat.RunStart(Ts, "window", "Epicrotea", 50, new[] { Smith("h1", "Arya", 80) }, 0),
                ProofFormat.ActionGroup(Ts, "SMELT", "Arya", "Iron Sword", 1, 80, 70),
                ProofFormat.RunEnd(Ts, 1, 0, 10, 1, 0, TestStock.Of((2, 1)), TestStock.Of((2, 2)), null),
            };

            foreach (string line in lines)
            {
                Assert.DoesNotContain(Environment.UserName, line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(Environment.MachineName, line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(":\\", line);
            }
        }
    }
}
