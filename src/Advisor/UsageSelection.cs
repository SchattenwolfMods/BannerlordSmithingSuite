using System.Collections.Generic;

namespace SmithingSuite.Advisor
{
    /// <summary>
    /// Which usage (vanilla's <c>WeaponDescriptionId</c>, e.g. a bastard sword's one- or two-handed
    /// mode) the advisor works on. Weapons of a crafted item are matched by id: their indexes differ
    /// from design to design.
    /// </summary>
    public static class UsageSelection
    {
        /// <summary>
        /// The id of the usage selected in the forging panel; the primary one without a selection (or
        /// with an index this item does not have); null without weapons.
        /// </summary>
        /// <param name="weaponUsageIds">The crafted item's usage ids, in weapon order.</param>
        /// <param name="selectedUsageIndex">The panel entry's usage index, an index into those weapons.</param>
        public static string SelectedId(IReadOnlyList<string> weaponUsageIds, int? selectedUsageIndex)
        {
            if (weaponUsageIds == null || weaponUsageIds.Count == 0)
            {
                return null;
            }

            int index = selectedUsageIndex ?? 0;
            return weaponUsageIds[index >= 0 && index < weaponUsageIds.Count ? index : 0];
        }

        /// <summary>The weapon with this usage (the primary one for a null id), or -1 when the item lacks it.</summary>
        public static int IndexFor(IReadOnlyList<string> weaponUsageIds, string usageId)
        {
            if (weaponUsageIds == null)
            {
                return -1;
            }

            for (int i = 0; i < weaponUsageIds.Count; i++)
            {
                if (usageId == null || weaponUsageIds[i] == usageId)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>The position of the usage in the panel's list, or -1 when it is not listed.</summary>
        /// <param name="shownUsageIndices">The panel entries' usage indexes, in list order.</param>
        public static int SelectorPositionFor(IReadOnlyList<int> shownUsageIndices, IReadOnlyList<string> weaponUsageIds, string usageId)
        {
            if (shownUsageIndices == null || weaponUsageIds == null || usageId == null)
            {
                return -1;
            }

            for (int position = 0; position < shownUsageIndices.Count; position++)
            {
                int index = shownUsageIndices[position];
                if (index >= 0 && index < weaponUsageIds.Count && weaponUsageIds[index] == usageId)
                {
                    return position;
                }
            }

            return -1;
        }
    }
}
