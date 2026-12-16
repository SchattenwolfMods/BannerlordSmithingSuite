using System;
using System.Globalization;

namespace SmithingSuite.Advisor
{
    /// <summary>
    /// How the advisor popup prints its numbers (UI principle 3: read at a glance). Engine-free so it is
    /// unit-tested; the culture is a parameter so the UI passes the game's current culture and the tests
    /// pin EN and DE.
    /// </summary>
    public static class AdvisorNumberFormat
    {
        /// <summary>A stat value: whole numbers without a decimal ("94"), otherwise one decimal ("10.1").</summary>
        public static string Stat(float value, CultureInfo culture)
        {
            return NoNegativeZero(value.ToString("0.#", culture), culture);
        }

        /// <summary>A gold amount as whole denars with the culture's thousands separator ("1,250" / "1.250").</summary>
        public static string Gold(float value, CultureInfo culture)
        {
            return NoNegativeZero(((float)Math.Round(value, MidpointRounding.AwayFromZero)).ToString("N0", culture), culture);
        }

        // A tiny negative value rounds to "-0" on some runtimes; the player should read "0".
        private static string NoNegativeZero(string text, CultureInfo culture)
        {
            return text == culture.NumberFormat.NegativeSign + "0" ? "0" : text;
        }
    }
}
