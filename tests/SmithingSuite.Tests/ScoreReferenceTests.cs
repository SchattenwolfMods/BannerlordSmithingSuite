using System.Linq;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Tests for <see cref="ScoreReference"/>: the per-class yardstick the combat axes are divided by.
    /// </summary>
    public class ScoreReferenceTests
    {
        private static WeaponStats Weapon(float swingDamage = 40f, float swingSpeed = 90f, float thrustDamage = 0f,
            float thrustSpeed = 85f, float handling = 80f, float length = 95f)
            => new WeaponStats(swingSpeed, swingDamage, DamageKind.Cut, thrustSpeed, thrustDamage, DamageKind.Pierce,
                handling, length, 1.2f, 3, 500);

        // The effective damage the scorer itself reads for a weapon.
        private static float EffectiveDamageOf(WeaponStats stats)
            => WeaponScorer.Score(stats, MountedContext.OnFoot, ScoreWeights.ForContext(MountedContext.OnFoot), ScoreReference.Typical)
                .Axes.First(axis => axis.Kind == AdvisorAxisKind.EffectiveDamage).Value;

        [Fact]
        public void From_OneFreakWeaponDoesNotSetTheScale()
        {
            var ordinary = Weapon();
            var freak = Weapon(swingDamage: 500f, swingSpeed: 300f, handling: 300f, length: 600f);

            var reference = ScoreReference.From(Enumerable.Repeat(ordinary, 39).Concat(new[] { freak }));

            Assert.Equal(EffectiveDamageOf(ordinary), reference.EffectiveDamage, 3);
            Assert.Equal(90f, reference.AttackSpeed, 3);
            Assert.Equal(95f, reference.Reach, 3);
            Assert.Equal(80f, reference.Handling, 3);
        }

        [Fact]
        public void From_OneFreakWeaponDoesNotSetTheScaleOfASmallClass()
        {
            var ordinary = Weapon();
            var freak = Weapon(swingDamage: 500f, swingSpeed: 300f, handling: 300f, length: 600f);

            var reference = ScoreReference.From(Enumerable.Repeat(ordinary, 5).Concat(new[] { freak }));

            Assert.Equal(EffectiveDamageOf(ordinary), reference.EffectiveDamage, 3);
            Assert.Equal(95f, reference.Reach, 3);
        }

        [Fact]
        public void From_SitsNearTheTopOfTheClass()
        {
            // Lengths 1..100: nineteen of twenty weapons are no longer than the reference.
            var reference = ScoreReference.From(Enumerable.Range(1, 100).Select(length => Weapon(length: length)));

            Assert.Equal(95f, reference.Reach, 3);
        }

        [Fact]
        public void From_MeasuresTheAttackTheScorerWouldUse()
        {
            var thruster = Weapon(swingDamage: 10f, swingSpeed: 90f, thrustDamage: 40f, thrustSpeed: 85f);

            var reference = ScoreReference.From(new[] { thruster });

            Assert.Equal(EffectiveDamageOf(thruster), reference.EffectiveDamage, 3);
            Assert.Equal(85f, reference.AttackSpeed, 3);
        }

        [Fact]
        public void From_NothingToMeasureGivesTheTypicalValues()
        {
            var reference = ScoreReference.From(Enumerable.Empty<WeaponStats>());

            Assert.Equal(ScoreReference.Typical.EffectiveDamage, reference.EffectiveDamage);
            Assert.Equal(ScoreReference.Typical.AttackSpeed, reference.AttackSpeed);
            Assert.Equal(ScoreReference.Typical.Reach, reference.Reach);
            Assert.Equal(ScoreReference.Typical.Handling, reference.Handling);
        }

        [Fact]
        public void From_AnAxisNobodyHasAValueOnGivesTheTypicalValueForThatAxisOnly()
        {
            var reference = ScoreReference.From(new[] { Weapon(handling: 0f) });

            Assert.Equal(ScoreReference.Typical.Handling, reference.Handling);
            Assert.Equal(95f, reference.Reach, 3);
        }
    }
}
