using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.MemoryObjects;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace i16xaNe.Ninja;

/// <summary>
/// A check of cluster jewels that get no price, with debug logging on: what ExileApi hands out for one (its enchantments,
/// its mods with their stats, its local stats) is written once per jewel into cluster_debug.txt next to the price data.
/// </summary>
public partial class Main
{
    private const int MaxClusterDumps = 15;
    private readonly HashSet<long> _dumpedClusters = [];

    private string ClusterDebugFile => Path.Join(DirectoryFullName, "cluster_debug.txt");

    private void DumpUnpricedCluster(CustomItem item, CollectiveApiData data)
    {
        try
        {
            var entity = item.Entity;
            if (!Settings.DebugSettings.EnableDebugLogging || entity == null) return;
            // drops are priced the moment they appear, which may be on another thread than the overlay
            lock (_dumpedClusters)
            {
                if (_dumpedClusters.Count >= MaxClusterDumps || !_dumpedClusters.Add(entity.Address)) return;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"===== {DateTime.Now:HH:mm:ss} {item.BaseName} | ilvl {item.ItemLevel} | rarity {item.Rarity} | path {item.Path}");
            sb.AppendLine($"read as: name='{item.ClusterJewelData?.Name}' passives={item.ClusterJewelData?.PassiveCount}");

            Mods mods = null;
            Try("mods component", () => mods = entity.GetComponent<Mods>());
            Try("EnchantedStats", () =>
            {
                foreach (var line in mods?.EnchantedStats ?? []) sb.AppendLine($"  EnchantedStats: '{Escape(line)}'");
            });
            Try("HumanImpStats", () =>
            {
                foreach (var line in mods?.HumanImpStats ?? []) sb.AppendLine($"  HumanImpStats: '{Escape(line)}'");
            });
            DumpMods("EnchantedMods", () => mods?.EnchantedMods);
            DumpMods("ImplicitMods", () => mods?.ImplicitMods);
            DumpMods("ExplicitMods", () => mods?.ExplicitMods);
            Try("LocalStats", () =>
            {
                var stats = entity.GetComponent<LocalStats>()?.StatDictionary;
                sb.AppendLine($"  LocalStats: {(stats == null ? "null" : string.Join(", ", stats.Select(x => $"{x.Key}={x.Value}")))}");
            });

            // what poe.ninja has for that many passives with a similar text
            var passives = $"{item.ClusterJewelData?.PassiveCount} passives";
            var sameCount = (data?.ClusterJewels.Lines ?? []).Where(x => x?.Variant == passives && x.BaseType == item.BaseName).ToList();
            sb.AppendLine($"  poe.ninja lines with '{passives}' on {item.BaseName}: {sameCount.Count}");
            var firstWord = item.ClusterJewelData?.Name?.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            foreach (var line in sameCount.Where(x => firstWord != null && x.Name?.Contains(firstWord, StringComparison.OrdinalIgnoreCase) == true).Take(5))
            {
                sb.AppendLine($"    ninja: '{line.Name}' lvl {line.LevelRequired} = {line.ChaosValue}c");
            }

            File.AppendAllText(ClusterDebugFile, sb.ToString());
            LogMessage($"i16xaNe.Ninja: an unpriced cluster jewel was written to {ClusterDebugFile}", 5);

            void DumpMods(string title, Func<List<ItemMod>> read) => Try(title, () =>
            {
                foreach (var mod in read() ?? [])
                {
                    if (mod == null) continue;
                    var stats = mod.ModRecord?.StatNames?.Select((s, i) =>
                        $"{s?.Key}[{s?.MatchingStat}]={(mod.Values != null && i < mod.Values.Count ? mod.Values[i] : (int?)null)}");
                    sb.AppendLine($"  {title}: raw='{mod.RawName}' text='{Escape(mod.Translation)}' stats: {string.Join("; ", stats ?? [])}");
                }
            });

            void Try(string what, Action action)
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    sb.AppendLine($"  {what}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"cluster dump failed: {ex.Message}");
        }

        static string Escape(string text) => text?.Replace("\r", "\\r").Replace("\n", "\\n");
    }
}
