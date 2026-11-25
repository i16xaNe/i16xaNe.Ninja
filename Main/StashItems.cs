using ExileCore.PoEMemory;
using ExileCore.PoEMemory.Elements.InventoryElements;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RectangleF = SharpDX.RectangleF;

namespace i16xaNe.Ninja;

/// <summary>
/// Reads the selected stash grid and bounds the fallback walk to its UI subtree.
/// </summary>
public partial class Main
{
    private const int MaxCellSearchDepth = 10;
    private const int MaxCellSearchNodes = 6000;

    private List<NormalInventoryItem> GetVisibleStashItems(Inventory stash, StashView view, InventoryType? tabType)
    {
        var native = ReadOrDefault(() => stash.VisibleInventoryItems);
        var fixedSlots = HasFixedStashSlots(tabType);
        var supplement = fixedSlots || tabType is null or InventoryType.InvalidInventory;
        if (!supplement && native is { Count: > 0 })
            return native.Where(cell => cell is { Address: not 0 }).ToList();

        var active = stash;
        if (view.Nested >= 0)
        {
            var subTabs = ReadOrDefault(() => stash.SubInventories);
            if (subTabs != null && view.Nested < subTabs.Count &&
                subTabs[view.Nested] is { Address: not 0 } selected && selected.Address != stash.Address &&
                ReadOrDefault(() => selected.IsVisible))
            {
                active = selected;
                if (!supplement && ReadOrDefault(() => active.VisibleInventoryItems) is { Count: > 0 } selectedItems)
                    return selectedItems.Where(cell => cell is { Address: not 0 }).ToList();
            }
        }

        if (!supplement && native != null && ReadOrDefault(() => active.ItemCount) <= 0) return [];

        // The API can enumerate placeholders or just one group of fixed slots. Supplement it from the active UI.
        var viewport = ReadOrDefault(() => StashPanel.StashInventoryPanel);
        var grid = ReadOrDefault(() => active.InventoryUIElement);
        var relaxed = tabType == InventoryType.BlightStash;
        var root = active.Address != stash.Address || relaxed
            ? grid ?? active
            : supplement && viewport is { Address: not 0 } ? viewport : grid ?? active;
        if (root.Address == 0) root = active;

        var now = Environment.TickCount64;
        if (_walkedCells.View != view || _walkedCells.Root != root.Address || now - _walkedCells.At >= 1000)
        {
            var found = FindItemCells(root, relaxed);
            if (found.Count == 0)
            {
                var alternate = relaxed ? active : grid;
                if (alternate is { Address: not 0 } && alternate.Address != root.Address)
                    found = FindItemCells(alternate, relaxed);
            }
            _walkedCells = (view, root.Address, now, found);
        }

        var cells = new Dictionary<long, NormalInventoryItem>();
        AddStashCells(cells, native, fixedSlots);
        if (active.Address != stash.Address)
            AddStashCells(cells, ReadOrDefault(() => active.VisibleInventoryItems), fixedSlots);
        AddStashCells(cells, _walkedCells.Cells, fixedSlots);
        return cells.Values.ToList();
    }

    private void AddStashCells(Dictionary<long, NormalInventoryItem> items, IEnumerable<NormalInventoryItem> cells, bool fixedSlots)
    {
        if (cells == null) return;
        foreach (var cell in cells)
        {
            if (cell is not { Address: not 0 } || ReadStashItem(cell) is not { } item) continue;
            if (items.TryGetValue(item.Address, out var existing))
            {
                // Keep the first visible slot. A hidden wrapper from the API can be replaced by the on-screen widget.
                if (existing.Address == cell.Address || IsStashCellVisible(existing, fixedSlots) ||
                    !IsStashCellVisible(cell, fixedSlots)) continue;
            }
            else if (fixedSlots && !IsStashCellVisible(cell, fixedSlots))
            {
                continue;
            }
            items[item.Address] = cell;
        }
    }

    private (StashView View, long Root, long At, List<NormalInventoryItem> Cells) _walkedCells;

    private readonly Dictionary<StashView, (int Cells, int Priced, int Shown, int Positioned)> _loggedStashTabs = [];

