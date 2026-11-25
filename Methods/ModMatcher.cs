using i16xaNe.Ninja.API.PoeNinja;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace i16xaNe.Ninja;

/// <summary>
/// Tells which poe.ninja line of a unique an item is, by comparing the item's mods with the mods poe.ninja lists for each line.
/// poe.ninja prints a rolled value as its range ("+(60-80) to maximum Life"), the item has the value ("+72 to maximum Life"):
/// a mod fits when its numbers are the line's numbers or lie in the line's ranges. With an English client the words must be the
/// same as well; with another client language only the numbers can be compared.
/// Nothing here depends on ExileApi, so it is tested against saved poe.ninja data on its own.
/// </summary>
internal static class ModMatcher
{
    /// <summary>One mod line: its text with the numbers taken out, and its numbers, each a value or the range a value rolls in.</summary>
    public readonly record struct Pattern(string Template, (double Min, double Max)[] Numbers, bool English);

    // "(15-25)" is a range, anything else made of digits is a number
    private static readonly Regex NumberOrRange = new(@"\((-?\d+(?:\.\d+)?)-(-?\d+(?:\.\d+)?)\)|\d+(?:\.\d+)?", RegexOptions.Compiled);
    private static readonly Regex SignBeforeNumber = new(@"[+\-−]+#", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    /// <summary>The patterns of mod texts; a text of several lines gives one pattern per line.</summary>
    public static Pattern[] Parse(IEnumerable<string> modTexts) =>
        (modTexts ?? [])
        .Where(x => !string.IsNullOrWhiteSpace(x))
        .SelectMany(x => x.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Select(ParseLine)
        .ToArray();

    private static Pattern ParseLine(string line)
    {
        var numbers = new List<(double, double)>();
        var template = NumberOrRange.Replace(line, match =>
        {
            if (match.Groups[1].Success)
            {
                var a = Number(match.Groups[1].Value);
                var b = Number(match.Groups[2].Value);
                // sizes without signs; a range through zero ("+(-13-13)%") starts at zero
                var low = a < 0 != b < 0 ? 0 : Math.Min(Math.Abs(a), Math.Abs(b));
                numbers.Add((low, Math.Max(Math.Abs(a), Math.Abs(b))));
            }
            else
            {
                var value = Number(match.Value);
                numbers.Add((value, value));
            }

            return "#";
        });

        // signs are compared through the numbers' sizes only: "-(20-10)" on poe.ninja is "-15" on the item
        template = Spaces.Replace(SignBeforeNumber.Replace(template, "#"), " ").Trim().ToLowerInvariant();
        return new Pattern(template, numbers.ToArray(), template.All(char.IsAscii));
    }

    private static double Number(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>The item's mod can be this mod of a poe.ninja line.</summary>
    private static bool Fits(Pattern lineMod, Pattern itemMod)
    {
        if (lineMod.Numbers.Length != itemMod.Numbers.Length) return false;
        for (var i = 0; i < lineMod.Numbers.Length; i++)
        {
            // an item value has Min == Max
            var value = itemMod.Numbers[i].Min;
            if (value < lineMod.Numbers[i].Min - 0.0001 || value > lineMod.Numbers[i].Max + 0.0001) return false;
        }

        // the words count only when both are English: a Russian client's text cannot be compared with poe.ninja's
        return !lineMod.English || !itemMod.English || lineMod.Template == itemMod.Template;
    }

    /// <summary>Every mod of the line is one of the item's mods, each item mod used once.</summary>
    public static bool AllFound(Pattern[] lineMods, Pattern[] itemMods)
    {
        if (lineMods.Length > itemMods.Length) return false;
        var assigned = new int[itemMods.Length];
        Array.Fill(assigned, -1);
        var visited = new int[itemMods.Length];

        bool TryAssign(int line, int attempt)
        {
            for (var i = 0; i < itemMods.Length; i++)
            {
                if (visited[i] == attempt || !Fits(lineMods[line], itemMods[i])) continue;
                visited[i] = attempt;
                if (assigned[i] >= 0 && !TryAssign(assigned[i], attempt)) continue;
                assigned[i] = line;
                return true;
            }

            return false;
        }

        // A broad range may take a mod needed by a narrower range. Move its assignment
        // instead of retrying every possible permutation of the item's mods.
        for (var line = 0; line < lineMods.Length; line++)
            if (!TryAssign(line, line + 1)) return false;

        return true;
    }

    /// <summary>
    /// The lines whose explicit mods are all on the item. All lines stay when that tells nothing: no line fits (the item's
    /// mods could not be read as poe.ninja lists them), or every line fits.
    /// </summary>
    public static List<StashOverview.Line> RefineByMods(List<StashOverview.Line> lines, IReadOnlyCollection<string> itemModTexts)
    {
        if (lines.Count < 2 || itemModTexts.Count == 0) return lines;

        var itemMods = Parse(itemModTexts);
        var fitting = lines.Where(line => line.ExplicitPatterns.Length > 0 && AllFound(line.ExplicitPatterns, itemMods)).ToList();
        if (fitting.Count == 0) return lines;

        // when the mods of one line are part of another line's (Shroud of the Lightless: the same mods, plus "Has 2 Abyssal
        // Sockets"), an item with all of them is the line that asks for more
        var most = fitting.Max(line => line.ExplicitPatterns.Length);
        fitting = fitting.Where(line => line.ExplicitPatterns.Length == most).ToList();
        return fitting.Count < lines.Count ? fitting : lines;
    }

    /// <summary>
    /// The item's Foulborn (mutated) mods are exactly the line's: the same number of them, each one found.
    /// An item without any fits the lines without any.
    /// </summary>
    public static bool SameMutatedMods(StashOverview.Line line, Pattern[] itemMutatedMods) =>
        line.MutatedPatterns.Length == itemMutatedMods.Length && AllFound(line.MutatedPatterns, itemMutatedMods);
}
