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
    private double StashTabValue;
    private double InventoryTabValue;
    private List<CustomItem> FormattedItemList = [];
    private List<CustomItem> FormattedInventoryItemList = [];
    private List<CustomItem> ItemsToDrawList = [];
    private List<CustomItem> InventoryItemsToDrawList = [];
    private StashElement StashPanel;
    private InventoryElement InventoryPanel;
    private Element HagglePanel;

    /// <summary>The type of the open stash tab, read once a frame; null while the stash is closed.</summary>
    private InventoryType? _stashTabType;

    private CustomItem HoveredItem;
    private RectangleF? HoveredItemTooltipRect;

    private readonly CachedValue<List<ItemOnGround>> _slowGroundItems;
    private readonly CachedValue<List<ItemOnGround>> _groundItems;
    /// <summary>Ground entities (not the items inside them) whose drop was already handled in this area. Guarded by _dropAlertLock.</summary>
    private readonly HashSet<uint> _soundPlayedTracker = [];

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

    private CollectiveApiData _groundPricedWith;

    /// <summary>The priced item of every ground label seen lately, by (label, item entity): a label is read and priced once.</summary>
    private readonly Dictionary<(long Label, long Entity), CustomItem> _groundItemCache = new();
    private long _groundCachePrunedAt;

    /// <summary>The labels on the ground with their priced items. Runs once a frame.</summary>
    private List<ItemOnGround> GetItemsOnGround()
    {
        var now = Environment.TickCount64;
        // new prices: every label is priced again
        if (!ReferenceEquals(_groundPricedWith, CollectedData))
        {
            _groundPricedWith = CollectedData;
            _groundItemCache.Clear();
        }

        var result = new List<ItemOnGround>();
        foreach (var description in GameController.IngameState.IngameUi.ItemsOnGroundLabelElement.VisibleGroundItemLabels)
        {
            if (description?.Entity is not { } labelEntity ||
                !labelEntity.TryGetComponent<WorldItem>(out var worldItem) ||
                worldItem.ItemEntity is not { IsValid: true } groundItemEntity)
            {
                continue;
            }

            var key = (description.Label?.Address ?? 0, groundItemEntity.Address);
            if (!_groundItemCache.TryGetValue(key, out var customItem))
            {
                customItem = new CustomItem(groundItemEntity, description.Label);
                GetValue(customItem);
                // an item whose read failed is tried again next frame instead of staying unpriced for as long as its label lives
                if (!customItem.ReadFailed) _groundItemCache[key] = customItem;
            }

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
        }

        result.AddRange(_slowGroundItems.Value);
        // played sounds are kept for the whole area (keyed by the ground entity, see OnDropSeen),
        // so a drop that leaves the screen and comes back does not sound again
        return result;
    }

    /// <summary>Heist reward displays: read twice a second, and only while their prices are wanted.</summary>
    private List<ItemOnGround> GetItemsOnGroundSlow()
    {
        var result = new List<ItemOnGround>();
        if (!Settings.GroundItemSettings.PriceHeistRewards || CollectedData == null) return result;

        foreach (var labelOnGround in GameController.IngameState.IngameUi.ItemsOnGroundLabelsVisible)
        {
            if (labelOnGround?.ItemOnGround is { } item &&
                labelOnGround.Label is { Address: not 0 } label &&
                item.TryGetComponent<HeistRewardDisplay>(out var heistReward) &&
                heistReward.RewardItem is { IsValid: true } heistItemEntity)
            {
                var customItem = new CustomItem(heistItemEntity, label);
                GetValue(customItem);
                result.Add(new ItemOnGround(customItem, GroundItemProcessingType.HeistReward, null, null));
            }
        }

        return result;
    }

    #endregion

    public override void Render()
    {
        HoveredItem = null;
        HoveredItemTooltipRect = null;
        if (_inspectedItem != null)
        {
            GameController.InspectObject(_inspectedItem, "i16xaNe.Ninja hovered item");
        }

        var ui = GameController.Game.IngameState.IngameUi;
        StashPanel = (ui.StashElement, ui.GuildStashElement) switch
        {
            ({ IsVisible: false }, { IsVisible: true, IsValid: true } gs) => gs,
            var (s, _) => s
        };
        InventoryPanel = ui.InventoryPanel;
        HagglePanel = ui.HaggleWindow;

        if (CollectedData == null)
        {
            //nothing loaded yet, don't waste time
            return;
        }

        // fresh prices once the reload period has passed since the last load, whoever started it
        if (Settings.DataSourceSettings.AutoReload &&
            Environment.TickCount64 - _lastReloadStartedAt > Settings.DataSourceSettings.ReloadPeriod.Value * 60_000L)
        {
            StartDataReload(Settings.DataSourceSettings.EffectiveLeague, true);
        }

        // reading the game can fail at any moment (a window half built, a tab being switched):
        // the rest of the overlay is still drawn with what is known
        Guarded("stash items", GatherStashItems);
        Guarded("inventory items", GatherInventoryItems);
        Guarded("hovered item", GetHoveredItem);
        DrawGraphics();
    }

    /// <summary>True once per item update period: reading every item from the game is done that often, not every frame.</summary>
    private bool ItemRefreshDue(Stopwatch timer)
    {
        if (timer.ElapsedMilliseconds <= Settings.DataSourceSettings.ItemUpdatePeriodMs) return false;
        timer.Restart();
        return true;
    }

    /// <summary>The items of the open stash tab, or of the open league or vendor window, priced; and what of them is on screen.</summary>
    private void GatherStashItems()
    {
        StashTabValue = 0;
        ItemsToDrawList = [];
        var tabType = _stashTabType = StashPanel is { IsVisible: true } ? StashPanel.VisibleStash?.InvType : null;

        // the item list feeds the tab total, the price strips and the league window totals, any one keeps it alive
        if (ItemRefreshDue(_stashUpdateTimer) &&
            (Settings.StashValueSettings.Show || Settings.PriceOverlaySettings.Show || Settings.LeagueSpecificSettings.ShowWindowTotals))
        {
            var cells = tabType != null ? GetVisibleStashItems() : [];
            if (cells.Count == 0) cells = LeagueWindowItems();
            FormattedItemList = FormatItems(cells);
            GetValue(FormattedItemList);
        }

        var specialTab = IsSpecialStashTab(tabType);
        foreach (var item in FormattedItemList)
        {
            if (item?.Element == null || item.Element.Address == 0) continue;
            // Disregard non visible items as that usually means they aren't part of what we want to look at.
            // Cells of some special tabs (Blight) do not report themselves visible: there the cell lying inside the open stash counts.
            if (!item.Element.IsVisible && item.ItemType != ItemTypes.None && !(specialTab && LiesInsideStash(item.Element)))
                continue;

            StashTabValue += item.PriceData.MinChaosValue;
            ItemsToDrawList.Add(item);
        }
    }

    /// <summary>The item cells of the open league or vendor window; the same window the summary panel is drawn for.</summary>
    private List<NormalInventoryItem> LeagueWindowItems()
    {
        if (GetOpenLeagueWindow() is not var (_, _, key)) return [];

        var ui = GameController.Game.IngameState.IngameUi;
        IEnumerable<NormalInventoryItem> cells = key switch
        {
            "trapped" => ui.TrappedStashWindow.Items,
            "ritual" => ui.RitualWindow.Items,
            "kingsmarch" => ui.VillageRewardWindow.TabContainer?.VisibleStash?.VisibleInventoryItems,
            "mercenary" => ui.MercenaryEncounterWindow.Inventories?.Where(x => x?.VisibleInventoryItems != null).SelectMany(x => x.VisibleInventoryItems),
            "vendor" => ui.PurchaseWindow.TabContainer?.VisibleStash is { IsVisible: true } stash ? stash.VisibleInventoryItems : null,
            _ => null,
        };
        return cells?.ToList() ?? [];
    }

    private void GatherInventoryItems()
    {
        InventoryTabValue = 0;
        InventoryItemsToDrawList = [];
        if (InventoryPanel is not { IsVisible: true }) return;
        if (!Settings.InventoryValueSettings.Show)
        {
            FormattedInventoryItemList = [];
            return;
        }

        if (ItemRefreshDue(_inventoryUpdateTimer))
        {
            var cells = InventoryPanel[InventoryIndex.PlayerInventory]?.VisibleInventoryItems;
            FormattedInventoryItemList = cells == null ? [] : FormatItems(cells);
            GetValue(FormattedInventoryItemList);
        }

        foreach (var item in FormattedInventoryItemList)
        {
            if (item?.Element == null || item.Element.Address == 0) continue;
            if (!item.Element.IsVisible && item.ItemType != ItemTypes.None)
                continue; // Disregard non visible items as that usually means they aren't part of what we want to look at

            InventoryTabValue += item.PriceData.MinChaosValue;
            InventoryItemsToDrawList.Add(item);
        }
    }

    private readonly Dictionary<string, long> _lastErrorLogged = new();

    /// <summary>
    /// Runs one part of the overlay. A part that fails (the game UI changes under ExileApi, a window is half built)
    /// is logged at most once a minute and does not take the rest of the overlay down with it.
    /// </summary>
    private void Guarded(string part, Action draw)
    {
        try
        {
            draw();
        }
        catch (Exception ex)
        {
            var now = Environment.TickCount64;
            if (_lastErrorLogged.TryGetValue(part, out var last) && now - last < 60000) return;
            _lastErrorLogged[part] = now;
            LogError($"i16xaNe.Ninja, {part}: {ex.GetType().Name}: {ex.Message}");
            if (Settings.DebugSettings.EnableDebugLogging) LogError(ex.ToString());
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
        if (StashPanel is { IsVisible: true })
        {
            VisibleStashValue();
            layout = Settings.StashValueSettings.GetPriceOverlayLayout(_stashTabType);
            if (!layout.Enabled) return;
            area = VisibleTabArea();
        }
        else if (GetOpenLeagueWindow() is var (window, title, key))
        {
            // the summary panel does not depend on the strips being on
            DrawLeagueWindowPanel(window, title, key, ItemsToDrawList);
            layout = BottomInsideLayout;
        }
        else
        {
            return;
        }

        if (!StripsAllowed) return;
        foreach (var customItem in ItemsToDrawList)
        {
            if (customItem.ItemType != ItemTypes.None) PriceBoxOverItem(customItem, area, layout);
        }
    }

    /// <summary>
    /// Where the items of the open stash tab are shown, with room for a strip above or below a cell at its edge. A strip that
    /// would fall outside is not drawn: a cell scrolled out of a list can keep a place on the screen, over the stash's own
    /// buttons and search box. Null when the tab does not tell its area.
    /// </summary>
    private RectangleF? VisibleTabArea()
    {
        var rect = StashPanel.VisibleStash?.GetClientRectCache ?? default;
        if (rect.Width <= 0 || rect.Height <= 0) return null;
        var room = StripHeight + 4;
        return new RectangleF(rect.X - 2, rect.Y - room, rect.Width + 4, rect.Height + room * 2);
    }

    /// <summary>Price strips are on, and not hidden by a hovered item.</summary>
    private bool StripsAllowed =>
        Settings.PriceOverlaySettings.Show && !(Settings.PriceOverlaySettings.DoNotDrawWhileAnItemIsHovered && HoveredItem != null);

    /// <summary>The height of a price strip: the setting, but never thinner than a line of text.</summary>
    private float StripHeight => Math.Max(Math.Abs(Settings.PriceOverlaySettings.BoxHeight.Value), MathF.Round(ImGui.GetTextLineHeight()) + 2);

    private (List<CustomItem> Source, int Visible, int Count) _stashTopKey;
    private List<CustomItem> _stashTop = [];

    private readonly Dictionary<string, (long At, List<CustomItem> Items)> _windowItemCache = new();

    /// <summary>
    /// The priced items of a window that is drawn every frame (trade, Expedition, reward choices). Reading an item from the game
    /// and pricing it is not cheap, so a window is read again only as often as the stash: every item update period.
    /// </summary>
    private List<CustomItem> CachedItems(string key, Func<List<CustomItem>> build)
    {
        var now = Environment.TickCount64;
        if (_windowItemCache.TryGetValue(key, out var hit) && now - hit.At < Settings.DataSourceSettings.ItemUpdatePeriodMs.Value) return hit.Items;
        var items = build() ?? [];
        _windowItemCache[key] = (now, items);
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
    private CollectiveApiData _typePriceCacheData;

    /// <summary>The price of one item of a type (currency exchange list), kept until the prices are reloaded.</summary>
    private (double Price, bool DivineOrb) TypePrice(ExileCore.PoEMemory.Models.BaseItemType type)
    {
        if (!ReferenceEquals(_typePriceCacheData, CollectedData))
        {
            _typePriceCache.Clear();
            _typePriceCacheData = CollectedData;
        }

        var key = type.Metadata ?? "";
        if (_typePriceCache.TryGetValue(key, out var known)) return known;
        var item = new CustomItem(type);
        GetValue(item);
        return _typePriceCache[key] = (item.PriceData.MinChaosValue, IsDivineOrb(item));
    }

    /// <summary>
    /// Price strips on the items of the player's inventory
    /// </summary>
    private void DrawInventoryItemPrices()
    {
        if (!Settings.InventoryValueSettings.Show || !Settings.InventoryValueSettings.ShowItemPrices || !StripsAllowed || InventoryPanel is not { IsVisible: true }) return;

        foreach (var customItem in InventoryItemsToDrawList)
        {
            if (customItem.ItemType == ItemTypes.None) continue;
            PriceBoxOverItem(customItem, null, BottomInsideLayout);
        }
    }

    public void ProcessExchangeCurrencyPicker()
    {
        if (GameController.IngameState.IngameUi.CurrencyExchangePanel?.CurrencyPicker is { IsValid: true, IsVisible: true } picker)
        {
            var pickerRect = picker.OptionContainer.GetClientRectCache;
            var anyIntersect = false;
            Element tooltip = null;
            if (GameController.Game.IngameState.UIHover is { Address: not 0, IsValid: true } hover &&
                hover.Tooltip is { IsValid: true, IsVisible: true } foundTooltip)
            {
                tooltip = foundTooltip;
            }

            foreach (var currencyOption in picker.Options)
            {
                var optionRect = currencyOption.GetClientRectCache;
                if (pickerRect.Contains(optionRect.TopLeft))
                {
                    anyIntersect = true;
                    if (currencyOption.ItemType is { } itemType)
                    {
                        var (typePrice, divineOrb) = TypePrice(itemType);
                        if (typePrice <= 0) continue;

                        bool Covered(RectangleF chip) =>
                            (HoveredItemTooltipRect?.Intersects(chip) ?? false) || (tooltip?.GetClientRectCache.Intersects(chip) ?? false);

                        var allowDivines = !divineOrb;
                        // the price of one at the top right of the option, the worth of what you own at the bottom right
                        DrawPriceChip(new Vector2(optionRect.Right - 2, optionRect.Top + 2), true, false, null, typePrice, Covered, allowDivines);
                        if (currencyOption.Owned is > 0 and var owned)
                        {
                            DrawPriceChip(new Vector2(optionRect.Right - 2, optionRect.Bottom - 2), true, true, _labels.Owned, typePrice * owned, Covered, allowDivines);
                        }
                    }
                }
                else if (anyIntersect)
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Price of an item in a league or vendor window: the same strip as in the stash, always at the bottom of the cell
    /// </summary>
    private void DrawItemPriceInline(CustomItem customItem)
    {
        if (customItem.Element == null) return;
        PriceBoxOverItem(customItem, null, BottomInsideLayout);
    }

    private void ProcessHoveredItem()
    {
        if (!Settings.HoveredItemSettings.Show) return;
        if (HoveredItem == null || HoveredItem.ItemType == ItemTypes.None) return;
        var sections = new List<List<TooltipRow>> { new() };
        void AddSection() => sections.Add([]);
        void AddText(string text) => sections[^1].Add(new TooltipRow(TooltipRowKind.Text, text));
        void AddDivine(string text) => sections[^1].Add(new TooltipRow(TooltipRowKind.Price, _labels.Divine, text, true));
        void AddChaos(string text) => sections[^1].Add(new TooltipRow(TooltipRowKind.Price, _labels.Chaos, text));

        // a caption with a price that switches to divines like everywhere else
        void AddPrice(string caption, double chaos, Color? color = null)
        {
            var (number, inDivines) = FormatPrice(chaos);
            var signed = color != null && chaos > 0 ? "+" : "";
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
                    + $"\nDetailsId: {HoveredItem.PriceData.DetailsId}");
        }

        // artifact costs exist only at an Expedition vendor: no other tooltip is searched for one
        if (Settings.LeagueSpecificSettings.ShowArtifactChaosPrices && HagglePanel is { IsVisible: true })
        {
            if (TryGetArtifactPrice(HoveredItem, out var amount, out var artifactName))
            {
                AddSection();
                AddText($"Artifact price: ({(priceInChaos / amount * 100).FormatNumber(2)}C per 100 {artifactName})");
            }
        }

        var nonEmptySections = sections.Where(x => x.Count > 0).ToList();
        if (nonEmptySections.Count > 0 || showChangeLine)
        {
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

    private void VisibleStashValue()
    {
        if (!Settings.StashValueSettings.Show ||
            StashPanel is not { IsVisible: true } ||
            !Settings.StashValueSettings.IgnoreChatPanel && GameController.Game.IngameState.IngameUi.ChatTitlePanel.IsVisible) return;

        var pos = new Vector2(Settings.StashValueSettings.PositionX.Value, Settings.StashValueSettings.PositionY.Value);
        var count = Settings.StashValueSettings.TopValuedItemCount.Value;
        // grouping and sorting the whole tab is redone only when the item list or the count changes, not every frame
        var key = (FormattedItemList, ItemsToDrawList.Count, count);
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
        if (!Settings.InventoryValueSettings.Show.Value || InventoryPanel is not { IsVisible: true }) return;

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

    private void PriceBoxOverItem(CustomItem item, RectangleF? containerBox, StashPriceOverlayLayout layout = null)
    {
        var itemValue = item.PriceData.MinChaosValue;

        if (Settings.PriceOverlaySettings.ShowAboveMinValueOnly && Settings.PriceOverlaySettings.MinValueForDisplay >= itemValue) return;
        if (item.Element == null) return;

        layout ??= AboveItemLayout;

        var box = item.Element.GetClientRect();
        var h = StripHeight;

        const float gap = 2f;
        var barTopY = (layout.Vertical, layout.Edge) switch
        {
            (PriceOverlayVertical.Top, PriceOverlayEdge.Outside) => box.Top - gap - h,
            (PriceOverlayVertical.Top, PriceOverlayEdge.Inside) => box.Top + gap,
            (PriceOverlayVertical.Bottom, PriceOverlayEdge.Outside) => box.Bottom + gap,
            (PriceOverlayVertical.Bottom, PriceOverlayEdge.Inside) => box.Bottom - gap - h,
            _ => throw new ArgumentOutOfRangeException(nameof(layout), $"{layout.Vertical}, {layout.Edge}", "Unexpected price overlay layout.")
        };

        var drawBox = new RectangleF(box.X, barTopY, box.Width, h);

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

        DrawPriceStrip(box, drawBox, layout, tierValue, itemValue, textColor, !IsDivineOrb(item));
    }

    private void PriceBoxOverItemHaggle(CustomItem item)
    {
        if (item.PriceData.ItemBasePrices.Count == 0)
            return;

        var box = item.Element.GetClientRect();
        var drawBox = new RectangleF(box.X, box.Y + 2, box.Width, StripHeight);
        var bestBasePrice = item.PriceData.ItemBasePrices.Max();
        DrawPriceStrip(box, drawBox, TopInsideLayout, bestBasePrice, bestBasePrice);
        if (Settings.DebugSettings.EnableDebugLogging)
            Graphics.DrawText(string.Join(",", item.PriceData.ItemBasePrices), new Vector2(drawBox.Center.X, drawBox.Bottom), Settings.StyleSettings.NormalTextColor, FontAlign.Center);
    }

    private void ProcessExpeditionWindow()
    {
        if (HagglePanel is not { IsVisible: true })
        {
            // the cells are reused for the next vendor's stock
            _artifactCostCache.Clear();
            return;
        }

        if (!Settings.LeagueSpecificSettings.ShowExpeditionVendorOverlay) return;

        // the kind of vendor is read from the title of the window (English clients only)
        var vendor = HagglePanel.GetChildFromIndices(6, 2, 0)?.Text;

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
                var box = customItem.Element.GetClientRectCache;
                if (tooltipRect.Intersects(box))
                {
                    continue;
                }

                if (customItem.PriceData.MinChaosValue > 0)
                {
                    // at the top of the cell: the artifact price below sits in the bottom left corner
                    PriceBoxOverItem(customItem, null, TopInsideLayout);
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
                PriceBoxOverItem(reward, null);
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
        if (ReferenceEquals(_disenchantPricesData, CollectedData)) return;
        _disenchantPricesData = CollectedData;

        static string Clean(string name) => name.Replace('\x2019', '\x27');
        var priced = (CollectedData.UniqueArmours.Lines ?? []).Select(x => (x.Name, x.ChaosValue))
            .Concat((CollectedData.UniqueWeapons.Lines ?? []).Select(x => (x.Name, x.ChaosValue)))
            .Concat((CollectedData.UniqueAccessories.Lines ?? []).Select(x => (x.Name, x.ChaosValue)))
            .Where(x => x.Name != null);
        // one entry per name over all three lists: the same name in two lists no longer breaks the table
        _disenchantUniquePrices = priced
            .GroupBy(x => Clean(x.Name))
            .ToDictionary(x => x.Key, x => x.Min(y => y.ChaosValue ?? 0));
        _disenchantExcluded = (CollectedData.UniqueFlasks.Lines ?? []).Select(x => x.Name)
            .Concat((CollectedData.UniqueMaps.Lines ?? []).Select(x => x.Name))
            .Concat((CollectedData.UniqueJewels.Lines ?? []).Select(x => x.Name))
            .Where(x => x != null)
            .Select(Clean)
            .ToHashSet();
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
                    ImGui.TableSetupColumn("Name (click to search on trade)");
                    ImGui.TableSetupColumn("Price");
                    ImGui.TableSetupColumn("Dust");
                    ImGui.TableSetupColumn("Dust/chaos", ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending);
                    ImGui.TableHeadersRow();
                    EnsureDisenchantPrices();
                    var uniquePrices = _disenchantUniquePrices;
                    var excludedUniques = _disenchantExcluded;

                    var unfilteredItems = DisenchantData.ExceptBy(excludedUniques, x => x.UniqueName)
                        .Select(x => (
                            Name: x.UniqueName,
                            Cost: uniquePrices.GetValueOrDefault(x.UniqueName),
                            Value: x.Value * 2500,
                            ValuePerChaos: uniquePrices.TryGetValue(x.UniqueName, out var price) ? x.Value * 2500 / Math.Max(1, price) : 0))
                        .ToList();
                    var items = unfilteredItems.Any()
                        ? unfilteredItems
                            .Where(x => string.IsNullOrEmpty(_disenchantFilter) || x.Name.Contains(_disenchantFilter, StringComparison.InvariantCultureIgnoreCase))
                            .Where(x => x.Value >= _minDisenchantValue)
                            .Where(x => x.Cost <= _maxDisenchantCost)
                            .ToList()
                        : [("No items in game's memory...\nYou may need to approach Rog and give him\na unique one for data to show up", 0, -1, 0)];
                    var sortSpecs = ImGui.TableGetSortSpecs();
                    if (!sortSpecs.IsNull && sortSpecs.SpecsCount > 0)
                    {
                        object SortSelector((string Name, double Cost, float Value, double ValuePerChaos) x) =>
                            sortSpecs.Specs.ColumnIndex switch
                            {
                                0 => x.Name,
                                1 => x.Cost,
                                2 => x.Value,
                                3 => x.ValuePerChaos,
                                _ => 0,
                            };

                        if (sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending)
                        {
                            items = items.OrderBy(SortSelector).ToList();
                        }
                        else if (sortSpecs.Specs.SortDirection == ImGuiSortDirection.Descending)
                        {
                            items = items.OrderByDescending(SortSelector).ToList();
                        }
                    }

                    foreach (var item in items)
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
                            Process.Start(new ProcessStartInfo(
                                $"https://www.pathofexile.com/trade/search/{Uri.EscapeDataString(Settings.DataSourceSettings.EffectiveLeague ?? "")}?q={WebUtility.UrlEncode(query)}")
                            {
                                UseShellExecute = true
                            });
                        }

                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted($"{item.Cost:0.##}");
                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted($"{item.Value:F0}");
                        ImGui.TableNextColumn();
                        ImGui.TextUnformatted($"{item.ValuePerChaos:F0}");
                    }

                    ImGui.EndTable();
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
            PriceBoxOverItem(offer, null);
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
                PriceBoxOverItem(reward, containerBounds);
            }
        }
    }

    private void ProcessItemsOnGround()
    {
        // the sound and the drop alerts need the ground items too, even with every ground drawing off
        if (!Settings.GroundItemSettings.PriceItemsOnGround && !Settings.UniqueIdentificationSettings.ShowRealUniqueNameOnGround &&
            !Settings.GroundItemSettings.PriceHeistRewards && !Settings.GroundItemSettings.HighlightBestDrop &&
            !Settings.SoundNotificationSettings.Enabled && !Settings.DropAlertSettings.Enabled) return;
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

    private void DrawItemsOnGround()
    {
        var drawList = ImGui.GetBackgroundDrawList();
        var tooltipRect = HoveredItemTooltipRect ?? default;
        var leftPanelRect = GameController.IngameState.IngameUi.OpenLeftPanel.Address != 0
                                ? GameController.IngameState.IngameUi.OpenLeftPanel.GetClientRectCache
                                : RectangleF.Empty;
        var rightPanelRect = GameController.IngameState.IngameUi.OpenRightPanel.Address != 0
                                 ? GameController.IngameState.IngameUi.OpenRightPanel.GetClientRectCache
                                 : RectangleF.Empty;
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
                    // the same as when the drop appears in the game (EntityAdded): whichever sees it first plays the sound
                    OnDropSeen(item, worldEntity);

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
                            DrawBestDropHighlight(plaque.Width > 0 ? RectangleF.Union(box, plaque) : box);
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
                {
                    if (Settings.GroundItemSettings.PriceHeistRewards && !leftPanelRect.Contains(box.TopRight) && !rightPanelRect.Contains(box.TopRight))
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

        var costElement = FindCostCaption(item.Element.AsObject<HoverItemIcon>()?.Tooltip, 15);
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
}