    /// <summary>
    /// With debug logging on, record changes in the number of cells found, priced and positioned.
    /// </summary>
    private void LogStashTab(Inventory stash, StashView tab, int cellCount)
    {
        if (!Settings.DebugSettings.EnableDebugLogging || stash == null) return;
        try
        {
            var counts = (Cells: cellCount, Priced: FormattedItemList.Count(x => x.PriceData.MinChaosValue > 0),
                Shown: ItemsToDrawList.Count, Positioned: ItemsToDrawList.Count(x => IsDrawableRect(x.CellRect)));
            if (_loggedStashTabs.TryGetValue(tab, out var last) ? last == counts : _loggedStashTabs.Count >= 200) return;
            _loggedStashTabs[tab] = counts;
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
                       $" cells={cellCount} walked={(_walkedCells.View == tab ? _walkedCells.Cells.Count : 0)}" +
                       $" priced={counts.Priced} shown={counts.Shown} positioned={counts.Positioned}" +
                       $" cellClass={first?.GetType().Name ?? "-"}" +
                       $" firstRect={(first != null ? ReadOrDefault(() => first.GetClientRect()).ToString() : "-")}" +
                       $" tabRect={_visibleTabRect} scroll={scroll}{Environment.NewLine}";
            File.AppendAllText(Path.Join(DirectoryFullName, "stash_debug.txt"), line);
        }
        catch
        {
            // a diagnostic only
        }
    }

    /// <summary>Read item cells under the current inventory widget without visiting hidden sibling tabs.</summary>
    private static List<NormalInventoryItem> FindItemCells(Element root, bool allowHiddenBlightCells)
    {
        var result = new List<NormalInventoryItem>();
        var visitedAddresses = new HashSet<long> { root.Address };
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
                if (child == null || child.Address == 0 || !visitedAddresses.Add(child.Address)) continue;
                var cell = ReadOrDefault(() => child.AsObject<NormalInventoryItem>());
                if (cell != null && ReadStashItem(cell) != null)
                {
                    result.Add(cell);
                    continue;
                }

                if (allowHiddenBlightCells || ReadOrDefault(() => child.IsVisibleLocal))
                    Walk(child, depth + 1);
            }
        }

        Walk(root, 0);
        return result;
    }

    private static Entity ReadStashItem(NormalInventoryItem cell) => ReadOrDefault(() =>
    {
        var item = cell.Item;
        return item is { Address: not 0, IsValid: true } &&
            item.Path?.StartsWith("Metadata/Items/", StringComparison.Ordinal) == true ? item : null;
    });

    private static bool HasFixedStashSlots(InventoryType? type) => type is InventoryType.CurrencyStash or InventoryType.EssenceStash
        or InventoryType.FragmentStash or InventoryType.DelveStash or InventoryType.BlightStash or InventoryType.DeliriumStash
        or InventoryType.UltimatumStash or InventoryType.BreachStash;

    private static Element FirstScrollableParent(Element cell)
    {
        var parent = ReadOrDefault(() => cell?.Parent);
        for (var depth = 0; parent is { Address: not 0 } && depth < MaxCellSearchDepth; depth++)
        {
            var current = parent;
            if (ReadOrDefault(() => current.IsScrollable)) return current;
            parent = ReadOrDefault(() => current.Parent);
        }
        return null;
    }

    private bool IsStashCellVisible(Element element, bool fixedSlots)
    {
        if (ReadOrDefault(() => element.IsVisible)) return true;
        if (!fixedSlots) return false;
        var rect = ReadOrDefault(() => element.GetClientRect());
        return IsDrawableRect(rect) && IsDrawableRect(_visibleTabRect) && _visibleTabRect.Contains(rect.Center) &&
            (_stashTabType == InventoryType.BlightStash || ReadOrDefault(() => element.Parent is { IsVisible: true }));
    }

    private RectangleF ReadFixedStashCellRect(CustomItem item)
    {
        var native = ReadPriceCellRect(item);
        if (IsStashSlotRect(native, _visibleTabRect)) return native;

        // Specialized HUD wrappers can report grid coordinates from an old layout. The slot widget uses screen coordinates.
        item.LiveCellElement ??= ReadOrDefault(() => item.Element.AsObject<Element>());
        var raw = ReadOrDefault(() => item.LiveCellElement?.GetClientRect() ?? default);
        return IsStashSlotRect(raw, _visibleTabRect) ? raw : default;
    }

    private static bool IsStashSlotRect(RectangleF slot, RectangleF viewport) =>
        IsDrawableRect(slot) && (!IsDrawableRect(viewport) || viewport.Contains(slot.Center) &&
            slot.Width < viewport.Width && slot.Height < viewport.Height);

    private RectangleF StashViewport(Inventory stash, bool fixedSlots)
    {
        var viewport = ReadOrDefault(() => StashPanel.StashInventoryPanel?.GetClientRectCache ?? default);
        var inventory = ReadOrDefault(() => stash.GetClientRectCache);
        return fixedSlots && IsDrawableRect(viewport) ? viewport : IsDrawableRect(inventory) ? inventory : viewport;
    }
}
