using ExileCore.PoEMemory;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.Elements;
using ExileCore.PoEMemory.Elements.InventoryElements;
using ExileCore.PoEMemory.FilesInMemory;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Cache;
using ExileCore.Shared.Enums;
using ExileCore.Shared.Helpers;
using Hexa.NET.ImGui;
using i16xaNe.Ninja.Enums;
using i16xaNe.Ninja.Settings;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Text.RegularExpressions;
using Color = SharpDX.Color;
using RectangleF = SharpDX.RectangleF;

namespace i16xaNe.Ninja;

public partial class Main
{
    private readonly Stopwatch _stashUpdateTimer = Stopwatch.StartNew();
    private readonly Stopwatch _inventoryUpdateTimer = Stopwatch.StartNew();
    private (CollectiveApiData Data, bool[] Rules) _stashPrices;
    private (CollectiveApiData Data, bool[] Rules) _inventoryPrices;
    private double StashTabValue;
    private double InventoryTabValue;
    private List<CustomItem> FormattedItemList = [];
    private List<CustomItem> FormattedInventoryItemList = [];
    private List<CustomItem> ItemsToDrawList = [];
    private List<CustomItem> InventoryItemsToDrawList = [];
    private StashElement StashPanel;
    private StashElement _offlineMerchant;
    private InventoryElement InventoryPanel;
    private ExileCore.PoEMemory.Elements.ExpeditionElements.ExpeditionVendorElement HagglePanel;

    /// <summary>Whether the stash and the inventory are open, read once a frame (each read walks the parents of the window).</summary>
    private bool _stashPanelOpen, _inventoryOpen;

    /// <summary>The type of the open stash tab, read once a frame; null while the stash is closed.</summary>
    private InventoryType? _stashTabType;

    private CustomItem HoveredItem;
    private RectangleF? HoveredItemTooltipRect;

    private CachedValue<List<ItemOnGround>> _slowGroundItems;
    private readonly CachedValue<List<ItemOnGround>> _groundItems;
    /// <summary>Ground entities (not the items inside them) whose drop was already handled in this area. Guarded by _dropAlertLock.</summary>
    private HashSet<uint> _soundPlayedTracker = [];

    public Main()
    {
        _slowGroundItems = new TimeCache<List<ItemOnGround>>(GetItemsOnGroundSlow, 500);
        _groundItems = new FrameCache<List<ItemOnGround>>(GetItemsOnGround);
        _disenchantCache = new TimeCache<List<VillageUniqueDisenchantValue>>(() => GameController.Files.VillageUniqueDisenchantValues.EntriesList, 1000);
    }

    private const float DustBaseMultiplier = 125f; // 100 (3.25 base) x 1.25 (3.26+ scalar)

    private float? ComputeDust(float? baseValue) =>
        baseValue * DustBaseMultiplier * (Math.Clamp(HoveredItem.ItemLevel, 65, 84) - 64) * (1 + HoveredItem.Quality / 50f)
        * (1 + 0.5f * HoveredItem.CorruptionImplicitCount);

    #region Ground items

    private (CollectiveApiData Data, bool[] Rules) _groundPricedWith;

    /// <summary>The priced item of every ground label seen lately, by (label, item entity): a label is read and priced once.</summary>
    /// <remarks>
    /// Memory addresses are reused by the game (after a pickup, across a loading screen): the entity id of the label, unique
    /// within an area, is part of the key, so a new drop on a recycled address never shows the old item's name and price.
    /// </remarks>
    private readonly Dictionary<(long Label, long Entity, uint Id), CustomItem> _groundItemCache = new();
    private readonly Dictionary<(long Label, long Entity, uint Id), long> _groundReadFailedAt = new();
    private long _groundCachePrunedAt;

    /// <summary>The labels on the ground with their priced items. Runs once a frame.</summary>
    private List<ItemOnGround> GetItemsOnGround()
    {
        var now = Environment.TickCount64;
        // new prices: every label is priced again, from the items already read (reading them all again from the game in one
        // frame was a hitch at every price reload)
        var priceSource = PriceSource;
        if (_groundPricedWith != priceSource)
        {
            _groundPricedWith = priceSource;
            List<(long, long, uint)> untyped = null;
            foreach (var (cacheKey, known) in _groundItemCache)
            {
                // a unique of an unusual base is typed by the price lists themselves: read before they were there, it is
                // read again
                if (known is { ItemType: ItemTypes.None, Rarity: ItemRarity.Unique })
                {
                    (untyped ??= []).Add(cacheKey);
                    continue;
                }

                GetValue(known);
                known.DropCheckedAt = 0;
            }

            untyped?.ForEach(x => _groundItemCache.Remove(x));
        }

        var result = new List<ItemOnGround>();
        var unnamedCluster = false;
        var descriptions = GameController.IngameState.IngameUi.ItemsOnGroundLabelElement?.VisibleGroundItemLabels;
        foreach (var description in descriptions ?? [])
        {
            if (description?.Entity is not { Address: not 0 } labelEntity) continue;

            // the label and its entity are the key: a label that is known costs no read of the item inside it, every frame
            var key = (description.Label?.Address ?? 0, labelEntity.Address, labelEntity.Id);
            var known = _groundItemCache.TryGetValue(key, out var customItem);
            if (known && customItem is { ItemType: ItemTypes.ClusterJewel, ClusterJewelData: { Name: null } unread, Rereads: < 10 } &&
                (unread.Index < 0 || unread.PassiveCount <= 0) && now - customItem.ReadAt > 1000)
            {
                // a cluster jewel whose kind or passive count could not be read is read again once a second, ten times at
                // most: right after the drop its stats may not be there yet. (A jewel of a kind not learned yet has its
                // stats; it gets its name when the kind is learned, which reads every label again.) A read that fails keeps
                // the item known so far, the label stays drawn
                customItem.ReadAt = now;
                customItem.Rereads++;
                if (labelEntity.TryGetComponent<WorldItem>(out var again) && again.ItemEntity is { IsValid: true } againEntity &&
                    new CustomItem(againEntity, description.Label) is { ReadFailed: false } reread)
                {
                    reread.ReadAt = now;
                    reread.Rereads = customItem.Rereads;
                    GetValue(reread);
                    customItem = _groundItemCache[key] = reread;
                }
            }

            if (!known)
            {
                if (_spawnedItems.TryRemove(labelEntity.Id, out var spawned) && spawned.World == labelEntity.Address)
                {
                    // read already when the drop appeared (the same ground entity: an id of the last area is not taken)
                    customItem = spawned.Item;
                    customItem.Element = description.Label;
                }
                else
                {
                    // a label whose item could not be read is tried again a few times a second, not every frame
                    if (_groundReadFailedAt.TryGetValue(key, out var failedAt) && now - failedAt < 300) continue;
                    var groundItemEntity = ReadOrDefault(() => labelEntity.TryGetComponent<WorldItem>(out var worldItem) ? worldItem.ItemEntity : null);
                    if (groundItemEntity is not { IsValid: true, Address: not 0 })
                    {
                        _groundReadFailedAt[key] = now;
                        continue;
                    }

                    customItem = new CustomItem(groundItemEntity, description.Label);
                    if (customItem.ReadFailed)
                    {
                        // not drawn and not handed to the drop sound either: an unread item would be judged worthless for good
                        _groundReadFailedAt[key] = now;
                        continue;
                    }
                }

                customItem.ReadAt = now;
                GetValue(customItem);
                _groundItemCache[key] = customItem;
                _groundReadFailedAt.Remove(key);
            }

            if (customItem is { ItemType: ItemTypes.ClusterJewel, ClusterJewelData.Name: null }) unnamedCluster = true;
            customItem.SeenAt = now;
            result.Add(new ItemOnGround(customItem, GroundItemProcessingType.WorldItem, description.ClientRect, labelEntity));
        }

        // labels that are gone leave the cache after a few seconds
        if (now - _groundCachePrunedAt > 3000)
        {
            _groundCachePrunedAt = now;
            foreach (var stale in _groundItemCache.Where(x => now - x.Value.SeenAt > 3000).Select(x => x.Key).ToList())
            {
                _groundItemCache.Remove(stale);
            }

            foreach (var stale in _groundReadFailedAt.Where(x => now - x.Value > 3000).Select(x => x.Key).ToList())
            {
                _groundReadFailedAt.Remove(stale);
            }
        }

        _unnamedClusterOnGround = unnamedCluster;
        if (ShowGroundRewards())
        {
            foreach (var reward in _slowGroundItems.Value)
            {
                GetValue(reward.Item);
                result.Add(reward);
            }
        }
        // played sounds are kept for the whole area (keyed by the ground entity, see OnDropSeen),
        // so a drop that leaves the screen and comes back does not sound again
        return result;
    }

    /// <summary>Whether this area is a Heist (its world area id starts with Heist); null until asked in the area.</summary>
    private bool? _heistArea;

    private bool InHeistArea()
    {
        if (_heistArea is { } known) return known;
        var id = ReadOrDefault(() => GameController.Area.CurrentArea?.Area?.Id);
        if (string.IsNullOrEmpty(id)) return false;
        return (_heistArea = id.Contains("Heist", StringComparison.OrdinalIgnoreCase)).Value;
    }

    private bool ShowGroundRewards() =>
        Settings.GroundItemSettings.PriceHeistRewards && InHeistArea() ||
        Settings.GroundItemSettings.PriceMemoryVaultRewards && InMemoryVault();

    private List<ItemOnGround> GetItemsOnGroundSlow()
    {
        var result = new List<ItemOnGround>();
        if (CollectedData == null) return result;
        var settings = Settings.GroundItemSettings;
        var vault = settings.PriceMemoryVaultRewards && InMemoryVault();
        if (!vault && (!settings.PriceHeistRewards || !InHeistArea())) return result;
        var type = vault ? GroundItemProcessingType.MemoryVaultReward : GroundItemProcessingType.HeistReward;

        foreach (var labelOnGround in GameController.IngameState.IngameUi.ItemsOnGroundLabelsVisible ?? [])
        {
            if (labelOnGround?.ItemOnGround is { } item &&
                labelOnGround.Label is { Address: not 0 } label &&
                item.TryGetComponent<HeistRewardDisplay>(out var heistReward) &&
                heistReward.RewardItem is { IsValid: true } heistItemEntity)
            {
                var customItem = new CustomItem(heistItemEntity, label);
                GetValue(customItem);
                result.Add(new ItemOnGround(customItem, type, null, null));
            }
        }

        return result;
    }

    #endregion

