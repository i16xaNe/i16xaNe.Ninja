using Newtonsoft.Json;
using System.Collections.Generic;

namespace i16xaNe.Ninja.API.PoeNinja;

/// <summary>poe.ninja exchange overviews (currency, fragments, scarabs...): prices are in the primary currency of the overview.</summary>
public class CurrencyOverviewData
{
    public class RootObject
    {
        public Core core { get; set; }
        public Line[] lines { get; set; }
        public Item[] items { get; set; }

        private Dictionary<string, (Line Line, Item Item, float ChaosEquivalent)> _linesByName;

        /// <summary>
        /// Lines by item name with their chaos price. Never throws: a file that failed to load is an empty table,
        /// and it is never written back into the saved copy.
        /// </summary>
        [JsonIgnore]
        public Dictionary<string, (Line Line, Item Item, float ChaosEquivalent)> LinesByName => _linesByName ??= Build();

        private Dictionary<string, (Line Line, Item Item, float ChaosEquivalent)> Build()
        {
            var result = new Dictionary<string, (Line, Item, float)>();
            if (items == null || lines == null) return result;

            var rate = core?.primary switch
            {
                "chaos" => 1f,
                "divine" => core.rates?.chaos ?? 0f,
                _ => 0f,
            };
            if (!float.IsFinite(rate) || rate <= 0) return result;

            var lineById = new Dictionary<string, Line>();
            foreach (var line in lines)
            {
                if (line is { id: not null, primaryValue: > 0 } && float.IsFinite(line.primaryValue.Value * rate))
                    lineById.TryAdd(line.id, line);
            }

            foreach (var item in items)
            {
                if (item?.name == null || item.id == null || !lineById.TryGetValue(item.id, out var line)) continue;
                result.TryAdd(item.name, (line, item, line.primaryValue.Value * rate));
            }

            // an overview priced in divines may leave the divine itself out of its lines: its price is the rate. Without it
            // every divine figure of the overlay and the price of a Divine Orb would be gone
            if (core.primary == "divine" && !result.ContainsKey("Divine Orb"))
            {
                result["Divine Orb"] = (new Line { id = "divine", primaryValue = 1 }, new Item { id = "divine", name = "Divine Orb", detailsId = "divine-orb" }, rate);
            }

            return result;
        }

        public void BuildIndex() => _ = LinesByName;
    }

    public class Core
    {
        public Rates rates { get; set; }
        public string primary { get; set; }
    }

    public class Rates
    {
        public float? chaos { get; set; }
    }

    public class Item
    {
        public string id { get; set; }
        public string name { get; set; }
        public string detailsId { get; set; }
    }

    public class Line
    {
        public string id { get; set; }
        public float? primaryValue { get; set; }
        public Sparkline sparkline { get; set; }
    }

    public class Sparkline
    {
        public float? totalChange { get; set; }
        public float?[] data { get; set; }
    }
}
