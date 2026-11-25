using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace i16xaNe.Ninja.API.PoeNinja;

/// <summary>
/// Every poe.ninja item overview (uniques, maps, gems, base types, beasts, cluster jewels...) has the same line shape;
/// only the fields the plugin reads are kept, the rest of the JSON is skipped while reading.
/// The lists are looked up by name through indexes built once per load, not scanned for every item.
/// </summary>
public class StashOverview
{
    [JsonProperty("lines")]
    public List<Line> Lines { get; set; } = [];

    public class Line
    {
        public string Name { get; set; }
        public string BaseType { get; set; }
        public string Variant { get; set; }
        public int? LevelRequired { get; set; }
        public int? Links { get; set; }
        public bool? Corrupted { get; set; }
        public int? GemLevel { get; set; }
        public int? GemQuality { get; set; }
        public double? ChaosValue { get; set; }
        public int? Count { get; set; }
        public string DetailsId { get; set; }
        public Sparkline Sparkline { get; set; }
        public Sparkline LowConfidenceSparkline { get; set; }
        public List<Modifier> ExplicitModifiers { get; set; }
        public List<Modifier> MutatedModifiers { get; set; }

        /// <summary>The frame of the item: 3 a unique, 9 and 10 a foil (relic) unique, whose icon says "relic".</summary>
        public int? ItemClass { get; set; }

        /// <summary>
        /// A line of foil copies. ExileApi cannot tell a foil item from a normal one, and a foil sells for many times more
        /// (a foil Mageblood "2 Flasks" line was the only 2 Flasks one): a normal item must never take its price.
        /// </summary>
        [JsonIgnore]
        public bool IsFoil => ItemClass is 9 or 10;

        private ModMatcher.Pattern[] _explicitPatterns;
        private ModMatcher.Pattern[] _mutatedPatterns;

        /// <summary>The explicit mods every item of this line has, ready to be compared with an item's mods.</summary>
        internal ModMatcher.Pattern[] ExplicitPatterns =>
            _explicitPatterns ??= ModMatcher.Parse(ExplicitModifiers?.Where(x => x is { Optional: not true }).Select(x => x.Text));

        /// <summary>The Foulborn mods of this line.</summary>
        internal ModMatcher.Pattern[] MutatedPatterns => _mutatedPatterns ??= ModMatcher.Parse(MutatedModifiers?.Select(x => x?.Text));

        /// <summary>The price history to show: the regular one, or the low confidence one when poe.ninja has only that.</summary>
        [JsonIgnore]
        public Sparkline History => Sparkline?.Data?.Count > 0 ? Sparkline : LowConfidenceSparkline ?? Sparkline;
    }

    public class Sparkline
    {
        public List<double?> Data { get; set; }
        public double? TotalChange { get; set; }
    }

    public class Modifier
    {
        public string Text { get; set; }

        /// <summary>A mod only some items of the line have.</summary>
        public bool? Optional { get; set; }
    }

    private ILookup<string, Line> _byName;
    private ILookup<string, Line> _byBaseType;

    private bool? _allFoil;

    /// <summary>
    /// Every line has a foil frame: Valdo maps are all listed so. There the frame says nothing and no line is left out;
    /// in a list that has normal lines too (uniques, Forbidden jewels) the foil ones are.
    /// </summary>
    [JsonIgnore]
    public bool AllFoil => _allFoil ??= Lines is { Count: > 0 } lines && lines.TrueForAll(x => x is { IsFoil: true });

    /// <summary>Whether a line has a market price and matches this overview's foil policy.</summary>
    public bool Usable(Line line) =>
        line?.ChaosValue is > 0 and var value && double.IsFinite(value) && (!line.IsFoil || AllFoil);

    /// <summary>Lines by name; foil lines are left out (see <see cref="Usable"/>).</summary>
    [JsonIgnore]
    public ILookup<string, Line> ByName => _byName ??= (Lines ?? []).Where(x => x?.Name != null && Usable(x)).ToLookup(x => x.Name, StringComparer.Ordinal);

    /// <summary>Lines by base type; base type lines carry their base in the name only. Foil lines are left out.</summary>
    [JsonIgnore]
    public ILookup<string, Line> ByBaseType =>
        _byBaseType ??= (Lines ?? []).Where(x => (x?.BaseType ?? x?.Name) != null && Usable(x)).ToLookup(x => x.BaseType ?? x.Name, StringComparer.Ordinal);

    public IEnumerable<Line> Named(string name) => string.IsNullOrEmpty(name) ? [] : ByName[name];

    /// <summary>
    /// The one line to price by when poe.ninja keeps several for the same name: maps have a line per atlas generation
    /// ("Gen-24") and per old league ("Harvest", 15 000c for a T16 in Standard), so the newest generation wins,
    /// then the line with the most listings.
    /// </summary>
    public static Line Newest(IEnumerable<Line> lines) => lines.MaxBy(x => (GenerationOf(x.Variant), x.Count ?? 0));

    private static int GenerationOf(string variant) =>
        variant != null && variant.StartsWith("Gen-", StringComparison.Ordinal) && int.TryParse(variant.AsSpan(4), out var generation) ? generation : -1;

    /// <summary>Builds the indexes on the loading thread, before the data is handed to the render thread.</summary>
    public void BuildIndex()
    {
        _ = AllFoil;
        _ = ByName;
        _ = ByBaseType;
    }
}
