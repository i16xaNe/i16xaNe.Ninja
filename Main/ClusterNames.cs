using ExileCore.PoEMemory;
using Hexa.NET.ImGui;
using Newtonsoft.Json;
using i16xaNe.Ninja.Enums;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace i16xaNe.Ninja;

/// <summary>
/// Names of the small passives of cluster jewels. ExileApi 330 cannot write the enchantment of a cluster jewel
/// ("Added Small Passive Skills grant: 12% increased Fire Damage"): it hands out only the number of its kind. The game
/// itself writes it into the tooltip, so the first time a jewel of a kind is hovered its text is read there and kept by
/// base and kind, in clusterNames.json next to the price data. From then on every jewel of that kind is priced
/// anywhere: in the stash, on the ground, in vendor windows.
/// </summary>
public partial class Main
{
    private const string ClusterNamesFile = "clusterNames.json";
    private const string ClusterGrantPrefix = "Added Small Passive Skills grant:";
    private static readonly Regex TooltipTags = new(@"<[^>]*>\{|\}|\r", RegexOptions.Compiled);

    private readonly object _clusterNamesLock = new();
    private Dictionary<string, string> _clusterNames;
    private long _clusterLearnTriedAt;

    private static string ClusterKey(string baseName, int index) => $"{baseName}|{index}";

    /// <summary>The name learned for a kind of cluster jewel, null while it is not known. Called while items are read.</summary>
    internal string LearnedClusterName(string baseName, int index)
    {
        lock (_clusterNamesLock)
        {
            _clusterNames ??= LoadClusterNames();
            return _clusterNames.GetValueOrDefault(ClusterKey(baseName, index));
        }
    }

    private Dictionary<string, string> LoadClusterNames()
    {
        try
        {
            var path = Path.Join(DirectoryFullName, ClusterNamesFile);
            if (File.Exists(path)) return JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex)
        {
            LogError($"i16xaNe.Ninja: unable to read {ClusterNamesFile}: {ex.Message}");
        }

        return new();
    }

    /// <summary>
    /// A hovered cluster jewel whose kind has no name yet: its tooltip is searched for the enchantment, a few times a second
    /// while it stays hovered. Once found, the name is kept and the jewel and every cached item are priced again.
    /// </summary>
    private void LearnHoveredClusterName(ExileCore.PoEMemory.Elements.HoverItemIcon hover, Element tooltip)
    {
        if (HoveredItem is not { ItemType: ItemTypes.ClusterJewel, ClusterJewelData: { Name: null, Index: >= 0 } cluster }) return;

        var now = Environment.TickCount64;
        if (now - _clusterLearnTriedAt < 250) return;
        _clusterLearnTriedAt = now;

        var name = ReadClusterNameFromTooltip(tooltip) ?? ReadClusterNameFromTooltip(ReadOrDefault(() => hover?.Tooltip));
        if (name == null)
        {
            DumpTooltipTexts(tooltip, cluster);
            return;
        }

        // the hovered jewel at once; every other item is read again, the jewels of this kind among them
        HoveredItem.ClusterJewelData = cluster with { Name = name };
        HoveredItem.PricedWith = null;
        GetValue(HoveredItem);
        SaveClusterName(HoveredItem.BaseName, cluster.Index, name);
    }

    /// <summary>Keeps the name of a kind, and has every kept item read again: the jewels of this kind get their price.</summary>
    private void SaveClusterName(string baseName, int index, string name)
    {
        lock (_clusterNamesLock)
        {
            _clusterNames ??= LoadClusterNames();
            _clusterNames[ClusterKey(baseName, index)] = name;
            try
            {
                File.WriteAllText(Path.Join(DirectoryFullName, ClusterNamesFile), JsonConvert.SerializeObject(_clusterNames, Formatting.Indented));
            }
            catch (Exception ex)
            {
                LogError($"i16xaNe.Ninja: unable to save {ClusterNamesFile}: {ex.Message}");
            }
        }

        _hoveredCache = default;
        _itemCache.Clear();
        _groundItemCache.Clear();
        _windowItemCache.Clear();
        _bridgeValues.Clear();
        LogMessage($"i16xaNe.Ninja: cluster jewel learned: {baseName} #{index} = {name}", 5);
    }

    /// <summary>A ground label holds a cluster jewel without a name (set while the labels are read).</summary>
    private bool _unnamedClusterOnGround;

    private long _groundClusterLearnTriedAt;

    /// <summary>
    /// The label of the ground jewel and the name its tooltip showed at the last look: a name is taken only when two looks
    /// agree. By label, not by item: a nameless jewel is read again once a second into a new item.
    /// </summary>
    private (long Label, string Name) _groundClusterSeen;

