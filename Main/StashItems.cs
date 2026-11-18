using ExileCore.PoEMemory;
using ExileCore.PoEMemory.Elements.InventoryElements;
using ExileCore.Shared.Enums;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace i16xaNe.Ninja;

/// <summary>
/// The items of the open stash tab. ExileApi knows the layout of most tabs; for one it does not read
/// (the Blight tab: no prices at all) the cells are found by walking the elements of the tab.
/// </summary>
public partial class Main
{
    private const int MaxCellSearchDepth = 10;
    private const int MaxCellSearchNodes = 6000;

    private List<NormalInventoryItem> GetVisibleStashItems()
    {
        var stash = StashPanel.VisibleStash;
        if (stash == null) return [];

        List<NormalInventoryItem> items = null;
        try
        {
            items = stash.VisibleInventoryItems?.Where(x => x != null && x.Address != 0).ToList();
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"VisibleInventoryItems failed for {stash.InvType}: {ex.Message}");
        }

        // an empty tab is just empty: only the tab ExileApi cannot read is walked, a walk costs thousands of reads
        if (items is { Count: > 0 } || !IsSpecialStashTab(stash.InvType)) return items ?? [];

        // a walk is thousands of reads: its cells are kept for a second, the items in them are still read every refresh
        var now = Environment.TickCount64;
        if (_walkedCells.Stash == stash.Address && now - _walkedCells.At < 1000) return _walkedCells.Cells;

        // the Blight tab has no hidden parts, its cells may just not report themselves visible
        var found = FindItemCells(stash);
        if (found.Count == 0 && stash.InventoryUIElement is { Address: not 0 } ui) found = FindItemCells(ui);
        found = found.Where(LiesInsideStash).ToList();
        _walkedCells = (stash.Address, now, found);
        if (found.Count > 0 && Settings.DebugSettings.EnableDebugLogging)
        {
            LogMessage($"{stash.InvType}: ExileApi gave no items, {found.Count} found by walking the tab", 5);
        }

        return found;
    }

    private (long Stash, long At, List<NormalInventoryItem> Cells) _walkedCells;

    private readonly HashSet<(long, int)> _loggedStashTabs = [];

    /// <summary>
    /// With debug logging on, one line per tab into stash_debug.txt: how ExileApi hands out the tab. What tells whether a tab
    /// type is drawn right (folders, scrolling views, the cell class) can only be seen in the game.
    /// </summary>
    private void LogStashTabOnce(ExileCore.PoEMemory.MemoryObjects.Inventory stash, (long, int) tab, int cellCount)
    {
        if (!Settings.DebugSettings.EnableDebugLogging || stash == null || _loggedStashTabs.Count >= 200 || !_loggedStashTabs.Add(tab)) return;
        try
        {
            var first = cellCount > 0 ? FormattedItemList.FirstOrDefault(x => x?.Element != null)?.Element : null;
            var scroll = "none";
            var parent = first != null ? ReadOrDefault(() => first.Parent) : null;
            for (var depth = 0; parent is { Address: not 0 } && depth < 10; depth++)
            {
                var current = parent;
                if (ReadOrDefault(() => current.IsScrollable))
                {
                    scroll = $"depth {depth}, offset {ReadOrDefault(() => current.ScrollOffset)}, rect {ReadOrDefault(() => current.GetClientRectCache)}";
                    break;
                }

                parent = ReadOrDefault(() => current.Parent);
            }

            var line = $"{DateTime.Now:HH:mm:ss} {ReadOrDefault(() => stash.InvType)}" +
                       $" nested={ReadOrDefault(() => stash.IsNestedInventory)}/{ReadOrDefault(() => stash.NestedVisibleInventoryIndex)}" +
                       $" cells={cellCount} cellClass={first?.GetType().Name ?? "-"}" +
                       $" firstRect={(first != null ? ReadOrDefault(() => first.GetClientRect()).ToString() : "-")}" +
                       $" tabRect={ReadOrDefault(() => stash.GetClientRectCache)} scroll={scroll}{Environment.NewLine}";
            File.AppendAllText(Path.Join(DirectoryFullName, "stash_debug.txt"), line);
        }
        catch
        {
            // a diagnostic only
        }
    }

    /// <summary>Elements under <paramref name="root"/> that hold an item, visible or not.</summary>
    private static List<NormalInventoryItem> FindItemCells(Element root)
    {
        var result = new List<NormalInventoryItem>();
        var seen = new HashSet<long>();
        var visited = 0;

        void Walk(Element element, int depth)
        {
            if (depth > MaxCellSearchDepth || visited > MaxCellSearchNodes) return;
            IList<Element> children;
            try
            {
                children = element.Children;
            }
            catch
            {
                return;
            }

            if (children == null) return;
            foreach (var child in children)
            {
                if (++visited > MaxCellSearchNodes) return;
                if (child == null || child.Address == 0) continue;
                if (TryAsItemCell(child) is { } cell)
                {
                    if (seen.Add(cell.Address)) result.Add(cell);
                    continue;
                }

                Walk(child, depth + 1);
            }
        }

        Walk(root, 0);
        return result;
    }

    private static NormalInventoryItem TryAsItemCell(Element element)
    {
        try
        {
            var cell = element.AsObject<NormalInventoryItem>();
            var item = cell?.Item;
            // anything that is not a real item entity reads as an invalid one or with a foreign path
            return item is { IsValid: true } && item.Path?.StartsWith("Metadata/Items/", StringComparison.Ordinal) == true ? cell : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Tabs whose cells do not tell their visibility. Only the Blight tab: tabs with hidden sub tabs (fragments, maps, uniques)
    /// keep their hidden items inside the stash too, so for them the visibility flag is the only way to tell.
    /// </summary>
    private static bool IsSpecialStashTab(InventoryType? type) => type == InventoryType.BlightStash;

    private bool LiesInsideStash(Element element)
    {
        try
        {
            var stashRect = StashPanel.GetClientRectCache;
            var rect = element.GetClientRectCache;
            return rect.Width > 0 && stashRect.Contains(rect.Center);
        }
        catch
        {
            return false;
        }
    }
}
