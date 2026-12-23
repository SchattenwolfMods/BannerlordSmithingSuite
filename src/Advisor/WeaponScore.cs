using System;
using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Advisor
{
    /// <summary>
    /// One named, explained facet of a weapon's score. The user's whole complaint about vanilla's
    /// crafting screen is that it shows numbers with no judgement (SPEC-SLICE4-5.md "Problem") - so
    /// every axis must be able to say why its value is what it is (AC10). It says so as DATA - an
    /// <see cref="AdvisorAxisKind"/> and an <see cref="AxisReason"/> - not as a rendered English
    /// sentence: this layer is engine-free (no <c>TextObject</c>) so that it can be unit-tested on the
    /// host SDK, which would otherwise doom the advisor's most visible feature to being English-only.
    /// </summary>
    public sealed class ScoreAxis
    {
        public AdvisorAxisKind Kind { get; }
        public float Value { get; }
        public AxisReason Reason { get; }

        /// <summary>The weapon class's strong value on this axis; 0 for an axis outside the combat score.</summary>
        public float Reference { get; }

        /// <summary>The weight this axis had in the combat score.</summary>
        public float Weight { get; }

        /// <summary><see cref="Value"/> as a share of <see cref="Reference"/>: what the weights apply to.</summary>
        public float Share
        {
            get { return Reference > 0f ? Value / Reference : 0f; }
        }

        public ScoreAxis(AdvisorAxisKind kind, float value, AxisReason reason, float reference = 0f, float weight = 0f)
        {
            Kind = kind;
            Value = value;
            Reason = reason;
            Reference = reference;
            Weight = weight;
        }
    }

    /// <summary>
    /// The scored result for one <see cref="WeaponStats"/>: named axes for display, a combat total
    /// for ranking, and sale value kept strictly separate (AC11) - the user sells crafted weapons as
    /// income, so "best fighter" and "best earner" must stay two different, comparable numbers
    /// rather than one blended figure that quietly favours whichever the weights happen to prefer.
    /// </summary>
    public sealed class WeaponScore
    {
        public IReadOnlyList<ScoreAxis> Axes { get; }

        /// <summary>
        /// The weighted average of the combat axes' shares of their references, in percent (100 = as
        /// strong on every weighted axis as the reference). Never includes <see cref="SaleValue"/>.
        /// </summary>
        public float CombatTotal { get; }

        public float SaleValue { get; }

        public WeaponScore(IReadOnlyList<ScoreAxis> axes, float combatTotal, float saleValue)
        {
            Axes = axes;
            CombatTotal = combatTotal;
            SaleValue = saleValue;
        }
    }

    /// <summary>
    /// Turns engine-produced <see cref="WeaponStats"/> into a <see cref="WeaponScore"/>. Reads
    /// effective damage through <see cref="ArmourModel"/> rather than raw damage - that is the whole
    /// reason this scorer exists instead of just displaying the numbers the crafting screen already
    /// shows (see SPEC-SLICE4-5.md "The armour model").
    /// </summary>
    public static class WeaponScorer
    {
        // Representative armour tiers from SPEC-SLICE4-5.md ("WeaponScore bullet"). The composite
        // score is anchored to the middle tier; light/heavy are carried in the reason only, so
        // the player sees how the weapon's standing shifts across armour rather than a single point
        // sample presented as the whole truth.
        private const float LightArmourTier = 20f;
        private const float MediumArmourTier = 40f;
        private const float HeavyArmourTier = 60f;

        public static WeaponScore Score(WeaponStats stats, MountedContext context, ScoreWeights weights, ScoreReference reference)
        {
            if (stats == null)
            {
                throw new ArgumentNullException(nameof(stats));
            }
            if (weights == null)
            {
                throw new ArgumentNullException(nameof(weights));
            }

            if (reference == null)
            {
                throw new ArgumentNullException(nameof(reference));
            }

            var attack = BestAttack(stats);
            var chosenMode = attack.Mode;
            var chosenSpeed = attack.Speed;
            var chosenDamage = attack.Damage;
            var chosenDamageType = attack.DamageType;
            var chosenEffectiveAtMedium = attack.EffectiveAtMedium;

            var effectiveAtLight = ArmourModel.EffectiveDamage(chosenDamage, chosenDamageType, LightArmourTier);
            var effectiveAtHeavy = ArmourModel.EffectiveDamage(chosenDamage, chosenDamageType, HeavyArmourTier);

            var effectiveDamageAxis = new ScoreAxis(
                AdvisorAxisKind.EffectiveDamage,
                chosenEffectiveAtMedium,
                AxisReason.EffectiveDamage(
                    chosenMode,
                    chosenDamageType,
                    chosenDamage,
                    LightArmourTier,
                    MediumArmourTier,
                    HeavyArmourTier,
                    effectiveAtLight,
                    chosenEffectiveAtMedium,
                    effectiveAtHeavy),
                reference.EffectiveDamage,
                weights.EffectiveDamageWeight);

            var attackSpeedAxis = new ScoreAxis(
                AdvisorAxisKind.AttackSpeed,
                chosenSpeed,
                AxisReason.AttackSpeed(chosenMode, chosenSpeed),
                reference.AttackSpeed,
                weights.AttackSpeedWeight);

            var reachAxis = new ScoreAxis(
                AdvisorAxisKind.Reach,
                stats.WeaponLength,
                AxisReason.Reach(stats.WeaponLength),
                reference.Reach,
                weights.ReachWeight);

            var handlingAxis = new ScoreAxis(
                AdvisorAxisKind.Handling,
                stats.Handling,
                AxisReason.Handling(stats.Handling),
                reference.Handling,
                weights.HandlingWeight);

            var saleValueAxis = new ScoreAxis(
                AdvisorAxisKind.SaleValue,
                stats.Value,
                AxisReason.SaleValue(stats.Value));

            var axes = new List<ScoreAxis>
            {
                effectiveDamageAxis,
                attackSpeedAxis,
                reachAxis,
                handlingAxis,
                saleValueAxis,
            };

            // Each axis counts as its share of the class reference: the raw numbers are on very
            // different scales (damage around 15, speed around 100), so summing them made speed decide
            // nearly everything. Sale value has no weight (AC11) - it is read from WeaponScore.SaleValue.
            var weightSum = axes.Sum(axis => axis.Weight);
            var combatTotal = weightSum > 0f ? 100f * axes.Sum(axis => axis.Weight * axis.Share) / weightSum : 0f;

            return new WeaponScore(axes, combatTotal, stats.Value);
        }

        /// <summary>
        /// A weapon swings and thrusts differently - reporting swing's speed next to thrust's damage
        /// would describe an attack the weapon cannot make. So one mode is committed to, whichever gets
        /// more through the anchor armour, and every axis follows it.
        /// </summary>
        internal static Attack BestAttack(WeaponStats stats)
        {
            var swing = ArmourModel.EffectiveDamage(stats.SwingDamage, stats.SwingDamageType, MediumArmourTier);
            var thrust = ArmourModel.EffectiveDamage(stats.ThrustDamage, stats.ThrustDamageType, MediumArmourTier);
            return thrust > swing
                ? new Attack(AttackMode.Thrust, stats.ThrustSpeed, stats.ThrustDamage, stats.ThrustDamageType, thrust)
                : new Attack(AttackMode.Swing, stats.SwingSpeed, stats.SwingDamage, stats.SwingDamageType, swing);
        }

        internal struct Attack
        {
            public readonly AttackMode Mode;
            public readonly float Speed;
            public readonly float Damage;
            public readonly DamageKind DamageType;
            public readonly float EffectiveAtMedium;

            public Attack(AttackMode mode, float speed, float damage, DamageKind damageType, float effectiveAtMedium)
            {
                Mode = mode;
                Speed = speed;
                Damage = damage;
                DamageType = damageType;
                EffectiveAtMedium = effectiveAtMedium;
            }
        }
    }
}
