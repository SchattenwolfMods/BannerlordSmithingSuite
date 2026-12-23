using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Advisor;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// The <see cref="ScoreReference"/> of a weapon class, measured on every weapon of that class the game
    /// has loaded. Weapons the player forged are left out, so forging does not move the yardstick. Each
    /// class is measured once per instance.
    /// </summary>
    internal sealed class EngineScoreReference
    {
        private readonly Dictionary<WeaponClass, ScoreReference> _byClass = new Dictionary<WeaponClass, ScoreReference>();

        /// <param name="usageId">The usage being rated; null = the primary usage of <paramref name="current"/>.</param>
        /// <param name="current">The item on screen.</param>
        internal ScoreReference For(string usageId, ItemObject current)
        {
            WeaponDescription usage = string.IsNullOrEmpty(usageId)
                ? null
                : MBObjectManager.Instance.GetObject<WeaponDescription>(usageId);
            WeaponClass weaponClass = usage?.WeaponClass ?? current?.PrimaryWeapon?.WeaponClass ?? WeaponClass.Undefined;

            if (!_byClass.TryGetValue(weaponClass, out ScoreReference reference))
            {
                reference = ScoreReference.From(MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                    .Where(item => !item.IsCraftedByPlayer && item.WeaponComponent != null)
                    .SelectMany(item => item.Weapons
                        .Where(weapon => weapon.WeaponClass == weaponClass)
                        .Select(weapon => EngineDesignEvaluator.ToWeaponStats(weapon, item))));
                _byClass.Add(weaponClass, reference);
            }

            return reference;
        }
    }
}
