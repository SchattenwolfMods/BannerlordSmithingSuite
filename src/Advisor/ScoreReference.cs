using System;
using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Advisor
{
    /// <summary>
    /// What counts as a strong value on each combat axis for one weapon class. <see cref="WeaponScorer"/>
    /// divides by it, so the axes are comparable and a weight means the same for damage as for speed.
    /// It is measured once from the class, never from the designs being compared, so their scores stay
    /// comparable with each other.
    /// </summary>
    public sealed class ScoreReference
    {
        /// <summary>Rough one-handed values, used only where the game has nothing of the class to measure.</summary>
        public static readonly ScoreReference Typical = new ScoreReference(30f, 100f, 100f, 100f);

        public float EffectiveDamage { get; }
        public float AttackSpeed { get; }
        public float Reach { get; }
        public float Handling { get; }

        public ScoreReference(float effectiveDamage, float attackSpeed, float reach, float handling)
        {
            EffectiveDamage = effectiveDamage;
            AttackSpeed = attackSpeed;
            Reach = reach;
            Handling = handling;
        }

        /// <summary>Measures the class: near its top on each axis, for the attack <see cref="WeaponScorer"/> would use.</summary>
        public static ScoreReference From(IEnumerable<WeaponStats> weapons)
        {
            if (weapons == null)
            {
                throw new ArgumentNullException(nameof(weapons));
            }

            var all = weapons.ToList();
            var attacks = all.Select(WeaponScorer.BestAttack).ToList();
            return new ScoreReference(
                NearTheTop(attacks.Select(attack => attack.EffectiveAtMedium), Typical.EffectiveDamage),
                NearTheTop(attacks.Select(attack => attack.Speed), Typical.AttackSpeed),
                NearTheTop(all.Select(weapon => weapon.WeaponLength), Typical.Reach),
                NearTheTop(all.Select(weapon => weapon.Handling), Typical.Handling));
        }

        // The 95th percentile (nearest rank), but never the single highest value: a class with fewer than twenty
        // weapons would otherwise take its scale from one freak or modded weapon.
        private static float NearTheTop(IEnumerable<float> values, float fallback)
        {
            var sorted = values.OrderBy(value => value).ToList();
            if (sorted.Count == 0)
            {
                return fallback;
            }

            var rank = (sorted.Count * 95 + 99) / 100 - 1;
            var nearTop = sorted[Math.Max(0, Math.Min(rank, sorted.Count - 2))];
            return nearTop > 0f ? nearTop : fallback;
        }
    }
}
