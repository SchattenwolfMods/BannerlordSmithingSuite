using System;

namespace SmithingSuite.Advisor
{
    /// <summary>
    /// When a crafting order counts as met, from the numbers vanilla's
    /// <c>CraftingOrder.CheckForBonusesAndPenalties</c> reports for a design without a quality modifier.
    /// </summary>
    public static class OrderRule
    {
        // Above any stat sum: a wrong damage type is further from the order than any stat gap.
        private const float WrongDamageType = 100000f;

        /// <summary>0 when the order is met; otherwise how far off it is, for the search to steer by.</summary>
        public static float Shortfall(float craftedStatsSum, float requiredStatsSum, bool thrustDamageCheck, bool swingDamageCheck)
        {
            float shortfall = Math.Max(0f, requiredStatsSum - craftedStatsSum);
            if (!thrustDamageCheck)
            {
                shortfall += WrongDamageType;
            }

            if (!swingDamageCheck)
            {
                shortfall += WrongDamageType;
            }

            return shortfall;
        }
    }
}
