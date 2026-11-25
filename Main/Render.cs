using ExileCore.PoEMemory;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.Elements;
using ExileCore.PoEMemory.Elements.InventoryElements;
using ExileCore.PoEMemory.FilesInMemory;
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
    private (Element Window, string Title, string Key)? _leagueWindowForFrame;
    private double StashTabValue;
    private double InventoryTabValue;
    private List<CustomItem> FormattedItemList = [];
    private List<CustomItem> FormattedInventoryItemList = [];
    private List<CustomItem> ItemsToDrawList = [];
    private List<CustomItem> InventoryItemsToDrawList = [];
    private StashElement StashPanel;
    private InventoryElement InventoryPanel;
    private Element HagglePanel;

    /// <summary>Whether the stash and the inventory are open, read once a frame (each read walks the parents of the window).</summary>
    private bool _stashPanelOpen, _inventoryOpen;

    /// <summary>The type of the open stash tab, read once a frame; null while the stash is closed.</summary>
    private InventoryType? _stashTabType;

    private CustomItem HoveredItem;
    private RectangleF? HoveredItemTooltipRect;

    private readonly CachedValue<List<ItemOnGround>> _slowGroundItems;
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
        foreach (var description in GameController.IngameState.IngameUi.ItemsOnGroundLabelElement.VisibleGroundItemLabels)
        {
            if (description?.Entity is not { } labelEntity) continue;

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
                    if (!labelEntity.TryGetComponent<WorldItem>(out var worldItem) || worldItem.ItemEntity is not { IsValid: true } groundItemEntity)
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
        result.AddRange(_slowGroundItems.Value);
        // played sounds are kept for the whole area (keyed by the ground entity, see OnDropSeen),
        // so a drop that leaves the screen and comes back does not sound again
        return result;
    }

    /// <summary>Whether this area is a Heist (its world area id starts with Heist); null until asked in the area.</summary>
    private bool? _heistArea;

    private bool InHeistArea() =>
        _heistArea ??= ReadOrDefault(() => GameController.Area.CurrentArea?.Area?.Id) is not { Length: > 0 } id ||
                       id.Contains("Heist", StringComparison.OrdinalIgnoreCase);

    private List<ItemOnGround> GetItemsOnGroundSlow()
    {
        var result = new List<ItemOnGround>();
        if (CollectedData == null) return result;
        var settings = Settings.GroundItemSettings;
        var vault = settings.PriceMemoryVaultRewards && InMemoryVault();
        if (!vault && (!settings.PriceHeistRewards || !InHeistArea())) return result;
        var type = vault ? GroundItemProcessingType.MemoryVaultReward : GroundItemProcessingType.HeistReward;

        foreach (var labelOnGround in GameController.IngameState.IngameUi.ItemsOnGroundLabelsVisible)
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
        _leagueWindowForFrame = null;
        if (_inspectedItem != null)
        {
            GameController.InspectObject(_inspectedItem, "i16xaNe.Ninja hovered item");
        }

        var ui = GameController.Game.IngameState.IngameUi;
        // the own stash, the guild stash, or the merchant's tabs (a StashElement too)
        StashPanel = ReadOrDefault(() => ui.StashElement);
        _stashPanelOpen = ReadOrDefault(() => StashPanel is { IsVisible: true });
        if (!_stashPanelOpen)
        {
            StashPanel = ReadOrDefault<StashElement>(() => ui.GuildStashElement is { IsVisible: true, IsValid: true } guild ? guild : null)
                         ?? ReadOrDefault(() => ui.OfflineMerchantPanel is { IsVisible: true, IsValid: true, VisibleStash: not null } merchant ? merchant : null);
            _stashPanelOpen = StashPanel != null;
        }
        InventoryPanel = ui.InventoryPanel;
        HagglePanel = ui.HaggleWindow;

        // read once a frame here, outside the guarded parts: a part that failed and is skipped for a moment must not leave
        // them saying "open" with the window closed (the kept strips would be drawn over the world)
        _inventoryOpen = ReadOrDefault(() => InventoryPanel is { IsVisible: true });
        _haggleOpen = ReadOrDefault(() => HagglePanel is { IsVisible: true });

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
    private (List<CustomItem> Source, (long, int) Tab, bool Open) _itemsToDrawKey;

    /// <summary>
    /// The tab the stash showed last frame: its element, and the tab open inside it when it is a folder (the folder keeps
    /// its element while another of its tabs is opened). Another one, even of the same type, is read at once.
    /// </summary>
    private (long Element, int Nested) _shownStashTab;

    /// <summary>The cell rectangles of tabs that can be scrolled or zoomed are read every frame; every other grid keeps still.</summary>
    private bool _liveCellRects;

    /// <summary>Where the open tab is on screen, read with its items.</summary>
    private RectangleF _visibleTabRect;

    /// <summary>The items of the open stash tab, or of the open league or vendor window, priced; and what of them is on screen.</summary>
    private void GatherStashItems()
    {
        var stashOpen = _stashPanelOpen;
        var visibleStash = stashOpen ? StashPanel.VisibleStash : null;
        var leagueWindow = stashOpen ? null : GetOpenLeagueWindow();
        var tab = (visibleStash?.Address ?? leagueWindow?.Window.Address ?? 0,
            visibleStash != null ? ReadOrDefault(() => visibleStash.NestedVisibleInventoryIndex) ?? -1 : -1);
        // the type of a tab does not change while it is open: read when another tab is opened, not every frame; read again
        // while it could not be read (a tab half built), so a bad first read does not stay until the next tab
        var tabType = _stashTabType = tab == _shownStashTab && _stashTabType is not (null or InventoryType.InvalidInventory)
            ? _stashTabType
            : visibleStash != null ? ReadOrDefault(() => (InventoryType?)visibleStash.InvType) : null;
        var specialTab = IsSpecialStashTab(tabType);

        // another tab, a tab inside a folder, or a sub tab switched inside this one (fragments, maps: the first shown cell
        // hides): the items are read in this very frame, so the strips of the old tab are not drawn over the new one
        var prices = PriceSource;
        var force = _forceItemRefresh || _stashPrices != prices;
        _forceItemRefresh = false;
        var first = FirstPricedShown();
        if (tab != _shownStashTab)
        {
            _shownStashTab = tab;
            force = true;
            // the old strips go at once, even if reading the new tab fails this frame
            FormattedItemList = [];
            ItemsToDrawList = [];
            StashTabValue = 0;
            _visibleTabRect = default;
            _itemsToDrawKey = default;
            first = null;
        }
        else if (!specialTab && first is { Element: { } cell } && _viewCheckTimer.ElapsedMilliseconds >= 50)
        {
            // one cell is looked at twenty times a second, on a clock of its own (an item refresh period below that must not
            // stop it): hidden (another sub tab), or moved (a grid that scrolls) means the view changed
            _viewCheckTimer.Restart();
            if (!ReadOrDefault(() => cell.IsVisible))
            {
                force = true;
            }
            else if (!_liveCellRects && first.CellRect.Width > 0)
            {
                var live = ReadOrDefault(() => cell.GetClientRect());
                force |= live.Width > 0 && (Math.Abs(live.X - first.CellRect.X) > 1 || Math.Abs(live.Y - first.CellRect.Y) > 1);
            }
        }

        // the item list feeds the tab total, the price strips and the league window totals, any one keeps it alive
        var fullPass = false;
        if ((force || ItemRefreshDue(_stashUpdateTimer)) &&
            (Settings.StashValueSettings.Show || Settings.PriceOverlaySettings.Show || Settings.LeagueSpecificSettings.ShowWindowTotals))
        {
            // nothing priced in view while priced items of the tab are hidden (an empty sub tab or map tier): there is no
            // cell to watch, so every refresh asks them all whether they show; a switch to their sub tab is seen no other way
            fullPass = force || stashOpen && first == null && HasHiddenPriced();
            _stashUpdateTimer.Restart();
            _visibleTabRect = visibleStash != null ? ReadOrDefault(() => visibleStash.GetClientRectCache) : default;
            // a league or vendor window is read only with no stash tab open: an empty tab is just empty
            var cells = tabType != null ? GetVisibleStashItems() : LeagueWindowItems(leagueWindow);
            FormattedItemList = FormatItems(cells);
            GetValue(FormattedItemList);
            _stashPrices = prices;
            LogStashTabOnce(visibleStash, tab, cells.Count);
        }

        _leagueWindowForFrame = leagueWindow;
        // which cells are shown is asked of the game (a walk up the parents of every cell): once per refresh of the items,
        // not every frame, which in a full tab was thousands of reads a frame. Their rectangles are kept the same way
        var key = (FormattedItemList, tab, stashOpen);
        if (_itemsToDrawKey == key) return;
        var sameView = _itemsToDrawKey.Tab == tab && _itemsToDrawKey.Open == stashOpen;
        _itemsToDrawKey = key;
        _liveCellRects = tabType == InventoryType.DivinationStash;
        // an item that was looked at in the last pass keeps its answer: the view did not change (a change of the view forces a
        // full pass), so only items new in their cell are asked. Tabs whose cells move or do not tell their visibility are
        // always asked in full
        var incremental = sameView && !fullPass && !_liveCellRects && !specialTab;
        ItemsToDrawList = PickShown(FormattedItemList, incremental, _stashPass, specialTab, out StashTabValue, out _stashPass);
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
        bool specialTab, out double total, out (HashSet<CustomItem> Seen, HashSet<CustomItem> Shown) pass)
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
                // Disregard non visible items as that usually means they aren't part of what we want to look at.
                // Cells of some special tabs (Blight) do not report themselves visible: there the cell lying inside the open
                // stash counts. An item without a type is not drawn, it is kept for the panels as before
                visible = item.ItemType == ItemTypes.None || ReadOrDefault(() => item.Element.IsVisible) || specialTab && LiesInsideStash(item.Element);
                if (visible) item.CellRect = ReadOrDefault(() => item.Element.GetClientRect());
            }

            if (!visible) continue;
            pass.Shown.Add(item);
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

    /// <summary>Set when a league or vendor window opens: its items are read in the next frame, not at the next refresh.</summary>
    private bool _forceItemRefresh;

    /// <summary>The item cells of the open league or vendor window; the same window the summary panel is drawn for.</summary>
    private List<NormalInventoryItem> LeagueWindowItems((Element Window, string Title, string Key)? leagueWindow)
    {
        if (leagueWindow is not { } open) return [];
        var (window, _, key) = open;

        var ui = GameController.Game.IngameState.IngameUi;
        IEnumerable<NormalInventoryItem> cells = key switch
        {
            "trapped" => ui.TrappedStashWindow.Items,
            "ritual" => ui.RitualWindow.Items,
            "kingsmarch" => ui.VillageRewardWindow.TabContainer?.VisibleStash?.VisibleInventoryItems,
            "mercenary" => ui.MercenaryEncounterWindow.Inventories?.Where(x => x?.VisibleInventoryItems != null).SelectMany(x => x.VisibleInventoryItems),
            "vendor" => (window as PurchaseWindow)?.TabContainer?.VisibleStash is { IsVisible: true } stash ? stash.VisibleInventoryItems : null,
            _ => null,
        };
        return cells?.ToList() ?? [];
    }

    /// <summary>The inventory item list the shown items were picked from.</summary>
    private List<CustomItem> _inventoryDrawSource;

    private void GatherInventoryItems()
    {
        if (!_inventoryOpen || !Settings.InventoryValueSettings.Show)
        {
            InventoryTabValue = 0;
            if (InventoryItemsToDrawList.Count > 0) InventoryItemsToDrawList = [];
            if (!Settings.InventoryValueSettings.Show) FormattedInventoryItemList = [];
            _inventoryDrawSource = null;
            _inventoryPass = ([], []);
            return;
        }

        var prices = PriceSource;
        if (_inventoryPrices != prices || ItemRefreshDue(_inventoryUpdateTimer))
        {
            _inventoryUpdateTimer.Restart();
            var cells = InventoryPanel[InventoryIndex.PlayerInventory]?.VisibleInventoryItems;
            FormattedInventoryItemList = cells == null ? [] : FormatItems(cells);
            GetValue(FormattedInventoryItemList);
            _inventoryPrices = prices;
        }

        // what is shown is picked once per refresh, not every frame; the inventory grid does not hide parts of itself while
        // it is open, so only items new in their cell are asked where they are. One shown cell tells whether the grid moved
        // (the game window resized, the interface scaled): then every cell is asked again
        if (ReferenceEquals(_inventoryDrawSource, FormattedInventoryItemList)) return;
        var moved = false;
        if (InventoryItemsToDrawList.Find(x => x.CellRect.Width > 0) is { Element: { } cell } sample)
        {
            var live = ReadOrDefault(() => cell.GetClientRect());
            moved = live.Width > 0 && (Math.Abs(live.X - sample.CellRect.X) > 1 || Math.Abs(live.Y - sample.CellRect.Y) > 1 ||
                                       Math.Abs(live.Width - sample.CellRect.Width) > 1);
        }

        var incremental = _inventoryDrawSource != null && !moved;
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
        Guarded("currency exchange", ProcessExchangeCurrencyPicker);
        Guarded("ancestor rewards", ProcessAncestorFightRewards);
        Guarded("stash and league windows", DrawStashAndLeagueWindows);
    }

    private void DrawStashAndLeagueWindows()
    {
        StashPriceOverlayLayout layout;
        RectangleF? area = null;
        var quad = false;
        if (_stashPanelOpen)
        {
            VisibleStashValue();
            layout = Settings.StashValueSettings.GetPriceOverlayLayout(_stashTabType);
            if (!layout.Enabled) return;
            area = VisibleTabArea();
            quad = _stashTabType == InventoryType.QuadStash;
        }
        else if (_leagueWindowForFrame is { } leagueWindow)
        {
            var (window, title, key) = leagueWindow;
            // the summary panel does not depend on the strips being on
            DrawLeagueWindowPanel(window, title, key, ItemsToDrawList);
            // Ritual's tribute cost belongs to the game UI. Put the market price on the opposite edge of the reward.
            layout = key == "ritual" ? TopInsideLayout : BottomInsideLayout;
        }
        else
        {
            return;
        }

        if (!StripsAllowed) return;
        var keptRects = !_liveCellRects;
        foreach (var customItem in ItemsToDrawList)
        {
            if (customItem.ItemType != ItemTypes.None) PriceBoxOverItem(customItem, area, layout, keptRects, quad);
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
        if (rect.Width <= 0 || rect.Height <= 0) return null;
        var room = StripHeight + 4;
        return new RectangleF(rect.X - 2, rect.Y - room, rect.Width + 4, rect.Height + room * 2);
    }

    /// <summary>Price strips are on, and not hidden by a hovered item.</summary>
    private bool StripsAllowed =>
        Settings.PriceOverlaySettings.Show && !(Settings.PriceOverlaySettings.DoNotDrawWhileAnItemIsHovered && HoveredItem != null);

    private float StripHeight => PriceStripHeight(ImGui.GetTextLineHeight());

    private (List<CustomItem> Shown, int Count) _stashTopKey;
    private List<CustomItem> _stashTop = [];

    private readonly Dictionary<string, (long At, long Used, (CollectiveApiData Data, bool[] Rules) Source, List<CustomItem> Items)> _windowItemCache = new();

    /// <summary>
    /// The priced items of a window that is drawn every frame (trade, Expedition, reward choices). Reading an item from the game
    /// and pricing it is not cheap, so a window is read again only as often as the stash: every item update period. The cell
    /// of each item is read with it (the windows keep still), so drawing costs no read of the game. A window not drawn for a
    /// moment was closed: opened again (a new trade, the next floor) it is read at once, never shown with the last items.
    /// </summary>
    private List<CustomItem> CachedItems(string key, Func<List<CustomItem>> build)
    {
        var now = Environment.TickCount64;
        var source = PriceSource;
        if (_windowItemCache.TryGetValue(key, out var hit) && hit.Source == source && now - hit.Used < 100 &&
            now - hit.At < Settings.DataSourceSettings.ItemUpdatePeriodMs.Value)
        {
            _windowItemCache[key] = hit with { Used = now };
            return hit.Items;
        }

        var items = build() ?? [];
        foreach (var item in items)
        {
            if (item?.Element != null) item.CellRect = ReadOrDefault(() => item.Element.GetClientRect());
        }

        _windowItemCache[key] = (now, now, source, items);
        return items;
    }

    private List<CustomItem> CachedPricedItems(string key, Func<IEnumerable<NormalInventoryItem>> read, bool basePrices = false) =>
        CachedItems(key, () =>
        {
            var items = FormatItems(read() ?? []);
            foreach (var item in items)
            {
                if (basePrices) GetValueHaggle(item);
                else GetValue(item);
            }

            return items;
        });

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
        if (!Settings.InventoryValueSettings.Show || !Settings.InventoryValueSettings.ShowItemPrices || !StripsAllowed || !_inventoryOpen) return;

        foreach (var customItem in InventoryItemsToDrawList)
        {
            if (customItem.ItemType == ItemTypes.None) continue;
            PriceBoxOverItem(customItem, null, BottomInsideLayout, keptRect: true);
        }
    }

    /// <summary>The priced options of the currency exchange picker on screen, read ten times a second, not every frame.</summary>
    private (long Picker, long At, List<(RectangleF Rect, double Price, bool AllowDivines, int Owned)> Chips) _pickerChips;

    public void ProcessExchangeCurrencyPicker()
    {
        if (GameController.IngameState.IngameUi.CurrencyExchangePanel?.CurrencyPicker is not { IsValid: true, IsVisible: true } picker)
        {
            _pickerChips = default;
            return;
        }

        // every option is a few reads and its place a walk up its parents: the list is read again ten times a second
        // (scrolling shows within that), and drawn from what was read every frame
        var now = Environment.TickCount64;
        if (_pickerChips.Chips == null || _pickerChips.Picker != picker.Address || now - _pickerChips.At > 100)
        {
            var chips = new List<(RectangleF, double, bool, int)>();
            var pickerRect = picker.OptionContainer.GetClientRectCache;
            var anyIntersect = false;
            foreach (var currencyOption in picker.Options)
            {
                var optionRect = currencyOption.GetClientRectCache;
                if (pickerRect.Contains(optionRect.TopLeft))
                {
                    anyIntersect = true;
                    if (currencyOption.ItemType is not { } itemType) continue;
                    var (typePrice, divineOrb) = TypePrice(itemType);
                    if (typePrice > 0) chips.Add((optionRect, typePrice, !divineOrb, currencyOption.Owned is > 0 and var owned ? owned : 0));
                }
                else if (anyIntersect)
                {
                    break;
                }
            }

            _pickerChips = (picker.Address, now, chips);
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
            .Where(x => x.PriceData.MinChaosValue != 0)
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

    /// <param name="keptRect">
    /// The item lies in a grid that keeps still (stash tab, inventory, league window): the cell rectangle read when the
    /// shown items were picked is used instead of asking the game again for every strip every frame
    /// </param>
    private void PriceBoxOverItem(CustomItem item, RectangleF? containerBox, StashPriceOverlayLayout layout = null, bool keptRect = false, bool quad = false)
    {
        var itemValue = item.PriceData.MinChaosValue;
        if (!double.IsFinite(itemValue) || itemValue <= 0) return;

        if (Settings.PriceOverlaySettings.ShowAboveMinValueOnly && Settings.PriceOverlaySettings.MinValueForDisplay >= itemValue) return;
        if (item.Element == null) return;

        layout ??= AboveItemLayout;

        var box = keptRect && item.CellRect.Width > 0 ? item.CellRect : item.Element.GetClientRect();
        // on whole pixels: the game scales its interface, and a strip or frame on a fraction of a pixel has blurred edges
        box = new RectangleF(MathF.Round(box.X), MathF.Round(box.Y), MathF.Round(box.Width), MathF.Round(box.Height));
        const float gap = 2f;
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

        var h = layout.Edge == PriceOverlayEdge.Outside ? stripHeight : MathF.Min(stripHeight, box.Height - gap * 2);
        var barTopY = (layout.Vertical, layout.Edge) switch
        {
            (PriceOverlayVertical.Top, PriceOverlayEdge.Outside) => box.Top - gap - h,
            (PriceOverlayVertical.Top, PriceOverlayEdge.Inside) => box.Top + gap,
            (PriceOverlayVertical.Bottom, PriceOverlayEdge.Outside) => box.Bottom + gap,
            // a layout of a hand edited config that is no known one: inside at the bottom, instead of an exception for every
            // strip of every frame that took all the strips down
            _ => box.Bottom - gap - h,
        };

        var drawBox = new RectangleF(box.X, barTopY, width, h);

        (containerBox ?? default).Contains(ref drawBox, out var contains);
        if (containerBox != null && !contains || drawBox.Intersects(HoveredItemTooltipRect ?? default)) return;

        // the colour tier always follows the whole stack, the printed number may be the unit value
        var tierValue = item.PriceData.MinChaosValue;
        Color? textColor = null;
        if (Settings.PriceOverlaySettings.ShowUnitValue && item.CurrencyInfo.StackSize > 0)
        {
            itemValue /= item.CurrencyInfo.StackSize;
            if (itemValue < Settings.PriceOverlaySettings.UnitValueHintThreshold) textColor = Color.Red;
        }

        DrawPriceStrip(box, drawBox, layout, tierValue, itemValue, textColor, !IsDivineOrb(item), quad);
    }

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

        var box = item.CellRect.Width > 0 ? item.CellRect : item.Element.GetClientRectCache;
        var drawBox = new RectangleF(box.X, box.Y + 2, box.Width, MathF.Min(StripHeight, box.Height - 4));
        // like everywhere else, the game's tooltip of a hovered item is not covered
        if (drawBox.Intersects(HoveredItemTooltipRect ?? default)) return;
        var bestBasePrice = item.PriceData.ItemBasePrices.Max();
        DrawPriceStrip(box, drawBox, TopInsideLayout, bestBasePrice, bestBasePrice);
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
            _haggleVendor = default;
            return;
        }

        if (!Settings.LeagueSpecificSettings.ShowExpeditionVendorOverlay) return;

        // the kind of vendor is read from the title of the window (English clients only)
        var now = Environment.TickCount64;
        if (_haggleVendor.Panel != HagglePanel.Address || now - _haggleVendor.At > 500)
        {
            _haggleVendor = (HagglePanel.Address, now, HagglePanel.GetChildFromIndices(6, 2, 0)?.Text);
        }

        var vendor = _haggleVendor.Vendor;

        IEnumerable<NormalInventoryItem> ReadItems() =>
            HagglePanel.GetChildFromIndices(8, 1, 0, 0)?.GetChildrenAs<NormalInventoryItem>().Skip(1).ToList();

        if (vendor == "Gamble")
        {
            foreach (var customItem in CachedPricedItems("expedition:gamble", ReadItems, basePrices: true))
            {
                PriceBoxOverItemHaggle(customItem);
            }
        }
        else if (vendor == "Haggle")
        {
            var tooltipRect = HoveredItemTooltipRect ?? default;
            foreach (var customItem in CachedPricedItems("expedition:haggle", ReadItems))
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
        if (!Settings.TradeWindowSettings.Show) return;

        // trading with a player, or selling to a vendor; the offers are read only when the cached ones are due
        var ui = GameController.IngameState.IngameUi;
        Element dialog;
        Func<IEnumerable<NormalInventoryItem>> yours, theirs;
        if (ui.TradeWindow is { IsVisible: true } trade)
        {
            (dialog, yours, theirs) = (trade.SellDialog, () => trade.YourOffer, () => trade.OtherOffer);
        }
        else if (ui.SellWindow is { IsVisible: true } sell)
        {
            (dialog, yours, theirs) = (sell.SellDialog, () => sell.YourOfferItems, () => sell.OtherOfferItems);
        }
        else
        {
            return;
        }

        if (dialog == null) return;
        var yourItems = CachedPricedItems("trade:yours", yours);
        var theirItems = CachedPricedItems("trade:theirs", theirs);
        if (yourItems.Count + theirItems.Count == 0) return;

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
        if ((!Settings.PriceOverlaySettings.DoNotDrawWhileAnItemIsHovered || HoveredItem == null) &&
            GameController.IngameState.IngameUi.LabyrinthDivineFontPanel is { IsVisible: true, GemElements: { Count: > 0 } options })
        {
            var rewards = CachedItems("divine font", () => options
                .Where(x => x is { IsVisible: true, ChildCount: > 0 } && x[0]?.Entity != null)
                .Select(x => Priced(new CustomItem(x[0].Entity, x)))
                .ToList());
            foreach (var reward in rewards)
            {
                PriceBoxOverItem(reward, null, keptRect: true);
            }
        }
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
        @"(Receive)\s((?'currencysize'(\d+))x(?'currencyname'.*))\s(right now|at the end of the next Floor|at the end of the Floor|on completing the Sanctum)$",
        RegexOptions.Compiled);

    private void ShowSanctumOfferPrices()
    {
        if (!Settings.LeagueSpecificSettings.ShowSanctumRewardPrices ||
            GameController.IngameState.IngameUi.SanctumRewardWindow is not
            {
                IsVisible: true,
                RewardElements: { Count: > 0 } rewardElements
            })
            return;

        // the offers are parsed and priced a few times a second, not every frame
        var offers = CachedItems("sanctum", () =>
        {
            var priced = new List<CustomItem>();
            foreach (var offer in rewardElements)
            {
                if (offer == null || offer.ChildCount < 2) continue;
                var offerText = offer.GetChildAtIndex(1)?.Text;
                if (offerText == null) continue;
                var match = SanctumOfferParse.Match(offerText);
                if (!match.Success || !int.TryParse(match.Groups["currencysize"].ValueSpan.Trim(), out var stackSize)) continue;
                var icon = offer.GetChildFromIndices(0, 0);
                if (icon == null) continue;

                priced.Add(Priced(new CustomItem
                {
                    CurrencyInfo = { StackSize = stackSize },
                    BaseName = SingularCurrencyName(match.Groups["currencyname"].Value.Trim()),
                    ItemType = ItemTypes.Currency,
                    Element = icon,
                }));
            }

            return priced;
        });

        foreach (var offer in offers)
        {
            PriceBoxOverItem(offer, null, keptRect: true);
        }
    }

    /// <summary>
    /// The item name of a currency written in the plural ("Divine Orbs", "Orbs of Alteration"). The plural is undone only as
    /// far as it gives a name poe.ninja knows, so a name that ends in "s" by itself ("Orb of Horizons") stays whole.
    /// </summary>
    private string SingularCurrencyName(string plural)
    {
        var known = CollectedData?.Currency.LinesByName;
        bool Known(string name) => name.StartsWith("Chaos ", StringComparison.Ordinal) || known?.ContainsKey(name) == true;

        var orbs = plural.Replace("Orbs", "Orb");
        foreach (var candidate in new[] { plural, orbs, plural.TrimEnd('s'), orbs.TrimEnd('s') })
        {
            if (Known(candidate)) return candidate;
        }

        return orbs.TrimEnd('s');
    }

    private void ProcessAncestorFightRewards()
    {
        if ((!Settings.PriceOverlaySettings.DoNotDrawWhileAnItemIsHovered || HoveredItem == null) &&
            GameController.IngameState.IngameUi.AncestorFightSelectionWindow is { IsVisible: true, Options: { Count: > 0 } options } window)
        {
            var containerBounds = window.TableContainer.GetClientRectCache;
            var rewards = CachedItems("ancestor", () => options
                .Where(x => x?.Reward != null && x.RewardElement != null)
                .Select(x => Priced(new CustomItem(x.Reward, x.RewardElement)))
                .ToList());
            foreach (var reward in rewards)
            {
                PriceBoxOverItem(reward, containerBounds, keptRect: true);
            }
        }
    }

    private void ProcessItemsOnGround()
    {
        // the sound and the drop alerts need the ground items too, even with every ground drawing off
        if (!Settings.GroundItemSettings.PriceItemsOnGround && !Settings.UniqueIdentificationSettings.ShowRealUniqueNameOnGround &&
            !Settings.GroundItemSettings.PriceHeistRewards && !Settings.GroundItemSettings.HighlightBestDrop &&
            !Settings.SoundNotificationSettings.Enabled && !Settings.DropAlertSettings.Enabled &&
            !(Settings.GroundItemSettings.PriceMemoryVaultRewards && InMemoryVault())) return;
        //this window allows us to change the size of the text we draw to the background list
        //yeah, it's weird
        ImGui.Begin("lmao",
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

    private void DrawItemsOnGround()
    {
        var drawList = ImGui.GetBackgroundDrawList();
        var tooltipRect = HoveredItemTooltipRect ?? default;
        var (leftPanelRect, rightPanelRect) = SidePanelRects();
        var groundItems = _groundItems.Value;
        var bestDrop = FindBestDrop(groundItems);
        // every label on the screen: a price plaque goes to the side where it covers the least of them
        var obstacles = Settings.GroundItemSettings.PriceItemsOnGround
            ? groundItems
                .Where(x => x.Type == GroundItemProcessingType.WorldItem)
                .Select(x => x.ClientRect ?? x.Item.Element?.GetClientRect() ?? RectangleF.Empty)
                .Where(x => x.Width > 0)
                .ToList()
            : null;
        foreach (var entry in groundItems)
        {
            var (item, processingType, clientRect, worldEntity) = entry;
            if (clientRect == null && item.Element == null) continue;
            var box = clientRect ?? item.Element.GetClientRect();
            switch (processingType)
            {
                case GroundItemProcessingType.WorldItem:
                {
                    // the same as when the drop appears in the game (EntityAdded): whichever sees it first plays the sound.
                    // Decided at once for a new label, then once a second (settings may change), not every frame
                    var seenNow = Environment.TickCount64;
                    if (seenNow - item.DropCheckedAt > 1000)
                    {
                        item.DropCheckedAt = seenNow;
                        OnDropSeen(item, worldEntity);
                    }

                    if (!tooltipRect.Intersects(box) && !leftPanelRect.Intersects(box) && !rightPanelRect.Intersects(box))
                    {
                        var isValuable = item.PriceData.MaxChaosValue >= Settings.VisualPriceSettings.ValuableColorThreshold.Value;

                        var plaque = RectangleF.Empty;
                        if (Settings.GroundItemSettings.PriceItemsOnGround &&
                            // an unidentified unique is judged by the best it can be, like the sound alert
                            item.PriceData.MaxChaosValue >= Threshold(Settings.GroundItemSettings.ShowFrom) &&
                            (!Settings.GroundItemSettings.OnlyPriceUniquesOnGround || item.Rarity == ItemRarity.Unique))
                        {
                            plaque = DrawGroundPrice(box, item.PriceData.MinChaosValue, item.PriceData.MaxChaosValue, !IsDivineOrb(item), obstacles);
                        }

                        if (ReferenceEquals(entry, bestDrop))
                        {
                            DrawBestDropHighlight(plaque.Width > 0 ? RectangleF.Union(box, plaque) : box, GetPriceTier(item.PriceData.MaxChaosValue));
                        }

                        if (Settings.UniqueIdentificationSettings.ShowRealUniqueNameOnGround && !item.IsIdentified && item.Rarity == ItemRarity.Unique)
                        {
                            float GetRatio(string text)
                            {
                                var textSize = Graphics.MeasureText(text);
                                return Math.Min(box.Width * Settings.UniqueIdentificationSettings.UniqueLabelSize / textSize.X, (box.Height - 2) / textSize.Y);
                            }

                            void DrawOnItemLabel(float scale, string text, Color backgroundColor, Color textColor)
                            {
                                var newTextSize = ImGui.CalcTextSize(text) * scale;
                                var textPosition = box.Center.ToVector2Num() - newTextSize / 2;
                                // cover the whole label, so the base type name does not peek out from behind the real name
                                var rectMin = new Vector2(Math.Min(textPosition.X - 4, box.Left + 1), box.Top + 1);
                                var rectMax = new Vector2(Math.Max(textPosition.X + newTextSize.X + 4, box.Right - 1), box.Bottom - 1);
                                drawList.AddRectFilled(rectMin, rectMax, backgroundColor.ToImgui());
                                drawList.AddRect(rectMin, rectMax, Alpha(textColor, 0.6f).ToImgui());
                                MenuTheme.AddText(drawList, ImGui.GetFontSize() * scale, textPosition, textColor.ToImgui(), text);
                            }

                            if (item.UniqueNameCandidates.Any())
                            {
                                if (Settings.UniqueIdentificationSettings.OnlyShowRealUniqueNameForValuableUniques && !isValuable)
                                {
                                    continue;
                                }

                                var textColor = isValuable ? Settings.UniqueIdentificationSettings.ValuableUniqueItemNameTextColor : Settings.UniqueIdentificationSettings.UniqueItemNameTextColor;
                                var backgroundColor = isValuable
                                    ? Settings.UniqueIdentificationSettings.ValuableUniqueItemNameBackgroundColor
                                    : Settings.UniqueIdentificationSettings.UniqueItemNameBackgroundColor;

                                // the best line split is worked out once per label size, not every frame
                                var labelSize = Settings.UniqueIdentificationSettings.UniqueLabelSize.Value;
                                var layout = item.GroundNameLayout;
                                if (layout.Text == null || layout.Width != box.Width || layout.Height != box.Height || layout.Size != labelSize)
                                {
                                    // shown in the language of the game client
                                    var shownNames = item.UniqueNameCandidates.Select(ToLocalName).ToList();
                                    var (bestText, bestRatio) = Enumerable.Range(1, shownNames.Count).Select(perOneLine =>
                                            string.Join('\n', shownNames.Chunk(perOneLine)
                                                .Select(onLine => string.Join(" / ", onLine))))
                                        .Select(text => (text, ratio: GetRatio(text)))
                                        .MaxBy(x => x.ratio);
                                    layout = item.GroundNameLayout = (box.Width, box.Height, labelSize, bestText, bestRatio);
                                }

                                DrawOnItemLabel(layout.Ratio, layout.Text, backgroundColor, textColor);
                            }
                            else if (Settings.UniqueIdentificationSettings.ShowWarningTextForUnknownUniques)
                            {
                                const string text = "???";
                                var ratio = GetRatio(text);
                                DrawOnItemLabel(ratio, text, Color.Blue, Color.Red);
                            }
                        }
                    }
                    break;
                }
                case GroundItemProcessingType.HeistReward:
                case GroundItemProcessingType.MemoryVaultReward:
                {
                    var show = processingType == GroundItemProcessingType.HeistReward
                        ? Settings.GroundItemSettings.PriceHeistRewards.Value
                        : Settings.GroundItemSettings.PriceMemoryVaultRewards.Value && !tooltipRect.Intersects(box);
                    if (show && !leftPanelRect.Contains(box.TopRight) && !rightPanelRect.Contains(box.TopRight))
                    {
                        if (item.PriceData.MinChaosValue > 0)
                        {
                            DrawGroundPrice(box, item.PriceData.MinChaosValue, item.PriceData.MaxChaosValue, !IsDivineOrb(item));
                        }
                    }

                    break;
                }
            }
        }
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