    public override void Render()
    {
        ApplyDownloadedLeagueList();
        HoveredItem = null;
        HoveredItemTooltipRect = null;
        if (_inspectedItem != null)
        {
            GameController.InspectObject(_inspectedItem, "i16xaNe.Ninja hovered item");
        }

        var ui = GameController.Game.IngameState.IngameUi;
        // The offline merchant also exposes a StashElement, but its stock is drawn with other vendor windows.
        _offlineMerchant = ReadOrDefault(() => ui.OfflineMerchantPanel is
            { Address: not 0, IsVisible: true, IsValid: true, VisibleStash.Address: not 0 } merchant ? merchant : null);
        StashPanel = ReadOrDefault(() => ui.StashElement);
        _stashPanelOpen = ReadOrDefault(() => StashPanel is { IsVisible: true } && StashPanel.Address != _offlineMerchant?.Address);
        if (!_stashPanelOpen)
        {
            StashPanel = ReadOrDefault<StashElement>(() => ui.GuildStashElement is { IsVisible: true, IsValid: true } guild ? guild : null);
            _stashPanelOpen = StashPanel != null;
        }
        InventoryPanel = ReadOrDefault(() => ui.InventoryPanel);
        HagglePanel = ReadOrDefault(() => ui.HaggleWindow);

        // read once a frame here, outside the guarded parts: a part that failed and is skipped for a moment must not leave
        // them saying "open" with the window closed (the kept strips would be drawn over the world)
        _inventoryOpen = ReadOrDefault(() => InventoryPanel is { IsVisible: true });
        // The HUD can expose a regular shop through HaggleWindow too. Its items already belong to the vendor overlay.
        _haggleOpen = _offlineMerchant == null && ReadOrDefault(() => HagglePanel is { IsVisible: true }) &&
                     !ReadOrDefault(() => ui.PurchaseWindow is { IsVisible: true, TabContainer.VisibleStash.Address: not 0 });

        // before the check for prices: a run still going when they are gone must be ended (and the button let go) here
        Guarded("pickup", UpdatePickup);

        // fresh prices once the reload period has passed since the last load, whoever started it
        if (_updating == 0 && Settings.DataSourceSettings.AutoReload &&
            Environment.TickCount64 - _lastReloadStartedAt > Settings.DataSourceSettings.ReloadPeriod.Value * 60_000L)
        {
            StartDataReload(Settings.DataSourceSettings.EffectiveLeague, true);
        }

        if (CollectedData == null)
        {
            Guarded("style", UpdateStyleFrameState);
            Guarded("icons", UpdateStyleEveryFrame);
            if (Environment.TickCount64 < _alertPreviewUntil) Guarded("drop alerts", DrawDropAlerts);
            return;
        }

        // reading the game can fail at any moment (a window half built, a tab being switched):
        // the rest of the overlay is still drawn with what is known
        Guarded("stash items", GatherStashItems);
        Guarded("inventory items", GatherInventoryItems);
        Guarded("hovered item", GetHoveredItem);
        if (Settings.GroundItemSettings.PriceMemoryVaultRewards && InMemoryVault())
            Guarded("vault reward tooltip", GetHoveredVaultReward);
        Guarded("ground cluster names", LearnGroundClusterName);
        DrawGraphics();
    }

    /// <summary>True once per item update period: reading every item from the game is done that often, not every frame.</summary>
    private bool ItemRefreshDue(Stopwatch timer)
    {
        if (timer.ElapsedMilliseconds <= Settings.DataSourceSettings.ItemUpdatePeriodMs) return false;
        timer.Restart();
        return true;
    }

    /// <summary>The item list and the tab the shown items were picked from: they are picked again only when either changes.</summary>
    private List<CustomItem> _stashDrawSource;

    /// <summary>
    /// The tab the stash showed last frame: its element, and the tab open inside it when it is a folder (the folder keeps
    /// its element while another of its tabs is opened). Another one, even of the same type, is read at once.
    /// </summary>
    private readonly record struct StashView(long Panel, long Inventory, int Tab, int Nested);
    private StashView _shownStashTab;

    /// <summary>The cell rectangles of tabs that can be scrolled or zoomed are read every frame; every other grid keeps still.</summary>
    private bool _liveCellRects;
    private Element _stashScrollParent;

    /// <summary>Where the open tab is on screen, read with its items.</summary>
    private RectangleF _visibleTabRect;

    /// <summary>The items of the open stash tab, or of the open league or vendor window, priced; and what of them is on screen.</summary>
    private void GatherStashItems()
    {
        var visibleStash = _stashPanelOpen ? ReadOrDefault(() => StashPanel.VisibleStash) : null;
        var tab = visibleStash is { Address: not 0 }
            ? new StashView(StashPanel.Address, visibleStash.Address, ReadOrDefault(() => StashPanel.IndexVisibleStash),
                ReadOrDefault(() => visibleStash.NestedVisibleInventoryIndex) ?? -1)
            : default;
        // the type of a tab does not change while it is open: read when another tab is opened, not every frame; read again
        // while it could not be read (a tab half built), so a bad first read does not stay until the next tab
        var tabType = _stashTabType = tab == _shownStashTab && _stashTabType is not (null or InventoryType.InvalidInventory)
            ? _stashTabType
            : visibleStash != null ? ReadOrDefault(() => (InventoryType?)visibleStash.InvType) : null;
        var fixedSlots = HasFixedStashSlots(tabType);

        // another tab, a tab inside a folder, or a sub tab switched inside this one (fragments, maps: the first shown cell
        // hides): the items are read in this very frame, so the strips of the old tab are not drawn over the new one
        var prices = PriceSource;
        var force = _forceItemRefresh || _stashPrices != prices;
        _forceItemRefresh = false;
        var first = FirstPricedShown();
        var sameView = tab == _shownStashTab;
        if (!sameView)
        {
            _shownStashTab = tab;
            force = true;
            // the old strips go at once, even if reading the new tab fails this frame
            FormattedItemList = [];
            ItemsToDrawList = [];
            StashTabValue = 0;
            _visibleTabRect = default;
            _stashDrawSource = null;
            _liveCellRects = false;
            _stashScrollParent = null;
            _stashPass = ([], []);
            first = null;
        }
        else if (first is { Element: { } cell } && _viewCheckTimer.ElapsedMilliseconds >= 50)
        {
            // one cell is looked at twenty times a second, on a clock of its own (an item refresh period below that must not
            // stop it): hidden (another sub tab), or moved (a grid that scrolls) means the view changed
            _viewCheckTimer.Restart();
            if (!IsStashCellVisible(cell, fixedSlots))
            {
                force = true;
            }
            else if (!fixedSlots && !_liveCellRects && first.CellRect.Width > 0)
            {
                var live = ReadOrDefault(() => cell.GetClientRect());
                force |= RectChanged(live, first.CellRect);
            }
        }

        var layout = Settings.StashValueSettings.GetPriceOverlayLayout(tabType);
        if (tab == default || !Settings.StashValueSettings.Show && !(Settings.PriceOverlaySettings.Show && layout.Enabled))
        {
            if (_stashDrawSource != null)
            {
                FormattedItemList = [];
                ItemsToDrawList = [];
                StashTabValue = 0;
                _stashDrawSource = null;
                _stashPass = ([], []);
            }
            return;
        }

        var fullPass = false;
        var cellCount = 0;
        if (force || _stashDrawSource == null || ItemRefreshDue(_stashUpdateTimer))
        {
            // nothing priced in view while priced items of the tab are hidden (an empty sub tab or map tier): there is no
            // cell to watch, so every refresh asks them all whether they show; a switch to their sub tab is seen no other way
            fullPass = force || first == null && HasHiddenPriced();
            _stashUpdateTimer.Restart();
            _visibleTabRect = StashViewport(visibleStash, fixedSlots);
            var cells = GetVisibleStashItems(visibleStash, tab, tabType);
            cellCount = cells.Count;
            FormattedItemList = FormatItems(cells);
            GetValue(FormattedItemList);
            _stashPrices = prices;
        }

        if (ReferenceEquals(_stashDrawSource, FormattedItemList)) return;
        var wasDrawing = _stashDrawSource != null;
        _stashDrawSource = FormattedItemList;
        _stashScrollParent = fixedSlots ? null : FirstScrollableParent(FormattedItemList.Find(x => x.Element != null)?.Element);
        _liveCellRects = tabType == InventoryType.DivinationStash || _stashScrollParent != null;
        // an item that was looked at in the last pass keeps its answer: the view did not change (a change of the view forces a
        // full pass), so only items new in their cell are asked. Tabs whose cells move or do not tell their visibility are
        // always asked in full
        var incremental = sameView && wasDrawing && !fullPass && !_liveCellRects &&
                          tabType is InventoryType.NormalStash or InventoryType.QuadStash;
        ItemsToDrawList = PickShown(FormattedItemList, incremental, _stashPass, fixedSlots, out StashTabValue, out _stashPass);
        LogStashTab(visibleStash, tab, cellCount);
    }

    /// <summary>The items looked at in the last pass of the stash, and which of them were shown.</summary>
    private (HashSet<CustomItem> Seen, HashSet<CustomItem> Shown) _stashPass = ([], []);

    /// <summary>The clock of the look at one shown cell that tells a change of the view.</summary>
    private readonly Stopwatch _viewCheckTimer = Stopwatch.StartNew();

    /// <summary>The open tab holds priced items that are not shown (other sub tabs, map tiers).</summary>
    private bool HasHiddenPriced()
    {
        foreach (var item in FormattedItemList)
        {
            if (item is { ItemType: not ItemTypes.None } && !_stashPass.Shown.Contains(item)) return true;
        }

        return false;
    }

    /// <summary>The same for the inventory.</summary>
    private (HashSet<CustomItem> Seen, HashSet<CustomItem> Shown) _inventoryPass = ([], []);

    /// <summary>
    /// The items of a grid that are on screen, with their cell rectangles, and their total. Asking a cell whether it is visible
    /// and where it is walks all its parents, so with <paramref name="incremental"/> an item seen in the last pass keeps
    /// its answer and only the items new in their cell are asked.
    /// </summary>
    private List<CustomItem> PickShown(List<CustomItem> items, bool incremental, (HashSet<CustomItem> Seen, HashSet<CustomItem> Shown) last,
        bool fixedStashSlots, out double total, out (HashSet<CustomItem> Seen, HashSet<CustomItem> Shown) pass)
    {
        total = 0;
        var now = Environment.TickCount64;
        var shown = new List<CustomItem>(items.Count);
        pass = (new HashSet<CustomItem>(items.Count), new HashSet<CustomItem>(items.Count));
        foreach (var item in items)
        {
            if (item?.Element == null || item.Element.Address == 0) continue;
            pass.Seen.Add(item);
            bool visible;
            // an item found hidden right after it was read is asked again for a second: a tab still being filled in
            // reports its cells hidden for a moment, and the answer would otherwise stay for as long as the item is kept
            if (incremental && last.Seen.Contains(item) && (last.Shown.Contains(item) || now - item.ReadAt > 1000))
            {
                visible = last.Shown.Contains(item);
            }
            else
            {
                visible = item.ItemType == ItemTypes.None || IsStashCellVisible(item.Element, fixedStashSlots);
                if (visible) item.CellRect = fixedStashSlots ? ReadFixedStashCellRect(item) : ReadPriceCellRect(item);
            }

            if (!visible) continue;
            pass.Shown.Add(item);
            if (double.IsFinite(item.PriceData.MinChaosValue) && item.PriceData.MinChaosValue > 0)
                total += item.PriceData.MinChaosValue;
            shown.Add(item);
        }

        return shown;
    }

    /// <summary>
    /// The cell of the first shown item that has a type: those are shown only when visible, so one turning hidden means the
    /// view changed. (An item without a type is shown visible or not; sampling one would refresh every frame.)
    /// </summary>
    private CustomItem FirstPricedShown()
    {
        foreach (var item in ItemsToDrawList)
        {
            if (item.ItemType != ItemTypes.None) return item;
        }

        return null;
    }

    /// <summary>Set when a change invalidates the stash item snapshot.</summary>
    private bool _forceItemRefresh;

    /// <summary>The inventory item list the shown items were picked from.</summary>
    private List<CustomItem> _inventoryDrawSource;
    private long _inventoryDrawAddress;

    private void GatherInventoryItems()
    {
        var settings = Settings.InventoryValueSettings;
        if (!_inventoryOpen || !settings.Show && !(settings.ShowItemPrices && Settings.PriceOverlaySettings.Show))
        {
            if (_inventoryDrawSource == null) return;
            InventoryTabValue = 0;
            InventoryItemsToDrawList = [];
            FormattedInventoryItemList = [];
            _inventoryDrawSource = null;
            _inventoryDrawAddress = 0;
            _inventoryPass = ([], []);
            return;
        }

        var address = InventoryPanel.Address;
        var newView = _inventoryDrawSource == null || _inventoryDrawAddress != address;
        if (newView)
        {
            InventoryItemsToDrawList = [];
            InventoryTabValue = 0;
        }

        var prices = PriceSource;
        if (newView || _inventoryPrices != prices || ItemRefreshDue(_inventoryUpdateTimer))
        {
            _inventoryUpdateTimer.Restart();
            var cells = ReadOrDefault(() => InventoryPanel[InventoryIndex.PlayerInventory]?.VisibleInventoryItems) ?? [];
            var expanded = ReadOrDefault(() => InventoryPanel[InventoryIndex.PlayerExpandedInventory]);
            FormattedInventoryItemList = FormatItems(expanded is { Address: not 0 } && ReadOrDefault(() => expanded.IsVisible)
                ? cells.Concat(ReadOrDefault(() => expanded.VisibleInventoryItems) ?? [])
                : cells);
            GetValue(FormattedInventoryItemList);
            _inventoryPrices = prices;
            _inventoryDrawAddress = address;
        }

        // what is shown is picked once per refresh, not every frame; the inventory grid does not hide parts of itself while
        // it is open, so only items new in their cell are asked where they are. One shown cell tells whether the grid moved
        // (the game window resized, the interface scaled): then every cell is asked again
        if (ReferenceEquals(_inventoryDrawSource, FormattedInventoryItemList)) return;
        var moved = false;
        if (InventoryItemsToDrawList.Find(x => x.CellRect.Width > 0) is { Element: { } cell } sample)
        {
            var live = ReadOrDefault(() => cell.GetClientRect());
            moved = RectChanged(live, sample.CellRect);
        }

        var incremental = !newView && !moved;
        _inventoryDrawSource = FormattedInventoryItemList;
        InventoryItemsToDrawList = PickShown(FormattedInventoryItemList, incremental, _inventoryPass, false, out InventoryTabValue, out _inventoryPass);
    }