    /// <summary>
    /// A cluster jewel of an unknown kind hovered on the ground: the game shows its tooltip there as well, so the kind is
    /// learned without picking the jewel up. Looked at a few times a second, only while such a jewel lies on the screen.
    /// </summary>
    /// <remarks>
    /// The ground tooltip is a window of its own that may still show the last item for a frame after the cursor moved on:
    /// the name is taken only when it was read the same twice in a row for the same jewel under the cursor.
    /// </remarks>
    private void LearnGroundClusterName()
    {
        if (!_unnamedClusterOnGround)
        {
            _groundClusterSeen = default;
            return;
        }

        var now = Environment.TickCount64;
        if (now - _groundClusterLearnTriedAt < 250) return;
        _groundClusterLearnTriedAt = now;

        var ui = GameController.IngameState.IngameUi;
        var tooltip = ReadOrDefault(() => ui.ItemOnGroundTooltip is { Address: not 0, IsVisible: true } shown ? shown : null);
        var item = tooltip != null ? HoveredGroundCluster() : null;
        var name = item != null ? ReadClusterNameFromTooltip(tooltip) : null;
        if (name == null)
        {
            _groundClusterSeen = default;
            return;
        }

        var label = item.Element?.Address ?? 0;
        if (label == 0 || _groundClusterSeen.Label != label || _groundClusterSeen.Name != name)
        {
            _groundClusterSeen = (label, name);
            return;
        }

        _groundClusterSeen = default;
        var cluster = item.ClusterJewelData;
        item.ClusterJewelData = cluster with { Name = name };
        item.PricedWith = null;
        GetValue(item);
        // a kind that could not be read is priced for this jewel only; a known kind is kept for every jewel of it
        if (cluster.Index >= 0) SaveClusterName(item.BaseName, cluster.Index, name);
    }

    /// <summary>The nameless cluster jewel whose ground label is under the cursor.</summary>
    private CustomItem HoveredGroundCluster()
    {
        var mouse = ImGui.GetIO().MousePos;
        foreach (var entry in _groundItems.Value)
        {
            if (entry is { Type: GroundItemProcessingType.WorldItem, ClientRect: { } rect, Item: { ItemType: ItemTypes.ClusterJewel, ClusterJewelData.Name: null } item } &&
                rect.Contains(mouse.X, mouse.Y))
            {
                return item;
            }
        }

        return null;
    }

    private readonly HashSet<int> _tooltipDumped = [];

    /// <summary>
    /// The texts of a tooltip in which no enchantment was found, once per kind (and a few kinds at most), into
    /// cluster_debug.txt: what the game writes there tells why the name could not be learned.
    /// </summary>
    private void DumpTooltipTexts(Element tooltip, ClusterJewelData cluster)
    {
        // the tooltip may need a moment to be filled: only a jewel that stayed hovered for a while counts
        if (!Settings.DebugSettings.EnableDebugLogging || _tooltipDumped.Count >= 5 || tooltip is not { Address: not 0 }) return;
        if (!_clusterLearnFailures.TryGetValue(cluster.Index, out var failures)) failures = 0;
        _clusterLearnFailures[cluster.Index] = ++failures;
        if (failures < 4 || !_tooltipDumped.Add(cluster.Index)) return;

        try
        {
            var lines = new List<string> { $"===== {DateTime.Now:HH:mm:ss} tooltip of {HoveredItem?.BaseName} #{cluster.Index}: no '{ClusterGrantPrefix}' found" };
            var budget = 600;
            Walk(tooltip, 0);
            File.AppendAllLines(Path.Join(DirectoryFullName, "cluster_debug.txt"), lines);

            void Walk(Element element, int depth)
            {
                if (element is not { Address: not 0 } || depth > 14 || --budget < 0) return;
                var text = ReadOrDefault(() => element.Text);
                if (!string.IsNullOrWhiteSpace(text)) lines.Add($"  [{depth}] '{text.Replace("\r", "\\r").Replace("\n", "\\n")}'");
                var count = ReadOrDefault(() => element.ChildCount);
                if (count <= 0 || count > 256) return;
                foreach (var child in ReadOrDefault(() => element.Children) ?? []) Walk(child, depth + 1);
            }
        }
        catch
        {
            // a diagnostic only
        }
    }

    private readonly Dictionary<int, int> _clusterLearnFailures = new();

    /// <summary>The "Added Small Passive Skills grant: ..." lines of a tooltip, as poe.ninja names them: two joined by ", ".</summary>
    private static string ReadClusterNameFromTooltip(Element tooltip)
    {
        if (tooltip is not { Address: not 0 }) return null;
        var parts = new List<string>();
        var budget = 600;
        Walk(tooltip, 0);
        return parts.Count > 0 ? string.Join(", ", parts.Distinct()) : null;

        void Walk(Element element, int depth)
        {
            if (element is not { Address: not 0 } || depth > 14 || --budget < 0) return;
            string text = null;
            try
            {
                text = element.Text;
            }
            catch
            {
                // no text here
            }

            if (!string.IsNullOrEmpty(text) && text.Contains(ClusterGrantPrefix, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var line in TooltipTags.Replace(text, "").Split('\n'))
                {
                    var trimmed = line.Trim();
                    var at = trimmed.IndexOf(ClusterGrantPrefix, StringComparison.OrdinalIgnoreCase);
                    if (at < 0) continue;
                    var part = trimmed[(at + ClusterGrantPrefix.Length)..].Trim();
                    if (part.Length > 0) parts.Add(part);
                }

                return;
            }

            IList<Element> children;
            try
            {
                var count = element.ChildCount;
                if (count <= 0 || count > 256) return;
                children = element.Children;
            }
            catch
            {
                return;
            }

            foreach (var child in children)
            {
                Walk(child, depth + 1);
            }
        }
    }
}
