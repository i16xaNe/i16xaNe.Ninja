using System;
using System.Globalization;

namespace i16xaNe.Ninja;

public static class Extensions
{
    // the same look everywhere, whatever the Windows language: a dot for decimals, a space between thousands
    private static readonly string[] NumberFormats = ["#,##0", "#,##0.#", "#,##0.##", "#,##0.###"];

    /// <summary>A number for the tooltip: up to <paramref name="decimals"/> decimals, and "1/N" for values below <paramref name="maxInvertValue"/>.</summary>
    public static string FormatNumber(this double number, int decimals, double maxInvertValue = 0)
    {
        if (double.IsNaN(number))
        {
            return "NaN";
        }

        if (number == 0)
        {
            return "0";
        }

        if (Math.Abs(number) <= 1e-10)
        {
            return "~0";
        }

        if (Math.Abs(number) < maxInvertValue)
        {
            // invariant like every other number: a Russian Windows wrote "1/2,5"
            return "1/" + Math.Round((decimal)(1 / number), 1).ToString("#.#", CultureInfo.InvariantCulture);
        }

        decimals = Math.Clamp(decimals, 0, NumberFormats.Length - 1);
        return Math.Round((decimal)number, decimals).ToString(NumberFormats[decimals], CultureInfo.InvariantCulture).Replace(',', ' ');
    }
}