    private readonly Dictionary<string, long> _lastErrorLogged = new();

    /// <summary>
    /// Runs one part of the overlay. A part that fails (the game UI changes under ExileApi, a window is half built)
    /// is logged at most once a minute and does not take the rest of the overlay down with it.
    /// </summary>
    /// <summary>Parts that failed, and until when they are skipped: a part failing every frame threw an exception every frame.</summary>
    private readonly Dictionary<string, long> _partFailedUntil = new();

    private void Guarded(string part, Action draw)
    {
        if (_partFailedUntil.Count > 0 && _partFailedUntil.TryGetValue(part, out var until))
        {
            if (Environment.TickCount64 < until) return;
            _partFailedUntil.Remove(part);
        }

        var started = Stopwatch.GetTimestamp();
        try
        {
            draw();
        }
        catch (Exception ex)
        {
            var now = Environment.TickCount64;
            _partFailedUntil[part] = now + 250;
            if (_lastErrorLogged.TryGetValue(part, out var last) && now - last < 60000) return;
            _lastErrorLogged[part] = now;
            LogError($"i16xaNe.Ninja, {part}: {ex.GetType().Name}: {ex.Message}");
            if (Settings.DebugSettings.EnableDebugLogging) LogError(ex.ToString());
        }
        finally
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogSlowPart(part, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    private readonly Dictionary<string, long> _slowPartLoggedAt = new();

    /// <summary>
    /// With debug logging on, a part of the overlay that took more than a few milliseconds in a frame is written to
    /// perf_debug.txt (once a second per part at most): what makes the game stutter can only be measured in the game.
    /// </summary>
    private void LogSlowPart(string part, double ms)
    {
        if (ms < 4) return;
        var now = Environment.TickCount64;
        if (_slowPartLoggedAt.TryGetValue(part, out var last) && now - last < 1000) return;
        _slowPartLoggedAt[part] = now;
        try
        {
            var area = ReadOrDefault(() => GameController.Area.CurrentArea?.Name);
            System.IO.File.AppendAllText(System.IO.Path.Join(DirectoryFullName, "perf_debug.txt"),
                $"{DateTime.Now:HH:mm:ss.fff} {part}: {ms:0.0} ms ({area}){Environment.NewLine}");
        }
        catch
        {
            // a diagnostic only
        }
    }

    public void DrawGraphics()
    {
        Guarded("style", UpdateStyleFrameState);
        Guarded("icons", UpdateStyleEveryFrame);
        Guarded("drop alerts", DrawDropAlerts);
        Guarded("Expedition", ProcessExpeditionWindow);
        Guarded("ground", ProcessItemsOnGround);
        Guarded("trade", ProcessTradeWindow);
        Guarded("divine font", ProcessDivineFontRewards);
        Guarded("disenchant window", DrawVillageUniqueWindow);
        Guarded("Sanctum", ShowSanctumOfferPrices);
        Guarded("Ultimatum", ProcessUltimatumPanel);
        Guarded("tooltip", ProcessHoveredItem);
        Guarded("inventory total", VisibleInventoryValue);
        Guarded("inventory prices", DrawInventoryItemPrices);
        Guarded("equipment prices", DrawEquipmentPrices);
        Guarded("currency exchange", ProcessExchangeCurrencyPicker);
        Guarded("ancestor rewards", ProcessAncestorFightRewards);
        Guarded("map device", DrawMapDevicePrices);
        Guarded("harvest", DrawHarvestPrices);
        Guarded("card exchange", DrawCardExchangePrice);
        Guarded("voyage", DrawVoyagePrices);
        Guarded("stash", DrawStashPrices);
        Guarded("league and vendor windows", DrawLeagueWindowPrices);
    }

    private void DrawStashPrices()
    {
        if (!_stashPanelOpen || _stashDrawSource == null) return;
        VisibleStashValue();
        var layout = Settings.StashValueSettings.GetPriceOverlayLayout(_stashTabType);
        if (!layout.Enabled || !StripsAllowed) return;
        var area = VisibleTabArea();
        var quad = _stashTabType == InventoryType.QuadStash;
        foreach (var customItem in ItemsToDrawList)
        {
            if (customItem.ItemType != ItemTypes.None)
                PriceBoxOverItem(customItem, area, layout, keptRect: !_liveCellRects, quad: quad);
        }
    }

    /// <summary>
    /// Where the items of the open stash tab are shown, with room for a strip above or below a cell at its edge. A strip that
    /// would fall outside is not drawn: a cell scrolled out of a list can keep a place on the screen, over the stash's own
    /// buttons and search box. Null when the tab does not tell its area.
    /// </summary>
    private RectangleF? VisibleTabArea()
    {
        // read with the items of the tab, not every frame
        var rect = _visibleTabRect;
        if (_stashScrollParent != null)
        {
            var scrollRect = ReadOrDefault(() => _stashScrollParent.GetClientRectCache);
            if (IsDrawableRect(scrollRect))
                return IsDrawableRect(rect) ? RectangleF.Intersect(rect, scrollRect) : scrollRect;
        }
        if (!IsDrawableRect(rect)) return null;
        if (_liveCellRects) return rect;
        var room = StripHeight + 4;
        return new RectangleF(rect.X - 2, rect.Y - room, rect.Width + 4, rect.Height + room * 2);
    }

    /// <summary>Price strips are on, and not hidden by a hovered item.</summary>
    private bool StripsAllowed =>
        Settings.PriceOverlaySettings.Show && !(Settings.PriceOverlaySettings.DoNotDrawWhileAnItemIsHovered && HoveredItem != null);

    private float StripHeight => PriceStripHeight(ImGui.GetTextLineHeight());

    private (List<CustomItem> Shown, int Count) _stashTopKey;
    private List<CustomItem> _stashTop = [];

    private readonly record struct WindowView(long Window, long Grid = 0, int Tab = 0, int Nested = -1);
    private readonly Dictionary<string, (WindowView View, long At, (CollectiveApiData Data, bool[] Rules) Source, List<CustomItem> Items)> _windowItemCache = new();

    /// <summary>
    /// The priced items of a window that is drawn every frame (trade, Expedition, reward choices). Reading an item from the game
    /// and pricing it is not cheap, so a window is read again only as often as the stash: every item update period. The cell
    /// of each item is read with it, so drawing costs no read of the game. Each snapshot belongs to one window and tab.
    /// </summary>
    private List<CustomItem> CachedItems(string key, WindowView view, Func<List<CustomItem>> build)
    {
        var now = Environment.TickCount64;
        var source = PriceSource;
        if (view.Window != 0 && _windowItemCache.TryGetValue(key, out var hit) && hit.View == view && hit.Source == source &&
            now - hit.At < Settings.DataSourceSettings.ItemUpdatePeriodMs.Value)
        {
            return hit.Items;
        }

        var items = build() ?? [];
        foreach (var item in items)
        {
            if (item?.Element != null) item.CellRect = ReadOrDefault(() => item.Element.GetClientRect());
        }

        _windowItemCache[key] = (view, now, source, items);
        return items;
    }

    private List<CustomItem> CachedPricedItems(string key, WindowView view, Func<IEnumerable<NormalInventoryItem>> read, bool basePrices = false) =>
        CachedItems(key, view, () =>
        {
            var items = FormatItems(read() ?? []);
            foreach (var item in items)
            {
                if (basePrices) GetValueHaggle(item);
                else GetValue(item);
            }

            return items;
        });

    private List<CustomItem> CachedVisibleItems(string key, WindowView view, Func<IEnumerable<NormalInventoryItem>> read) =>
        CachedItems(key, view, () => GetValue(FormatItems((read() ?? []).Where(cell =>
            cell is { Address: not 0 } && ReadOrDefault(() => cell.IsVisible)))));

    private void DrawWindowItemPrices(List<CustomItem> items, RectangleF? bounds = null, StashPriceOverlayLayout layout = null)
    {
        foreach (var item in items) PriceBoxOverItem(item, bounds, layout ?? BottomInsideLayout, keptRect: true);
    }

    private void DrawUtilityWindowPrices(string key, Func<Element> readWindow, Func<Element, IEnumerable<NormalInventoryItem>> readCells)
    {
        if (StripsAllowed && ReadOrDefault(readWindow) is { Address: not 0 } window && ReadOrDefault(() => window.IsVisible))
        {
            DrawWindowItemPrices(CachedVisibleItems(key, new WindowView(window.Address), () => readCells(window)));
        }
        else
        {
            _windowItemCache.Remove(key);
        }
    }

    private void DrawMapDevicePrices() =>
        DrawUtilityWindowPrices("map device", () => Settings.LeagueSpecificSettings.ShowUtilityWindowPrices ?
            GameController.IngameState.IngameUi.MapDeviceWindow : null, window => ((MapDeviceWindow)window).Items);

    private void DrawHarvestPrices() =>
        DrawUtilityWindowPrices("harvest", () => Settings.LeagueSpecificSettings.ShowUtilityWindowPrices ?
            GameController.IngameState.IngameUi.HorticraftingStationWindow : null,
            window => ((HarvestWindow)window).CraftInventory?.VisibleInventoryItems);

    private void DrawCardExchangePrice() =>
        DrawUtilityWindowPrices("card exchange", () => Settings.LeagueSpecificSettings.ShowUtilityWindowPrices ?
            GameController.IngameState.IngameUi.CardTradeWindow : null, window => [((CardTradeWindow)window).CardSlotItem]);

    private void DrawVoyagePrices()
    {
        var ui = GameController.IngameState.IngameUi;
        DrawUtilityWindowPrices("voyage charts", () => Settings.LeagueSpecificSettings.ShowVoyageWindowPrices ? ui.VoyageWindow : null,
            window => ((VoyageWindow)window).AvailableCharts);
        DrawUtilityWindowPrices("voyage capsule", () => Settings.LeagueSpecificSettings.ShowVoyageWindowPrices ? ui.VoyageCapsuleWindow : null,
            window => ((VoyageCapsuleWindow)window).Inventory?.VisibleInventoryItems);
    }

    private CustomItem Priced(CustomItem item)
    {
        GetValue(item);
        return item;
    }

    private readonly Dictionary<string, (double Price, bool DivineOrb)> _typePriceCache = new();
    private (CollectiveApiData Data, bool[] Rules) _typePriceCacheSource;

    /// <summary>The price of one item of a type (currency exchange list), kept until the prices are reloaded.</summary>
    private (double Price, bool DivineOrb) TypePrice(ExileCore.PoEMemory.Models.BaseItemType type)
    {
        var source = PriceSource;
        if (_typePriceCacheSource != source)
        {
            _typePriceCache.Clear();
            _typePriceCacheSource = source;
        }

        var key = type.Metadata ?? "";
        if (_typePriceCache.TryGetValue(key, out var known)) return known;
        try
        {
            var item = new CustomItem(type);
            GetValue(item);
            return _typePriceCache[key] = (item.PriceData.MinChaosValue, IsDivineOrb(item));
        }
        catch
        {
            // a type that cannot be read (no metadata) is kept as unpriced: thrown every frame, it would take the chips of
            // every option after it down too
            return _typePriceCache[key] = (0, false);
        }
    }

    /// <summary>
    /// Price strips on the items of the player's inventory
    /// </summary>
    private void DrawInventoryItemPrices()
    {
        if (!Settings.InventoryValueSettings.ShowItemPrices || !StripsAllowed || !_inventoryOpen) return;

        foreach (var customItem in InventoryItemsToDrawList)
        {
            if (customItem.ItemType == ItemTypes.None) continue;
            PriceBoxOverItem(customItem, null, BottomInsideLayout, keptRect: true);
        }
    }

    private static readonly InventoryIndex[] EquipmentSlots =
    [
        InventoryIndex.Helm, InventoryIndex.Amulet, InventoryIndex.Chest, InventoryIndex.LWeapon, InventoryIndex.RWeapon,
        InventoryIndex.LWeaponSwap, InventoryIndex.RWeaponSwap, InventoryIndex.LRing, InventoryIndex.RRing, InventoryIndex.Ring3,
        InventoryIndex.Gloves, InventoryIndex.Belt, InventoryIndex.Boots, InventoryIndex.Flask, InventoryIndex.Trinket,
    ];

    private void DrawEquipmentPrices()
    {
        if (!_inventoryOpen || !Settings.InventoryValueSettings.ShowEquipmentPrices || !StripsAllowed)
        {
            _windowItemCache.Remove("equipment");
            return;
        }

        IEnumerable<NormalInventoryItem> Cells()
        {
            foreach (var slot in EquipmentSlots)
            {
                var cells = ReadOrDefault(() => InventoryPanel[slot] is { Address: not 0, IsVisible: true } inventory
                    ? inventory.VisibleInventoryItems
                    : null);
                if (cells == null) continue;
                foreach (var cell in cells) yield return cell;
            }
        }

        DrawWindowItemPrices(CachedVisibleItems("equipment", new WindowView(InventoryPanel.Address), Cells));
    }

    /// <summary>The priced options of the currency exchange picker on screen, read ten times a second, not every frame.</summary>
    private (long Picker, long At, (CollectiveApiData Data, bool[] Rules) Source, List<(RectangleF Rect, double Price, bool AllowDivines, int Owned)> Chips) _pickerChips;

    public void ProcessExchangeCurrencyPicker()
    {
        if (!StripsAllowed || GameController.IngameState.IngameUi.CurrencyExchangePanel?.CurrencyPicker is not { IsValid: true, IsVisible: true } picker)
        {
            _pickerChips = default;
            return;
        }

        // every option is a few reads and its place a walk up its parents: the list is read again ten times a second
        // (scrolling shows within that), and drawn from what was read every frame
        var now = Environment.TickCount64;
        var source = PriceSource;
        if (_pickerChips.Chips == null || _pickerChips.Picker != picker.Address || _pickerChips.Source != source || now - _pickerChips.At > 100)
        {
            var chips = new List<(RectangleF, double, bool, int)>();
            var pickerRect = picker.OptionContainer.GetClientRectCache;
            foreach (var currencyOption in picker.Options)
            {
                var optionRect = currencyOption.GetClientRectCache;
                if (!pickerRect.Contains(optionRect) || currencyOption.ItemType is not { } itemType) continue;
                var (typePrice, divineOrb) = TypePrice(itemType);
                if (typePrice > 0) chips.Add((optionRect, typePrice, !divineOrb, Math.Max(0, currencyOption.Owned)));
            }

            _pickerChips = (picker.Address, now, source, chips);
        }

        // what a chip must not cover, read once for the whole list: the hovered item's tooltip and the game's own one
        RectangleF? gameTooltip = null;
        if (GameController.Game.IngameState.UIHover is { Address: not 0, IsValid: true } hover &&
            ItemTooltip(hover) is { IsValid: true, IsVisible: true } foundTooltip)
        {
            gameTooltip = foundTooltip.GetClientRectCache;
        }

        var hoveredTooltip = HoveredItemTooltipRect;
        Func<RectangleF, bool> covered = chip => (hoveredTooltip?.Intersects(chip) ?? false) || (gameTooltip?.Intersects(chip) ?? false);
        foreach (var (optionRect, typePrice, allowDivines, owned) in _pickerChips.Chips)
        {
            // the price of one at the top right of the option, the worth of what you own at the bottom right
            DrawPriceChip(new Vector2(optionRect.Right - 2, optionRect.Top + 2), true, false, null, typePrice, covered, allowDivines);
            if (owned > 0)
            {
                DrawPriceChip(new Vector2(optionRect.Right - 2, optionRect.Bottom - 2), true, true, _labels.Owned, typePrice * owned, covered, allowDivines);
            }
        }
    }

    /// <summary>
    /// Price of an item in a league or vendor window: the same strip as in the stash, always at the bottom of the cell
    /// </summary>
    private void DrawItemPriceInline(CustomItem customItem, bool keptRect = false)
    {
        if (customItem.Element == null) return;
        PriceBoxOverItem(customItem, null, BottomInsideLayout, keptRect);
    }

    /// <summary>
    /// The rows of the hovered item's tooltip, kept while the same item is hovered: the item is read again a few times a
    /// second (a new object then), the rows are not rebuilt and reformatted every frame in between.
    /// </summary>
    private ((CustomItem Item, double Divine, StyleLabels Labels, bool Haggle) Key, (List<List<TooltipRow>> Sections, bool ShowChangeLine, double Price) Rows)
        _tooltipRows;

    private void ProcessHoveredItem()
    {
        if (!Settings.HoveredItemSettings.Show) return;
        if (HoveredItem == null || HoveredItem.ItemType == ItemTypes.None) return;

        var key = (HoveredItem, _divineValue, _labels, _haggleOpen);
        if (_tooltipRows.Rows.Sections == null || _tooltipRows.Key != key) _tooltipRows = (key, BuildHoveredTooltip());
        var (nonEmptySections, showChangeLine, priceInChaos) = _tooltipRows.Rows;
        if (nonEmptySections.Count == 0 && !showChangeLine) return;

        var hover = Settings.HoveredItemSettings;
        if (hover.FixedPosition)
        {
            ImGui.SetNextWindowPos(new Vector2(hover.FixedX.Value, hover.FixedY.Value));
        }
        else if (hover.OffsetX.Value != 0 || hover.OffsetY.Value != 0)
        {
            // next to the cursor, shifted by the offsets; kept on the screen
            var display = ImGui.GetIO().DisplaySize;
            var position = ImGui.GetMousePos() + new Vector2(hover.OffsetX.Value, hover.OffsetY.Value);
            position = Vector2.Clamp(position, Vector2.Zero, Vector2.Max(Vector2.Zero, display - new Vector2(120, 60)));
            ImGui.SetNextWindowPos(position);
        }

        DrawPriceTooltip(nonEmptySections, priceInChaos, showChangeLine);
    }

    private (List<List<TooltipRow>> Sections, bool ShowChangeLine, double Price) BuildHoveredTooltip()
    {
        var sections = new List<List<TooltipRow>> { new() };
        void AddSection() => sections.Add([]);
        void AddText(string text) => sections[^1].Add(new TooltipRow(TooltipRowKind.Text, text));
        void AddDivine(string text) => sections[^1].Add(new TooltipRow(TooltipRowKind.Price, _labels.Divine, text, true));
        void AddChaos(string text) => sections[^1].Add(new TooltipRow(TooltipRowKind.Price, _labels.Chaos, text));

        // a caption with a price that switches to divines like everywhere else. Formatted without its sign, which is put in
        // front: a big loss is shown in divines as a big profit is
        void AddPrice(string caption, double chaos, Color? color = null)
        {
            var (number, inDivines) = FormatPrice(Math.Abs(chaos));
            var signed = chaos < 0 ? "-" : color != null && chaos > 0 ? "+" : "";
            sections[^1].Add(new TooltipRow(TooltipRowKind.Price, caption, signed + number, inDivines, color));
        }

        string DustText(string uniqueName)
        {
            var dust = ComputeDust(DisenchantValueOf(uniqueName));
            return dust == null ? null : ((double)dust.Value).FormatNumber(0);
        }

        var hasMeaningfulSparklinePoints = HoveredItem.PriceData.ChangeSparkline7Days.Any(x => x.HasValue && x.Value != 0f);
        var hasBasePrice = HoveredItem.PriceData.MinChaosValue > 0 || HoveredItem.PriceData.MaxChaosValue > 0;
        var showChangeLine = hasBasePrice && hasMeaningfulSparklinePoints;

        var priceInChaos = HoveredItem.PriceData.MinChaosValue;
        // no divine lines while the divine price is unknown, and never for a Divine Orb itself
        var priceInDivines = _divineValue > 0 && !IsDivineOrb(HoveredItem) ? priceInChaos / _divineValue : 0;
        var priceInDivinesText = priceInDivines.FormatNumber(2);
        var minPriceText = priceInChaos.FormatNumber(2, Settings.VisualPriceSettings.MaximalValueForFractionalDisplay);
        var perOne = _labels.PerOne;
        AddSection();
        switch (HoveredItem.ItemType)
        {
            case ItemTypes.Currency:
            case ItemTypes.Essence:
            case ItemTypes.Fragment:
            case ItemTypes.Scarab:
            case ItemTypes.Resonator:
            case ItemTypes.Fossil:
            case ItemTypes.Oil:
            case ItemTypes.Artifact:
            case ItemTypes.Catalyst:
            case ItemTypes.DeliriumOrbs:
            case ItemTypes.Vials:
            case ItemTypes.DivinationCard:
            case ItemTypes.Incubator:
            case ItemTypes.Wombgift:
            case ItemTypes.Tattoo:
            case ItemTypes.Omen:
            case ItemTypes.KalguuranRune:
            case ItemTypes.AllflameEmber:
            case ItemTypes.DjinnCoin:
            case ItemTypes.Astrolabe:
            case ItemTypes.Ducat:
                if (priceInDivines >= 0.1)
                {
                    var priceInDivinessPerOne = priceInDivines / HoveredItem.CurrencyInfo.StackSize;
                    AddDivine(priceInDivinessPerOne >= 0.1 && HoveredItem.CurrencyInfo.StackSize > 1
                        ? $"{priceInDivinesText}   ({priceInDivinessPerOne.FormatNumber(2)} {perOne})"
                        : $"{priceInDivinesText}");
                }

                AddChaos(HoveredItem.CurrencyInfo.StackSize > 1
                    ? $"{minPriceText}   ({(priceInChaos / HoveredItem.CurrencyInfo.StackSize).FormatNumber(2, Settings.VisualPriceSettings.MaximalValueForFractionalDisplay)} {perOne})"
                    : $"{minPriceText}");
                break;
            case ItemTypes.UniqueAccessory:
            case ItemTypes.UniqueArmour:
            case ItemTypes.UniqueFlask:
            case ItemTypes.UniqueJewel:
            case ItemTypes.UniqueMap:
            case ItemTypes.UniqueWeapon:
                if (HoveredItem.UniqueNameCandidates.Any())
                {
                    // the dust value is known only after a unique was shown to Rog; without it the brackets are left out
                    string Candidate(string name) => DustText(name) is { } dust ? $"{ToLocalName(name)} (disenchants for {dust})" : ToLocalName(name);
                    AddText(HoveredItem.UniqueNameCandidates.Count == 1
                        ? $"Identified as: {Candidate(HoveredItem.UniqueNameCandidates.First())}"
                        : $"Identified as one of:\n{string.Join('\n', HoveredItem.UniqueNameCandidates.Select(Candidate))}");
                }

                AddSection();
                // an unidentified unique with several candidates is a range, its upper end decides about the divine line
                var maxPriceInDivines = _divineValue > 0 ? HoveredItem.PriceData.MaxChaosValue / _divineValue : 0;
                if (maxPriceInDivines >= 0.1)
                {
                    var maxDivinePriceText = maxPriceInDivines.FormatNumber(2);
                    AddDivine(priceInDivinesText != maxDivinePriceText
                        ? $"{priceInDivinesText} - {maxDivinePriceText}"
                        : $"{priceInDivinesText}");
                }

                var maxPriceText = HoveredItem.PriceData.MaxChaosValue.FormatNumber(2, Settings.VisualPriceSettings.MaximalValueForFractionalDisplay);
                AddChaos(minPriceText != maxPriceText
                    ? $"{minPriceText} - {maxPriceText}"
                    : $"{minPriceText}");

                if (!string.IsNullOrEmpty(HoveredItem.UniqueName) && DustText(HoveredItem.UniqueName) is { } ownDust)
                {
                    AddText($"Disenchants for {ownDust}");
                }

                break;
            case ItemTypes.InscribedUltimatum when HoveredItem.Ultimatum is { } deal:
            {
                var st = Settings.StyleSettings;
                if (!string.IsNullOrEmpty(deal.GiveName))
                {
                    AddPrice($"{_labels.Give}: {deal.GiveName}", deal.GiveChaos);
                }

                AddPrice($"{_labels.Get}: {deal.GetName}", deal.GetChaos);
                AddSection();
                var profit = deal.Profit;
                AddPrice(profit < 0 ? _labels.Loss : _labels.Profit, profit,
                    profit > 0 ? st.ProfitColor.Value : profit < 0 ? st.LossColor.Value : st.NormalTextColor.Value);
                break;
            }
            case ItemTypes.Map:
            case ItemTypes.Invitation:
            case ItemTypes.SkillGem:
            case ItemTypes.ClusterJewel:
            case ItemTypes.InscribedUltimatum:
            case ItemTypes.Beast:
                if (priceInDivines >= 0.1)
                    AddDivine($"{priceInDivinesText}");

                AddChaos($"{minPriceText}");
                break;
            case ItemTypes.BaseType:
                if (priceInChaos <= 0) break;
                if (priceInDivines >= 0.1)
                    AddDivine($"{priceInDivinesText}");

                AddChaos($"{minPriceText}");
                AddText("Based on BaseType");
                break;
        }

        if (Settings.DebugSettings.EnableDebugLogging)
        {
            AddSection();
            AddText($"UniqueName: {HoveredItem.UniqueName}"
                    + $"\nBaseName: {HoveredItem.BaseName}"
                    + $"\nItemType: {HoveredItem.ItemType}"
                    + $"\nMapType: {HoveredItem.MapInfo.MapType}"
                    + $"\nDetailsId: {HoveredItem.PriceData.DetailsId}"
                    + (HoveredItem.ClusterJewelData is { } cluster
                        ? $"\nCluster: {cluster.Name ?? "(no name read)"} | {cluster.PassiveCount} passives | ilvl {HoveredItem.ItemLevel}"
                        : ""));
        }

        // artifact costs exist only at an Expedition vendor: no other tooltip is searched for one
        if (Settings.LeagueSpecificSettings.ShowArtifactChaosPrices && _haggleOpen)
        {
            if (TryGetArtifactPrice(HoveredItem, out var amount, out var artifactName) && amount > 0)
            {
                AddSection();
                sections[^1].Add(new TooltipRow(TooltipRowKind.Price, $"100 {artifactName}", (priceInChaos / amount * 100).FormatNumber(2)));
            }
        }

        return (sections.Where(x => x.Count > 0).ToList(), showChangeLine, priceInChaos);
    }

    private static void DrawInlineSparkline(List<float?> sparklinePoints, HoveredItemSparklineSettings sparklineSettings)
    {
        var chartWidth = Math.Max(20f, sparklineSettings.Width.Value);
        var chartHeight = Math.Max(8f, sparklineSettings.Height.Value);
        var chartPadding = Math.Max(0f, sparklineSettings.Padding.Value);
        var axisThickness = Math.Max(0.5f, sparklineSettings.BorderThickness.Value);
        var trendThickness = Math.Max(0.5f, sparklineSettings.TrendThickness.Value);

        ImGui.BeginGroup();
        var drawList = ImGui.GetWindowDrawList();
        var chartOrigin = ImGui.GetCursorScreenPos();

        var axisColor = ImGui.GetColorU32(sparklineSettings.AxisColor.Value.ToImgui());
        var upColor = ImGui.GetColorU32(sparklineSettings.UpTrendColor.Value.ToImgui());
        var downColor = ImGui.GetColorU32(sparklineSettings.DownTrendColor.Value.ToImgui());

        var chartMax = chartOrigin + new Vector2(chartWidth, chartHeight);
        drawList.AddRect(chartOrigin, chartMax, axisColor, 0f, axisThickness);

        var innerMin = chartOrigin + new Vector2(chartPadding, chartPadding);
        var innerMax = chartMax - new Vector2(chartPadding, chartPadding);
        var innerSize = new Vector2(Math.Max(1f, innerMax.X - innerMin.X), Math.Max(1f, innerMax.Y - innerMin.Y));

        var numericPoints = sparklinePoints.Where(value => value.HasValue).Select(value => value.Value).ToList();
        if (numericPoints.Count < 2)
        {
            ImGui.Dummy(new Vector2(chartWidth, chartHeight));
            ImGui.EndGroup();
            return;
        }

        var minValue = numericPoints.Min();
        var maxValue = numericPoints.Max();
        var valueRange = Math.Max(maxValue - minValue, 0.001f);

        if (minValue < 0 && maxValue > 0)
        {
            var zeroY = innerMin.Y + innerSize.Y - (0 - minValue) / valueRange * innerSize.Y;
            zeroY = Clamp(zeroY, innerMin.Y, innerMax.Y);
            drawList.AddLine(innerMin with {Y = zeroY}, innerMax with {Y = zeroY}, axisColor, axisThickness);
        }

        Vector2? previousScreenPoint = null;
        for (var i = 0; i < sparklinePoints.Count; i++)
        {
            var pointValue = sparklinePoints[i];
            if (!pointValue.HasValue)
            {
                previousScreenPoint = null;
                continue;
            }

            var xRatio = sparklinePoints.Count == 1 ? 0 : i / (float)(sparklinePoints.Count - 1);
            var screenX = Clamp(innerMin.X + xRatio * innerSize.X, innerMin.X, innerMax.X);
            var screenY = Clamp(innerMin.Y + innerSize.Y - (pointValue.Value - minValue) / valueRange * innerSize.Y, innerMin.Y, innerMax.Y);
            var currentScreenPoint = new Vector2(screenX, screenY);
            if (previousScreenPoint.HasValue)
            {
                drawList.AddLine(previousScreenPoint.Value, currentScreenPoint, pointValue.Value >= 0 ? upColor : downColor, trendThickness);
            }

            previousScreenPoint = currentScreenPoint;
        }

        ImGui.Dummy(new Vector2(chartWidth, chartHeight));
        ImGui.EndGroup();
        return;

        static float Clamp(float value, float min, float max)
        {
            return Math.Max(min, Math.Min(max, value));
        }
    }

    private (long At, bool Open) _chatOpen;

    /// <summary>Whether the chat is open, read ten times a second (a walk up the parents of the chat panel).</summary>
    private bool ChatOpen()
    {
        var now = Environment.TickCount64;
        if (now - _chatOpen.At >= 100) _chatOpen = (now, ReadOrDefault(() => GameController.Game.IngameState.IngameUi.ChatTitlePanel is { IsVisible: true }));
        return _chatOpen.Open;
    }

    private void VisibleStashValue()
    {
        if (!Settings.StashValueSettings.Show ||
            !_stashPanelOpen ||
            !Settings.StashValueSettings.IgnoreChatPanel && ChatOpen()) return;

        var pos = new Vector2(Settings.StashValueSettings.PositionX.Value, Settings.StashValueSettings.PositionY.Value);
        var count = Settings.StashValueSettings.TopValuedItemCount.Value;
        // grouping and sorting the whole tab is redone only when the shown items or the count change, not every frame
        // (by the list itself: a tab of as many items as the last one is another tab all the same)
        var key = (ItemsToDrawList, count);
        if (!_stashTopKey.Equals(key))
        {
            _stashTopKey = key;
            _stashTop = GetTopValueItems(ItemsToDrawList).Take(count).ToList();
        }

        DrawValuePanel(pos, _labels.TabValue, StashTabValue, _stashTop, Settings.StashValueSettings.EnableBackground);
    }

    private static IEnumerable<CustomItem> GetTopValueItems(List<CustomItem> items)
    {
        return items
            .Where(x => x.PriceData.MinChaosValue > 0 && double.IsFinite(x.PriceData.MinChaosValue))
            .GroupBy(x => (x.PriceData.DetailsId, x.BaseName, 
                UniqueName: x.ItemType == ItemTypes.Beast ? null : x.UniqueName, 
                x.ItemType, x.CapturedMonsterName))
            .Select(group => new CustomItem
            {
                PriceData = { MinChaosValue = group.Sum(i => i.PriceData.MinChaosValue) },
                CurrencyInfo = { StackSize = group.Sum(i => i.CurrencyInfo.StackSize) },
                BaseName = group.Key.ItemType switch
                {
                    ItemTypes.Beast => group.Key.CapturedMonsterName,
                    _ => string.IsNullOrWhiteSpace(group.Key.UniqueName) ? group.Key.BaseName : group.Key.UniqueName,
                },
            })
            .OrderByDescending(x => x.PriceData.MinChaosValue);
    }

    private void VisibleInventoryValue()
    {
        if (!Settings.InventoryValueSettings.Show.Value || !_inventoryOpen) return;

        // fixed position: PositionX/Y is the top left corner, as before
        var anchor = new Vector2(Settings.InventoryValueSettings.PositionX.Value, Settings.InventoryValueSettings.PositionY.Value);
        var docked = false;
        if (Settings.InventoryValueSettings.DockTotalToInventory)
        {
            var playerInventory = InventoryPanel[InventoryIndex.PlayerInventory];
            var gridRect = playerInventory?.InventoryUIElement?.GetClientRectCache ?? playerInventory?.GetClientRectCache ?? default;
            if (gridRect is { Width: > 0, Height: > 0 })
            {
                // right aligned, just above the grid
                anchor = new Vector2(gridRect.Right, gridRect.Top - PlaqueHeight - 4);
                docked = true;
            }
        }

        DrawTotalPlaque(anchor, docked, InventoryTabValue);
    }

    /// <summary>The strip of a reward choice: above the item, outside its cell.</summary>
    private static readonly StashPriceOverlayLayout AboveItemLayout = new();

    private bool ShouldDrawItemPrice(double value) =>
        double.IsFinite(value) && value > 0 &&
        (!Settings.PriceOverlaySettings.ShowAboveMinValueOnly || value >= Settings.PriceOverlaySettings.MinValueForDisplay.Value);

    /// <param name="keptRect">
    /// The item lies in a grid that keeps still (stash tab, inventory, league window): the cell rectangle read when the
    /// shown items were picked is used instead of asking the game again for every strip every frame
    /// </param>
    private void PriceBoxOverItem(CustomItem item, RectangleF? containerBox, StashPriceOverlayLayout layout = null, bool keptRect = false, bool quad = false)
    {
        var itemValue = item.PriceData.MinChaosValue;
        if (!ShouldDrawItemPrice(itemValue) || item.Element == null) return;

        layout ??= AboveItemLayout;

        var box = keptRect && item.CellRect.Width > 0 ? item.CellRect : ReadPriceCellRect(item);
        if (!IsDrawableRect(box)) return;
        // on whole pixels: the game scales its interface, and a strip or frame on a fraction of a pixel has blurred edges
        box = new RectangleF(MathF.Round(box.X), MathF.Round(box.Y), MathF.Round(box.Width), MathF.Round(box.Height));
        var width = box.Width;
        var stripHeight = StripHeight;
        if (quad)
        {
            const int quadColumns = 24;
            var tile = MathF.Round(MathF.Min(_visibleTabRect.Width, _visibleTabRect.Height) / quadColumns);
            var cell = MathF.Min(box.Width, box.Height);
            if (tile > 0) cell = MathF.Min(cell, tile);
            width = cell;
            stripHeight = MathF.Min(stripHeight, QuadStripHeight(cell));
        }

        var drawBox = ItemStripBounds(box, width, stripHeight, layout, quad);

        if (containerBox is { } bounds && (!bounds.Contains(box.Center) || !bounds.Contains(drawBox)) ||
            drawBox.Intersects(HoveredItemTooltipRect ?? default)) return;

        // the colour tier always follows the whole stack, the printed number may be the unit value
        var tierValue = item.PriceData.MinChaosValue;
        Color? textColor = null;
        if (Settings.PriceOverlaySettings.ShowUnitValue && item.CurrencyInfo.StackSize > 0)
        {
            itemValue /= item.CurrencyInfo.StackSize;
            if (itemValue < Settings.PriceOverlaySettings.UnitValueHintThreshold) textColor = Color.Red;
        }

        var canFrame = (containerBox?.Contains(box) ?? true) && !(HoveredItemTooltipRect?.Intersects(box) ?? false);
        DrawPriceStrip(box, drawBox, layout, tierValue, itemValue, textColor, !IsDivineOrb(item), quad, canFrame);
    }

    private static bool IsDrawableRect(RectangleF rect) =>
        float.IsFinite(rect.X) && float.IsFinite(rect.Y) && float.IsFinite(rect.Width) && float.IsFinite(rect.Height) &&
        rect.Width > 0 && rect.Height > 0;

    private static RectangleF ReadPriceCellRect(CustomItem item)
    {
        if (item.Element is DivinationInventoryItem)
        {
            // The inventory subtype can report a synthetic slot. The base UI element follows the card widget.
            item.LiveCellElement ??= ReadOrDefault(() => item.Element.AsObject<Element>());
            return ReadOrDefault(() => item.LiveCellElement?.GetClientRect() ?? default);
        }

        return ReadOrDefault(() => item.Element.GetClientRect());
    }

    private static bool RectChanged(RectangleF current, RectangleF previous) =>
        MathF.Abs(current.X - previous.X) > 1 || MathF.Abs(current.Y - previous.Y) > 1 ||
        MathF.Abs(current.Width - previous.Width) > 1 || MathF.Abs(current.Height - previous.Height) > 1;

    /// <summary>Starts a program (the browser, the explorer); a failure is logged instead of breaking the ImGui frame around it.</summary>
    private void StartProcess(ProcessStartInfo info)
    {
        try
        {
            Process.Start(info);
        }
        catch (Exception ex)
        {
            LogError($"i16xaNe.Ninja: unable to start {info.FileName}: {ex.Message}");
        }
    }

    private void PriceBoxOverItemHaggle(CustomItem item)
    {
        if (item.PriceData.ItemBasePrices.Count == 0)
            return;

        var bestBasePrice = item.PriceData.ItemBasePrices.Max();
        if (!ShouldDrawItemPrice(bestBasePrice)) return;
        var box = item.CellRect.Width > 0 ? item.CellRect : item.Element.GetClientRectCache;
        var drawBox = new RectangleF(box.X, box.Y + 2, box.Width, MathF.Min(StripHeight, box.Height - 4));
        // like everywhere else, the game's tooltip of a hovered item is not covered
        if (drawBox.Intersects(HoveredItemTooltipRect ?? default)) return;
        DrawPriceStrip(box, drawBox, TopInsideLayout, bestBasePrice, bestBasePrice,
            canFrame: !(HoveredItemTooltipRect?.Intersects(box) ?? false));
        if (Settings.DebugSettings.EnableDebugLogging)
            Graphics.DrawText(string.Join(",", item.PriceData.ItemBasePrices), new Vector2(drawBox.Center.X, drawBox.Bottom), Settings.StyleSettings.NormalTextColor, FontAlign.Center);
    }

    /// <summary>Whether the Expedition vendor window is open, read once a frame.</summary>
    private bool _haggleOpen;

    /// <summary>The kind of the Expedition vendor, from the title of its window, read twice a second.</summary>
    private (long Panel, long At, string Vendor) _haggleVendor;

    private void ProcessExpeditionWindow()
    {
        if (!_haggleOpen)
        {
            // the cells are reused for the next vendor's stock
            if (_artifactCostCache.Count > 0) _artifactCostCache.Clear();
            _windowItemCache.Remove("expedition:gamble");
            _windowItemCache.Remove("expedition:stock");
            _haggleVendor = default;
            return;
        }

        if (!Settings.LeagueSpecificSettings.ShowExpeditionVendorOverlay || !StripsAllowed)
        {
            _windowItemCache.Remove("expedition:gamble");
            _windowItemCache.Remove("expedition:stock");
            return;
        }

        var now = Environment.TickCount64;
        if (_haggleVendor.Panel != HagglePanel.Address || now - _haggleVendor.At > 500)
        {
            _haggleVendor = (HagglePanel.Address, now, ReadOrDefault(() => HagglePanel.VendorWindowTitle)?.Trim());
        }

        var vendor = _haggleVendor.Vendor;
        var view = new WindowView(HagglePanel.Address);
        IEnumerable<NormalInventoryItem> ReadItems() => HagglePanel.InventoryItems?.Where(cell =>
            cell is { Address: not 0 } && ReadOrDefault(() => cell.IsVisible));

        if (vendor is "Gamble" or "Азартная игра" or "Азартные игры" ||
            vendor?.Contains("Gwennen", StringComparison.OrdinalIgnoreCase) == true ||
            vendor?.Contains("Гвеннен", StringComparison.OrdinalIgnoreCase) == true)
        {
            _windowItemCache.Remove("expedition:stock");
            foreach (var customItem in CachedPricedItems("expedition:gamble", view, ReadItems, basePrices: true))
            {
                PriceBoxOverItemHaggle(customItem);
            }
        }
        else
        {
            _windowItemCache.Remove("expedition:gamble");
            var tooltipRect = HoveredItemTooltipRect ?? default;
            foreach (var customItem in CachedPricedItems("expedition:stock", view, ReadItems))
            {
                var box = customItem.CellRect.Width > 0 ? customItem.CellRect : customItem.Element.GetClientRectCache;
                if (tooltipRect.Intersects(box))
                {
                    continue;
                }

                if (customItem.PriceData.MinChaosValue > 0)
                {
                    // at the top of the cell: the artifact price below sits in the bottom left corner
                    PriceBoxOverItem(customItem, null, TopInsideLayout, keptRect: true);
                }

                if (Settings.LeagueSpecificSettings.ShowArtifactChaosPrices && TryGetArtifactPrice(customItem, out var amount, out var artifactName) &&
                    customItem.PriceData.MinChaosValue > 0 && amount > 0)
                {
                    // what 100 of the asked artifact are worth through this item, at the bottom left of the cell
                    DrawPriceChip(new Vector2(box.Left + 1, box.Bottom - 1), false, true, $"100 {artifactName[..Math.Min(3, artifactName.Length)]}",
                        customItem.PriceData.MinChaosValue / amount * 100);
                }
            }
        }
    }

    private void ProcessTradeWindow()
    {
        if (!Settings.TradeWindowSettings.Show && !Settings.PriceOverlaySettings.Show)
        {
            _windowItemCache.Remove("trade:yours");
            _windowItemCache.Remove("trade:theirs");
            return;
        }

        // trading with a player, or selling to a vendor; the offers are read only when the cached ones are due
        var ui = GameController.IngameState.IngameUi;
        Element window, dialog, yoursGrid, theirsGrid;
        Func<IEnumerable<NormalInventoryItem>> yours, theirs;
        if (ui.TradeWindow is { IsVisible: true } trade)
        {
            (window, yoursGrid, theirsGrid) = (trade, trade.YourOfferElement, trade.OtherOfferElement);
            (dialog, yours, theirs) = (trade.SellDialog, () => trade.YourOffer, () => trade.OtherOffer);
        }
        else if (ui.SellWindow is { IsVisible: true } sell)
        {
            (window, yoursGrid, theirsGrid) = (sell, sell.YourOffer, sell.OtherOffer);
            (dialog, yours, theirs) = (sell.SellDialog, () => sell.YourOfferItems, () => sell.OtherOfferItems);
        }
        else
        {
            _windowItemCache.Remove("trade:yours");
            _windowItemCache.Remove("trade:theirs");
            return;
        }

        if (dialog is not { Address: not 0 }) return;
        var yourItems = CachedVisibleItems("trade:yours", new WindowView(window.Address, yoursGrid?.Address ?? dialog.Address), yours);
        var theirItems = CachedVisibleItems("trade:theirs", new WindowView(window.Address, theirsGrid?.Address ?? dialog.Address), theirs);
        if (yourItems.Count + theirItems.Count == 0) return;

        if (StripsAllowed)
        {
            DrawWindowItemPrices(yourItems);
            DrawWindowItemPrices(theirItems);
        }
        if (!Settings.TradeWindowSettings.Show) return;

        var yourTradeWindowValue = yourItems.Sum(x => x.PriceData.MinChaosValue);
        var theirTradeWindowValue = theirItems.Sum(x => x.PriceData.MinChaosValue);
        // to the right of the trade dialog, vertically centred on it
        var dialogRect = dialog.GetClientRectCache;
        var anchor = new Vector2(dialogRect.Right, dialogRect.Center.Y)
                     + new Vector2(Settings.TradeWindowSettings.OffsetX, Settings.TradeWindowSettings.OffsetY);
        DrawTradePanel(anchor, theirTradeWindowValue, yourTradeWindowValue);
    }

    private void ProcessDivineFontRewards()
    {
        if (!StripsAllowed ||
            GameController.IngameState.IngameUi.LabyrinthDivineFontPanel is not { IsVisible: true } window)
        {
            _windowItemCache.Remove("divine font");
            return;
        }

        var rewards = CachedItems("divine font", new WindowView(window.Address), () => (window.GemElements ?? [])
            .Where(x => x is { IsVisible: true, ChildCount: > 0 } && x[0]?.Entity != null)
            .Select(x => Priced(new CustomItem(x[0].Entity, x)))
            .ToList());
        DrawWindowItemPrices(rewards, layout: AboveItemLayout);
    }

    private string _disenchantFilter = "";
    private float _minDisenchantValue = 0;
    private float _maxDisenchantCost = 1000;
    private readonly CachedValue<List<VillageUniqueDisenchantValue>> _disenchantCache;
    private static List<(string UniqueName, float Value)> _persistedDisenchantData;
    private static List<VillageUniqueDisenchantValue> _lastLiveData;

    private static Dictionary<string, float> _disenchantByName = new();

    private List<(string UniqueName, float Value)> DisenchantData
    {
        get
        {
            var live = _disenchantCache.Value;
            if (live?.Count > 0 && live != _lastLiveData)
            {
                _lastLiveData = live;
                _persistedDisenchantData = live
                    .Select(x => (ToEnglishName(x.UniqueName?.Text?.Replace('\x2019', '\x27')) ?? "", x.Value))
                    .ToList();
                _disenchantByName = _persistedDisenchantData
                    .Where(x => x.UniqueName.Length > 0)
                    .GroupBy(x => x.UniqueName)
                    .ToDictionary(x => x.Key, x => x.First().Value);
            }
            return _persistedDisenchantData ?? [];
        }
    }

    /// <summary>The disenchant value of a unique by its English name, null while Rog has not shown it.</summary>
    private float? DisenchantValueOf(string uniqueName)
    {
        _ = DisenchantData;
        return uniqueName != null && _disenchantByName.TryGetValue(uniqueName, out var value) ? value : null;
    }

    private CollectiveApiData _disenchantPricesData;
    private Dictionary<string, double> _disenchantUniquePrices = new();
    private HashSet<string> _disenchantExcluded = [];

    /// <summary>
    /// The cheapest price of every armour, weapon and accessory unique, and the uniques Rog does not take,
    /// built once per price load instead of every frame the window is open.
    /// </summary>
    private void EnsureDisenchantPrices()
    {
        var data = CollectedData;
        if (data == null || ReferenceEquals(_disenchantPricesData, data)) return;

        static string Clean(string name) => name.Replace('\x2019', '\x27');
        // a foil copy is never what is disenchanted
        var priced = (data.UniqueArmours.Lines ?? [])
            .Concat(data.UniqueWeapons.Lines ?? [])
            .Concat(data.UniqueAccessories.Lines ?? [])
            .Where(x => x is { IsFoil: false, Name: not null })
            .Select(x => (x.Name, x.ChaosValue));
        // one entry per name over all three lists: the same name in two lists no longer breaks the table
        _disenchantUniquePrices = priced
            .GroupBy(x => Clean(x.Name))
            .ToDictionary(x => x.Key, x => x.Min(y => y.ChaosValue ?? 0));
        _disenchantExcluded = (data.UniqueFlasks.Lines ?? []).Select(x => x?.Name)
            .Concat((data.UniqueMaps.Lines ?? []).Select(x => x?.Name))
            .Concat((data.UniqueJewels.Lines ?? []).Select(x => x?.Name))
            .Where(x => x != null)
            .Select(Clean)
            .ToHashSet();
        // marked only once built: a build that failed half way is tried again, not left empty until the next price load
        _disenchantPricesData = data;
    }

    private readonly record struct DisenchantRow(string Name, double Cost, float Value, double ValuePerChaos, string CostText, string ValueText, string PerChaosText);

    private (List<(string UniqueName, float Value)> Data, Dictionary<string, double> Prices, string Filter, float Min, float Max, int Column,
        ImGuiSortDirection Direction) _disenchantRowsKey;
    private List<DisenchantRow> _disenchantRows = [];

    /// <summary>The rows of the disenchant window: priced, filtered, sorted and formatted.</summary>
    private List<DisenchantRow> BuildDisenchantRows(List<(string UniqueName, float Value)> data, int column, ImGuiSortDirection direction)
    {
        var uniquePrices = _disenchantUniquePrices;
        var excludedUniques = _disenchantExcluded;
        var all = data.ExceptBy(excludedUniques, x => x.UniqueName)
            .Select(x =>
            {
                var cost = uniquePrices.GetValueOrDefault(x.UniqueName);
                var value = x.Value * 2500;
                var perChaos = uniquePrices.TryGetValue(x.UniqueName, out var price) ? value / Math.Max(1, price) : 0;
                return (Name: x.UniqueName, Cost: cost, Value: value, PerChaos: perChaos);
            })
            .ToList();
        if (all.Count == 0)
        {
            return [new DisenchantRow("No items in game's memory...\nYou may need to approach Rog and give him\na unique one for data to show up", 0, -1, 0, "", "", "")];
        }

        IEnumerable<(string Name, double Cost, float Value, double PerChaos)> rows = all
            .Where(x => string.IsNullOrEmpty(_disenchantFilter) || x.Name.Contains(_disenchantFilter, StringComparison.InvariantCultureIgnoreCase))
            .Where(x => x.Value >= _minDisenchantValue)
            .Where(x => x.Cost <= _maxDisenchantCost);
        if (direction is ImGuiSortDirection.Ascending or ImGuiSortDirection.Descending)
        {
            var descending = direction == ImGuiSortDirection.Descending;
            rows = column switch
            {
                0 => descending ? rows.OrderByDescending(x => x.Name, StringComparer.CurrentCulture) : rows.OrderBy(x => x.Name, StringComparer.CurrentCulture),
                1 => descending ? rows.OrderByDescending(x => x.Cost) : rows.OrderBy(x => x.Cost),
                2 => descending ? rows.OrderByDescending(x => x.Value) : rows.OrderBy(x => x.Value),
                3 => descending ? rows.OrderByDescending(x => x.PerChaos) : rows.OrderBy(x => x.PerChaos),
                _ => rows,
            };
        }

        return rows.Select(x => new DisenchantRow(x.Name, x.Cost, x.Value, x.PerChaos, $"{x.Cost:0.##}", $"{x.Value:F0}", $"{x.PerChaos:F0}")).ToList();
    }

    private void DrawVillageUniqueWindow()
    {
        if (Settings.LeagueSpecificSettings.ShowVillageUniqueDisenchantValueWindow)
        {
            var show = true;
            PushWindowStyle();
            // the part after ### keeps the window's position when the language changes
            var expanded = ImGui.Begin($"{_labels.DisenchantWindow}###ninjaPriceDisenchant", ref show);
            try
            {
            if (expanded)
            {
                ImGui.SliderFloat("Minimum disenchant value", ref _minDisenchantValue, 0, 1000000);
                ImGui.SliderFloat("Maximum disenchant cost", ref _maxDisenchantCost, 0, 100000);
                ImGui.InputTextWithHint("##filter", "Filter", ref _disenchantFilter, 200);
                if (ImGui.BeginTable("Unique disenchant values", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.Sortable | ImGuiTableFlags.SizingFixedFit))
                {
                    // whatever fails inside (a game read, a price lookup), the table is closed before the window
                    try
                    {
                    ImGui.TableSetupColumn("Name (click to search on trade)");
                    ImGui.TableSetupColumn("Price");
                    ImGui.TableSetupColumn("Dust");
                    ImGui.TableSetupColumn("Dust/chaos", ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending);
                    ImGui.TableHeadersRow();
                    EnsureDisenchantPrices();

                    var sortSpecs = ImGui.TableGetSortSpecs();
                    var sorted = !sortSpecs.IsNull && sortSpecs.SpecsCount > 0;
                    var column = sorted ? (int)sortSpecs.Specs.ColumnIndex : -1;
                    var direction = sorted ? sortSpecs.Specs.SortDirection : ImGuiSortDirection.None;
                    var data = DisenchantData;

                    // the rows are built, filtered, sorted and formatted only when one of their inputs changes,
                    // not every frame for every unique the game knows
                    var rowsKey = (data, _disenchantUniquePrices, _disenchantFilter, _minDisenchantValue, _maxDisenchantCost, column, direction);
                    if (_disenchantRowsKey != rowsKey)
                    {
                        _disenchantRowsKey = rowsKey;
                        _disenchantRows = BuildDisenchantRows(data, column, direction);
                    }

                    foreach (var item in _disenchantRows)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        if (item.Value == -1)
                        {
                            ImGui.TextUnformatted(item.Name);
                        }
                        else if (ImGui.Selectable(item.Name))
                        {
                            var query = $$$"""{"query":{"status":{"option":"online"},"term":"{{{item.Name}}}","stats":[{"type":"and","filters":[]}]},"sort":{"price":"asc"}}""";
                            // inside an open table: a browser that cannot be started must not skip EndTable
                            StartProcess(new ProcessStartInfo(
                                $"https://www.pathofexile.com/trade/search/{Uri.EscapeDataString(Settings.DataSourceSettings.EffectiveLeague ?? "")}?q={WebUtility.UrlEncode(query)}")
                            {
                                UseShellExecute = true
                            });
                        }

                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted(item.CostText);
                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted(item.ValueText);
                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted(item.PerChaosText);
                    }
                    }
                    finally
                    {
                        ImGui.EndTable();
                    }
                }
            }

            }
            finally
            {
                // End belongs to every Begin, also when the window is collapsed or drawing failed
                ImGui.End();
                PopWindowStyle();
            }

            Settings.LeagueSpecificSettings.ShowVillageUniqueDisenchantValueWindow.Value = show;
        }
    }

    private static readonly Regex SanctumOfferParse = new(
        @"\b(?:Receive|Получ(?:ить|ите|ишь|ение|аете))\s+(?<count>[0-9]+)\s*[xх×]\s*(?<reward>[^\r\n]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private void ShowSanctumOfferPrices()
    {
        if (!StripsAllowed || !Settings.LeagueSpecificSettings.ShowSanctumRewardPrices ||
            GameController.IngameState.IngameUi.SanctumRewardWindow is not { IsVisible: true } window)
        {
            _windowItemCache.Remove("sanctum");
            return;
        }

        var offers = CachedItems("sanctum", new WindowView(window.Address), () =>
        {
            var priced = new List<CustomItem>();
            foreach (var offer in window.RewardElements ?? [])
            {
                if (offer is not { IsVisible: true, ChildCount: >= 2 }) continue;
                var icon = offer.GetChildFromIndices(0, 0);
                if (icon is not { Address: not 0 }) continue;

                var entity = ReadOrDefault(() => VaultItemEntity(icon.Entity));
                if (entity is { IsValid: true } && entity.Path?.StartsWith("Metadata/Items/", StringComparison.Ordinal) == true)
                {
                    var item = Priced(new CustomItem(entity, icon));
                    if (item.PriceData.MinChaosValue > 0)
                    {
                        priced.Add(item);
                        continue;
                    }
                }

                var label = offer.GetChildAtIndex(1);
                var text = label?.TextNoTags ?? label?.Text;
                if (string.IsNullOrWhiteSpace(text)) continue;
                var match = SanctumOfferParse.Match(text);
                if (!match.Success || !int.TryParse(match.Groups["count"].ValueSpan, out var stackSize) || stackSize <= 0 ||
                    SanctumCurrencyName(match.Groups["reward"].Value) is not { } name) continue;
                priced.Add(Priced(new CustomItem
                {
                    CurrencyInfo = { StackSize = stackSize },
                    BaseName = name,
                    ItemType = ItemTypes.Currency,
                    Element = icon,
                }));
            }

            return priced;
        });

        DrawWindowItemPrices(offers, layout: AboveItemLayout);
    }

    /// <summary>
    /// The item name of a currency written in the plural ("Divine Orbs", "Orbs of Alteration"). The plural is undone only as
    /// far as it gives a name poe.ninja knows, so a name that ends in "s" by itself ("Orb of Horizons") stays whole.
    /// </summary>
    private string SanctumCurrencyName(string text)
    {
        var known = CollectedData?.Currency.LinesByName;
        bool Known(string name) => name == "Chaos Orb" || known?.ContainsKey(name) == true;
        var candidate = text.Trim().TrimEnd('.', '!', ':');
        // Remove the timing suffix by looking for the longest currency name in the price data.
        while (candidate.Length > 0)
        {
            var english = ToEnglishName(candidate);
            if (Known(english)) return english;
            var singular = english.Replace("Orbs", "Orb", StringComparison.Ordinal);
            if (Known(singular)) return singular;
            if (singular.EndsWith('s') && Known(singular[..^1])) return singular[..^1];
            if (candidate is "Божественные сферы" or "Божественных сфер" or "Божественную сферу" &&
                Known("Divine Orb")) return "Divine Orb";

            var separator = candidate.IndexOf(' ');
            if (separator > 0)
            {
                var first = candidate[..separator];
                var stem = first.ToLowerInvariant() switch
                {
                    "сферы" or "сфер" or "сферу" => "Сфера",
                    "зеркала" or "зеркал" => "Зеркало",
                    "осколки" or "осколков" => "Осколок",
                    _ => null,
                };
                if (stem != null && ToEnglishName(stem + candidate[separator..]) is { } localized && Known(localized))
                    return localized;
            }

            var last = candidate.LastIndexOf(' ');
            if (last < 0) break;
            candidate = candidate[..last].TrimEnd(' ', ',', '.', ':');
        }

        return null;
    }

    private void ProcessAncestorFightRewards()
    {
        if (!StripsAllowed ||
            GameController.IngameState.IngameUi.AncestorFightSelectionWindow is not { IsVisible: true } window)
        {
            _windowItemCache.Remove("ancestor");
            return;
        }

        var containerBounds = window.TableContainer.GetClientRectCache;
        var rewards = CachedItems("ancestor", new WindowView(window.Address), () => (window.Options ?? [])
            .Where(x => x?.Reward != null && x.RewardElement is { IsVisible: true })
            .Select(x => Priced(new CustomItem(x.Reward, x.RewardElement)))
            .ToList());
        DrawWindowItemPrices(rewards, containerBounds, AboveItemLayout);
    }

    private void ProcessItemsOnGround()
    {
        // the sound and the drop alerts need the ground items too, even with every ground drawing off
        if (!Settings.GroundItemSettings.PriceItemsOnGround && !Settings.UniqueIdentificationSettings.ShowRealUniqueNameOnGround &&
            !Settings.GroundItemSettings.PriceHeistRewards && !Settings.GroundItemSettings.HighlightBestDrop &&
            !Settings.SoundNotificationSettings.Enabled && !Settings.DropAlertSettings.Enabled &&
            !(Settings.GroundItemSettings.PriceMemoryVaultRewards && InMemoryVault())) return;
        ImGui.Begin("##NinjaGroundPrices",
            ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav);
        try
        {
            DrawItemsOnGround();
        }
        finally
        {
            // every Begin needs its End, even when drawing failed half way
            ImGui.End();
        }
    }

    private (long At, RectangleF Left, RectangleF Right) _sidePanels;

    /// <summary>
    /// Where the open left and right panels of the game are (stash, inventory, character...), empty when closed. Each is a new
    /// element every time it is asked (its place a walk up its parents), so they are read ten times a second.
    /// </summary>
    private (RectangleF Left, RectangleF Right) SidePanelRects()
    {
        var now = Environment.TickCount64;
        if (now - _sidePanels.At >= 100)
        {
            var ui = GameController.IngameState.IngameUi;
            _sidePanels = (now,
                ReadOrDefault(() => ui.OpenLeftPanel is { Address: not 0 } left ? left.GetClientRectCache : RectangleF.Empty),
                ReadOrDefault(() => ui.OpenRightPanel is { Address: not 0 } right ? right.GetClientRectCache : RectangleF.Empty));
        }

        return (_sidePanels.Left, _sidePanels.Right);
    }

    private readonly GroundLabelSpace _groundLabelSpace = new();
    private readonly List<(ItemOnGround Entry, RectangleF Box)> _groundLabels = [];
    private readonly List<(ItemOnGround Entry, RectangleF Box)> _groundPrices = [];

    private void DrawItemsOnGround()
    {
        var drawList = ImGui.GetBackgroundDrawList();
        var tooltipRect = HoveredItemTooltipRect ?? default;
        var (leftPanelRect, rightPanelRect) = SidePanelRects();
        var groundItems = _groundItems.Value;
        _groundLabels.Clear();
        _groundPrices.Clear();
        if (groundItems.Count == 0) return;
        var ground = Settings.GroundItemSettings;
        var showFrom = Threshold(ground.ShowFrom);
        var highlightFrom = Threshold(ground.HighlightFrom);
        var now = Environment.TickCount64;
        var space = _groundLabelSpace;
        space.Reset(ImGui.GetIO().DisplaySize);
        space.Reserve(leftPanelRect);
        space.Reserve(rightPanelRect);
        space.Reserve(tooltipRect);
        ItemOnGround bestDrop = null;
        foreach (var entry in groundItems)
        {
            var (item, type, rect, world) = entry;
            if (type == GroundItemProcessingType.WorldItem && now - item.DropCheckedAt > 1000)
            {
                item.DropCheckedAt = now;
                OnDropSeen(item, world);
            }

            var box = rect ?? ReadOrDefault(() => item.Element?.GetClientRect()) ?? default;
            if (!IsDrawableRect(box)) continue;
            space.Reserve(box);
            if (tooltipRect.Intersects(box) || leftPanelRect.Intersects(box) || rightPanelRect.Intersects(box)) continue;

            var max = item.PriceData.MaxChaosValue;
            if (type == GroundItemProcessingType.WorldItem)
            {
                _groundLabels.Add((entry, box));
                if (ground.HighlightBestDrop && max >= highlightFrom && (bestDrop == null || max > bestDrop.Item.PriceData.MaxChaosValue))
                    bestDrop = entry;
            }

            var show = type switch
            {
                GroundItemProcessingType.WorldItem => ground.PriceItemsOnGround && max >= showFrom &&
                    (!ground.OnlyPriceUniquesOnGround || item.Rarity == ItemRarity.Unique),
                GroundItemProcessingType.HeistReward => ground.PriceHeistRewards.Value,
                GroundItemProcessingType.MemoryVaultReward => ground.PriceMemoryVaultRewards.Value,
                _ => false,
            };
            if (show && max > 0) _groundPrices.Add((entry, box));
        }

        _groundPrices.Sort(static (a, b) =>
        {
            var byPrice = b.Entry.Item.PriceData.MaxChaosValue.CompareTo(a.Entry.Item.PriceData.MaxChaosValue);
            return byPrice != 0 ? byPrice : (a.Entry.Item.Element?.Address ?? 0).CompareTo(b.Entry.Item.Element?.Address ?? 0);
        });
        var bestPlaque = RectangleF.Empty;
        foreach (var (entry, box) in _groundPrices)
        {
            var item = entry.Item;
            var plaque = DrawGroundPrice(box, item.PriceData.MinChaosValue, item.PriceData.MaxChaosValue, !IsDivineOrb(item), space);
            if (ReferenceEquals(entry, bestDrop)) bestPlaque = plaque;
        }

        foreach (var (entry, box) in _groundLabels)
        {
            var item = entry.Item;
            if (ReferenceEquals(entry, bestDrop))
                DrawBestDropHighlight(bestPlaque.Width > 0 ? RectangleF.Union(box, bestPlaque) : box, GetPriceTier(item.PriceData.MaxChaosValue));
            if (Settings.UniqueIdentificationSettings.ShowRealUniqueNameOnGround && !item.IsIdentified && item.Rarity == ItemRarity.Unique)
                DrawGroundUniqueName(drawList, item, box);
        }
    }

    private void DrawGroundUniqueName(ImDrawListPtr drawList, CustomItem item, RectangleF box)
    {
        var settings = Settings.UniqueIdentificationSettings;
        if (box.Width <= 6 || box.Height <= 4) return;
        var isValuable = item.PriceData.MaxChaosValue >= Settings.VisualPriceSettings.ValuableColorThreshold.Value;
        var labelSize = settings.UniqueLabelSize.Value;
        float GetRatio(string text)
        {
            var textSize = ImGui.CalcTextSize(text);
            var width = MathF.Min(box.Width - 6, box.Width * labelSize);
            return MathF.Min(width / MathF.Max(textSize.X, 1), (box.Height - 4) / MathF.Max(textSize.Y, 1));
        }

        var layout = item.GroundNameLayout;
        if (item.UniqueNameCandidates.Count > 0)
        {
            if (settings.OnlyShowRealUniqueNameForValuableUniques && !isValuable) return;
            if (layout.Text == null || layout.Width != box.Width || layout.Height != box.Height || layout.Size != labelSize)
            {
                var shownNames = item.UniqueNameCandidates.Select(ToLocalName).ToList();
                var (text, ratio) = Enumerable.Range(1, shownNames.Count)
                    .Select(perLine => string.Join('\n', shownNames.Chunk(perLine).Select(line => string.Join(" / ", line))))
                    .Select(text => (text, ratio: GetRatio(text)))
                    .MaxBy(x => x.ratio);
                layout = item.GroundNameLayout = (box.Width, box.Height, labelSize, text, ratio);
            }
        }
        else
        {
            if (!settings.ShowWarningTextForUnknownUniques) return;
            const string unknown = "???";
            layout = (box.Width, box.Height, labelSize, unknown, GetRatio(unknown));
        }

        if (layout.Ratio <= 0) return;
        var textColor = isValuable ? settings.ValuableUniqueItemNameTextColor.Value : settings.UniqueItemNameTextColor.Value;
        var background = isValuable ? settings.ValuableUniqueItemNameBackgroundColor.Value : settings.UniqueItemNameBackgroundColor.Value;
        var min = Snap(box.Left + 1, box.Top + 1);
        var max = Snap(box.Right - 1, box.Bottom - 1);
        var textPosition = box.Center.ToVector2Num() - ImGui.CalcTextSize(layout.Text) * (layout.Ratio / 2);
        drawList.AddRectFilled(min, max, background.ToImgui());
        drawList.AddRect(min, max, Alpha(textColor, 0.6f).ToImgui());
        MenuTheme.AddText(drawList, ImGui.GetFontSize() * layout.Ratio, textPosition, textColor.ToImgui(), layout.Text);
    }

    private const string HaggleCostCaption = "Cost:";
    private const string StackCostCaption = "Cost Per Unit:";

    /// <summary>
    /// Artifact costs read from item tooltips, by the item's cell and the item in it (a reroll puts a new item into the same
    /// cell). A cost that was not found is kept too, for a moment, so a grid of items without one is not searched every frame.
    /// Cleared when the vendor window closes.
    /// </summary>
    private readonly Dictionary<(long Cell, long Item), (double Amount, string Name, long At)> _artifactCostCache = new();

    private const int ArtifactCostRetryMs = 500;

    /// <summary>
    /// The artifact cost of an item at an Expedition vendor: "Cost:" on a Tujen item, "Cost Per Unit:" on an artifact stack at Dannig.
    /// Finding it walks the tooltip, so the answer is kept.
    /// </summary>
    private bool TryGetArtifactPrice(CustomItem item, out double amount, out string artifactName)
    {
        amount = 0;
        artifactName = null;
        if (item?.Element == null)
            return false;

        var key = (item.Element.Address, item.Entity?.Address ?? 0);
        var now = Environment.TickCount64;
        if (_artifactCostCache.TryGetValue(key, out var known) && (known.Name != null || now - known.At < ArtifactCostRetryMs))
        {
            (amount, artifactName, _) = known;
            return artifactName != null;
        }

        if (_artifactCostCache.Count > 500) _artifactCostCache.Clear();
        var found = ReadArtifactPrice(item, out amount, out artifactName);
        _artifactCostCache[key] = found ? (amount, artifactName, now) : (0, null, now);
        return found;
    }

    private static bool ReadArtifactPrice(CustomItem item, out double amount, out string artifactName)
    {
        amount = 0;
        artifactName = null;

        Element FindCostCaption(Element element, int maxDepth)
        {
            if (element == null || !element.IsValid)
                return null;

            var text = element.Text?.Trim();
            if (text == HaggleCostCaption || text == StackCostCaption)
                return element;

            if (maxDepth <= 0)
                return null;

            foreach (var child in element.Children)
            {
                if (FindCostCaption(child, maxDepth - 1) is { } found) return found;
            }

            return null;
        }

        var costElement = FindCostCaption(ItemTooltip(item.Element), 15);
        if (costElement?.Parent == null ||
            costElement.Parent.ChildCount < 2 ||
            costElement.Parent.GetChildAtIndex(1) is not { ChildCount: >= 3 })
            return false;
        var amountText = costElement.Parent.GetChildFromIndices(1, 0)?.Text?.Trim();
        var name = costElement.Parent.GetChildFromIndices(1, 2)?.Text?.Trim();
        if (string.IsNullOrEmpty(amountText) || string.IsNullOrEmpty(name))
            return false;

        if (costElement.Text.Trim() == HaggleCostCaption)
        {
            // Tujen haggling: a whole number such as "1.234x" or "1,234x"; whatever groups the thousands is dropped
            var digits = new string(amountText.Where(char.IsAsciiDigit).ToArray());
            if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var amountInt))
                return false;
            amount = amountInt;
        }
        else // artifact stacks at Dannig
        {
            if (!double.TryParse(amountText, NumberStyles.Float, CultureInfo.InvariantCulture, out var costPerUnit))
                return false;
            amount = item.CurrencyInfo.StackSize * costPerUnit;
        }

        if (amount <= 0) return false;
        artifactName = name;
        return true;
    }
}

/// <param name="WorldEntity">The entity lying on the ground (not the item inside it): it disappears when the item is picked up</param>
internal record ItemOnGround(CustomItem Item, GroundItemProcessingType Type, RectangleF? ClientRect, ExileCore.PoEMemory.MemoryObjects.Entity WorldEntity);

internal enum GroundItemProcessingType
{
    WorldItem,
    HeistReward,
    MemoryVaultReward,
}
