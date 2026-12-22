using System.Linq;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>Tests for <see cref="DesignFingerprint"/>: the advisor's change detection and optimizer seed (T-0620).</summary>
    public class DesignFingerprintTests
    {
        private static DesignFingerprint Design(int blade = 100, int guard = 100, int handle = 100, int pommel = 100,
            int skill = 150, string template = "OneHandedSword", string bladeId = "blade")
        {
            return new DesignFingerprint(template, skill,
                new SlotPiece(bladeId, 3, blade), new SlotPiece("guard", 2, guard),
                new SlotPiece("handle", 2, handle), new SlotPiece("pommel", 1, pommel));
        }

        [Fact]
        public void Same_design_is_unchanged()
        {
            Assert.True(Design().Equals(Design()));
        }

        [Theory]
        [InlineData(110, 100, 100, 100)]
        [InlineData(100, 90, 100, 100)]
        [InlineData(100, 100, 105, 100)]
        [InlineData(100, 100, 100, 95)]
        public void A_scale_only_change_counts_as_changed(int blade, int guard, int handle, int pommel)
        {
            Assert.False(Design().Equals(Design(blade, guard, handle, pommel)));
        }

        [Fact]
        public void Piece_template_and_skill_changes_count_as_changed()
        {
            Assert.False(Design().Equals(Design(bladeId: "other")));
            Assert.False(Design().Equals(Design(template: "TwoHandedSword")));
            Assert.False(Design().Equals(Design(skill: 151)));
        }

        [Fact]
        public void The_seed_carries_the_real_scales_slots_and_names()
        {
            DesignCandidate seed = Design(110, 90, 105, 95).ToCandidate(slot => "name" + slot);

            Assert.Equal("OneHandedSword", seed.TemplateId);
            Assert.Equal(new[] { 0, 1, 2, 3 }, seed.Pieces.Select(p => p.PieceType));
            Assert.Equal(new[] { 110, 90, 105, 95 }, seed.Pieces.Select(p => p.ScalePercentage));
            Assert.Equal(new[] { 3, 2, 2, 1 }, seed.Pieces.Select(p => p.PieceTier));
            Assert.Equal(new[] { "name0", "name1", "name2", "name3" }, seed.Pieces.Select(p => p.DisplayName));
        }

        [Fact]
        public void Empty_slots_are_left_out_of_the_seed_and_keep_their_slot_index()
        {
            var design = new DesignFingerprint("Mace", 10, new SlotPiece("head", 1, 108), default(SlotPiece),
                new SlotPiece("grip", 1, 92), default(SlotPiece));

            DesignCandidate seed = design.ToCandidate();

            Assert.Equal(new[] { 0, 2 }, seed.Pieces.Select(p => p.PieceType));
            Assert.Equal("head@108,-,grip@92,-", design.DescribePieces());
        }
    }
}
