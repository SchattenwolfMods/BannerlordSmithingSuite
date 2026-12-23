using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>The Suggest Best button is off only while the answer it gave still stands for the design on screen.</summary>
    public class SuggestMemoryTests
    {
        private static readonly SuggestDecision NothingBetter = new SuggestDecision(SuggestOutcome.NothingBetter);

        private static DesignFingerprint Design(string blade = "seed", int scale = 100, int skill = 100, string template = "sword",
            string usage = "OneHandedSword", string order = null)
        {
            return new DesignFingerprint(template, skill, new SlotPiece(blade, 3, scale), new SlotPiece("g", 3, 100),
                new SlotPiece("h", 3, 100), new SlotPiece("p", 3, 100), usage, order);
        }

        private static SuggestMemory Remembering(DesignFingerprint design)
        {
            var memory = new SuggestMemory();
            memory.Remember(NothingBetter, design, MountedContext.OnFoot);
            return memory;
        }

        [Fact]
        public void Before_any_search_nothing_is_known()
        {
            SuggestDecision known = new SuggestMemory().Recall(Design(), MountedContext.OnFoot);

            Assert.Equal(SuggestOutcome.None, known.Outcome);
            Assert.False(known.IsFinal);
        }

        [Fact]
        public void The_answer_stands_for_the_design_it_was_given_for()
        {
            Assert.Same(NothingBetter, Remembering(Design()).Recall(Design(), MountedContext.OnFoot));
        }

        [Theory]
        [InlineData("other", 100, 100, "sword", "OneHandedSword", null)]
        [InlineData("seed", 105, 100, "sword", "OneHandedSword", null)]
        [InlineData("seed", 100, 250, "sword", "OneHandedSword", null)] // another smith: another difficulty cap
        [InlineData("seed", 100, 100, "axe", "OneHandedSword", null)]
        [InlineData("seed", 100, 100, "sword", "OneHandedBastardSword", null)]
        [InlineData("seed", 100, 100, "sword", "OneHandedSword", "lord/a")]
        public void Any_change_makes_it_unknown_and_going_back_recalls_it(string blade, int scale, int skill, string template, string usage, string order)
        {
            SuggestMemory memory = Remembering(Design());

            Assert.Equal(SuggestOutcome.None, memory.Recall(Design(blade, scale, skill, template, usage, order), MountedContext.OnFoot).Outcome);
            Assert.Same(NothingBetter, memory.Recall(Design(), MountedContext.OnFoot));
        }

        [Fact]
        public void The_other_context_was_not_searched()
        {
            Assert.Equal(SuggestOutcome.None, Remembering(Design()).Recall(Design(), MountedContext.Mounted).Outcome);
        }

        [Fact]
        public void For_an_order_the_usage_on_screen_does_not_matter()
        {
            // The search rates the order's own usage, whatever the panel shows.
            SuggestMemory memory = Remembering(Design(order: "lord/a"));

            Assert.Same(NothingBetter, memory.Recall(Design(usage: "OneHandedBastardSword", order: "lord/a"), MountedContext.OnFoot));
            Assert.Equal(SuggestOutcome.None, memory.Recall(Design(order: "lord/b"), MountedContext.OnFoot).Outcome);
        }

        [Fact]
        public void Clearing_forgets_the_answer()
        {
            SuggestMemory memory = Remembering(Design());
            memory.Clear();

            Assert.Equal(SuggestOutcome.None, memory.Recall(Design(), MountedContext.OnFoot).Outcome);
        }

        [Theory]
        [InlineData(SuggestOutcome.None, false)]
        [InlineData(SuggestOutcome.Found, false)]
        [InlineData(SuggestOutcome.NothingBetter, true)]
        [InlineData(SuggestOutcome.NoOrderMatch, true)]
        [InlineData(SuggestOutcome.NothingBuildable, true)]
        [InlineData(SuggestOutcome.NoUnlockedParts, true)]
        [InlineData(SuggestOutcome.NoPartsForUsage, true)]
        public void Only_a_completed_search_without_a_better_design_turns_the_button_off(SuggestOutcome outcome, bool final)
        {
            Assert.Equal(final, new SuggestDecision(outcome).IsFinal);
            Assert.False(new SuggestDecision(outcome, stoppedEarly: true).IsFinal);
        }
    }
}
