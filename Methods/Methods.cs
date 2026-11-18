using ExileCore.PoEMemory;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.Elements;
using Hexa.NET.ImGui;
using ExileCore.PoEMemory.Elements.InventoryElements;
using ExileCore.Shared.Enums;
using i16xaNe.Ninja.API.PoeNinja;
using i16xaNe.Ninja.Enums;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExileCore;
using ExileCore.PoEMemory.FilesInMemory;
using Color = SharpDX.Color;

namespace i16xaNe.Ninja;

public partial class Main
{
    private CustomItem _inspectedItem;

    private static readonly Dictionary<string, string> ShardMapping = new()
    {
        { "Transmutation Shard", "Orb of Transmutation" },
        { "Alteration Shard", "Orb of Alteration" },
        { "Annulment Shard", "Orb of Annulment" },
        { "Exalted Shard", "Exalted Orb" },
        { "Mirror Shard", "Mirror of Kalandra" },
        { "Regal Shard", "Regal Orb" },
        { "Alchemy Shard", "Orb of Alchemy" },
        { "Chaos Shard", "Chaos Orb" },
        { "Ancient Shard", "Ancient Orb" },
        { "Engineer's Shard", "Engineer's Orb" },
        { "Harbinger's Shard", "Harbinger's Orb" },
        { "Horizon Shard", "Orb of Horizons" },
        { "Binding Shard", "Orb of Binding" },
        { "Scroll Fragment", "Scroll of Wisdom" },
        { "Ritual Splinter", "Ritual Vessel" },
        { "Crescent Splinter", "The Maven's Writ" },
        { "Timeless Vaal Splinter", "Timeless Vaal Emblem" },
        { "Timeless Templar Splinter", "Timeless Templar Emblem" },
        { "Timeless Eternal Empire Splinter", "Timeless Eternal Emblem" },
        { "Timeless Maraketh Splinter", "Timeless Maraketh Emblem" },
        { "Timeless Karui Splinter", "Timeless Karui Emblem" },
        { "Splinter of Xoph", "Xoph's Breachstone" },
        { "Splinter of Tul", "Tul's Breachstone" },
        { "Splinter of Esh", "Esh's Breachstone" },
        { "Splinter of Uul-Netol", "Uul-Netol's Breachstone" },
        { "Splinter of Chayula", "Chayula's Breachstone" },
        { "Simulacrum Splinter", "Simulacrum" },
    };

    /// <summary>Chaos per divine, 0 while it is unknown.</summary>
    private double DivinePrice =>
        CollectedData?.Currency.LinesByName.TryGetValue("Divine Orb", out var divine) == true ? divine.ChaosEquivalent : 0;

    /// <summary>
    /// How long an item read from a cell is kept before it is read again, plus a share of a second that differs by cell.
    /// A changed stack, rarity or identification is read again at once, and so is the item under the cursor (an orb is used
    /// on a hovered item); what else can change in place shows within this time.
    /// </summary>
    private const int ItemReuseMs = 15000;

    /// <summary>Items read from the game by (cell, item entity): the stash, the inventory and league windows.</summary>
    private readonly Dictionary<(long Cell, long Entity), CustomItem> _itemCache = new();
    private long _itemCachePrunedAt;

    /// <summary>
    /// The items in the given cells. Reading an item is the costly part of a refresh (a dozen components and, for a unique, every
    /// mod text), and nearly all items are the same from one refresh to the next: an item is kept for its cell for about two
    /// seconds, and read again at once when its stack changes. The cells do not all run out together, so the work is spread.
    /// </summary>
    private List<CustomItem> FormatItems(IEnumerable<NormalInventoryItem> cells)
    {
        var now = Environment.TickCount64;
        var result = new List<CustomItem>();
        foreach (var cell in cells)
        {
            if (cell?.Item is not { IsValid: true } entity) continue;

            var key = (cell.Address, entity.Address);
            if (_itemCache.TryGetValue(key, out var known) &&
                now - known.ReadAt < ItemReuseMs + (cell.Address >> 4) % 3000 &&
                // one component asked per cell, not two: a stack changes in size, anything else by a Scroll of Wisdom or an
                // orb used on it (its name, its mods and its price). A stackable item has no rarity to change
                (known.CurrencyInfo.MaxStackSize > 1
                    ? known.CurrencyInfo.StackSize == (entity.TryGetComponent<ExileCore.PoEMemory.Components.Stack>(out var stack) ? stack.Size : 1)
                    : !entity.TryGetComponent<Mods>(out var itemMods) || itemMods.Identified == known.IsIdentified && itemMods.ItemRarity == known.Rarity))
            {
                known.SeenAt = now;
                result.Add(known);
                continue;
            }

            var item = new CustomItem(cell) { ReadAt = now, SeenAt = now };
            // an item whose read failed is not kept: the next refresh tries again
            if (item.ReadFailed) _itemCache.Remove(key);
            else _itemCache[key] = item;
            result.Add(item);
        }

        // cells that are no longer shown leave the cache
        if (now - _itemCachePrunedAt > 5000)
        {
            _itemCachePrunedAt = now;
            foreach (var stale in _itemCache.Where(x => now - x.Value.SeenAt > 5000).Select(x => x.Key).ToList())
            {
                _itemCache.Remove(stale);
            }
        }

        return result;
    }

    private static bool TryGetShardParent(string shardBaseName, out string shardParent)
    {
        return ShardMapping.TryGetValue(shardBaseName, out shardParent);
    }

    private static readonly Regex TokenSplitter = new(@"[^\p{L}\p{N}]+", RegexOptions.Compiled);

    /// <summary>Lower case words and numbers of a text, with a plural "s" dropped, so "Flask" and "Flasks" match.</summary>
    private static HashSet<string> VariantTokens(string text) =>
        TokenSplitter.Split(text.ToLowerInvariant())
            .Where(t => t.Length > 0)
            .Select(t => t.Length > 3 && t[^1] == 's' ? t[..^1] : t)
            .ToHashSet();

    /// <summary>
    /// poe.ninja keeps one line per variant of some uniques: Mageblood "2 Flasks" .. "5 Flasks", Lightpoacher "1 Jewel" / "2 Jewels",
    /// Voices "3 passives" .. "7 passives". Without picking one the price becomes the whole range (Mageblood 9D - 2790D).
    /// The variant is picked by the mod text of the item: a variant whose words all appear in one mod line.
    /// With a localized client only the numbers can match, so that is the second try. Nothing changes unless exactly one variant fits.
    /// Only variants told apart by a number are picked: word variants such as Atziri's Splendour "Armour" / "Armour/ES"
    /// would match the wrong one ("Armour" is in every armour mod), so they stay a range.
    /// </summary>
    private static List<T> RefineByVariant<T>(List<T> lines, Func<T, string> variantOf, CustomItem item)
    {
        if (lines.Count < 2 || item.ModTexts.Count == 0) return lines;

        var variants = lines.Select(variantOf).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList();
        if (variants.Count < 2 || !variants.All(v => VariantTokens(v).Any(t => t.All(char.IsDigit)))) return lines;

        var modTokens = item.ModTexts.Select(VariantTokens).ToList();

        bool Fits(string variant, bool numbersOnly)
        {
            var tokens = VariantTokens(variant).Where(t => !numbersOnly || t.All(char.IsDigit)).ToList();
            return tokens.Count > 0 && modTokens.Any(mod => tokens.All(mod.Contains));
        }

        List<T> Pick(bool numbersOnly)
        {
            var fitting = variants.Where(v => Fits(v, numbersOnly)).ToList();
            return fitting.Count == 1 ? lines.Where(l => variantOf(l) == fitting[0]).ToList() : null;
        }

        return Pick(false) ?? Pick(true) ?? lines;
    }

    private static void SetPriceChangeData(RelevantPriceData priceData, double? totalChange, IEnumerable sparklineData)
    {
        priceData.ChangeInLast7Days = totalChange ?? 0;
        if (sparklineData == null)
        {
            priceData.ChangeSparkline7Days = [];
            return;
        }

        var points = (from object value in sparklineData select ConvertSparklinePoint(value)).ToList();

        priceData.ChangeSparkline7Days = points;
    }

    private static float? ConvertSparklinePoint(object value) => value == null ? null : Convert.ToSingle(value);

    private static bool NinjaNameEquals(string ninjaName, string gameName) =>
        ninjaName != null && gameName != null &&
        string.Equals(ninjaName.Replace('\x2019', '\x27'), gameName.Replace('\x2019', '\x27'), StringComparison.Ordinal);

    private const int HoverRefreshMs = 250;
    private ((long Icon, long Entity, CollectiveApiData Data) Key, long At, CustomItem Item) _hoveredCache;

    /// <summary>
    /// The tooltip of an item element. ExileApi 330 no longer hands it out as Element.Tooltip of the item cell:
    /// HoverItemIcon.Tooltip is asked first, then the tooltip frame (what AdvancedTooltip of ExileApi 330 uses), the old place last.
    /// Only an element of the size of a tooltip counts: an empty one or a screen wide container would hide every price and panel.
    /// </summary>
    internal static Element ItemTooltip(Element element)
    {
        if (element is not { Address: not 0 }) return null;
        var hover = element.AsObject<HoverItemIcon>();
        return Plausible(ReadOrDefault(() => hover.Tooltip)) ??
               Plausible(ReadOrDefault(() => hover.ItemFrame)) ??
               Plausible(ReadOrDefault(() => element.Tooltip));

        static Element Plausible(Element tooltip)
        {
            if (tooltip is not { Address: not 0 }) return null;
            var rect = ReadOrDefault(() => tooltip.GetClientRectCache);
            var display = ImGui.GetIO().DisplaySize;
            return rect is { Width: > 0, Height: > 0 } && rect.Width < display.X * 0.8f && rect.Height < display.Y * 0.98f ? tooltip : null;
        }
    }

    /// <summary>The item under the cursor, priced. Runs inside Guarded: a failed read is logged there, not every frame.</summary>
    private void GetHoveredItem()
    {
        // the cursor is over an ImGui window of the HUD (a panel grip, a menu): the game does not see the mouse there,
        // what it calls hovered is where the cursor was before, and its tooltip must not hide the panel being grabbed
        if (ImGui.GetIO().WantCaptureMouse) return;

        var uiHover = GameController.Game.IngameState.UIHover;
        if (uiHover is not { Address: not 0 }) return;

        // ExileApi 330: the hovered item is read through HoverItemIcon (as AdvancedTooltip does);
        // the item cell cast to NormalInventoryItem no longer gives the item and its tooltip
        var hover = uiHover.AsObject<HoverItemIcon>();
        if (hover.ToolTipType is ToolTipType.None or ToolTipType.ItemInChat) return;
        var poeEntity = ReadOrDefault(() => hover.Item);
        if (poeEntity is not { Address: not 0, IsValid: true })
        {
            // the old way, for a cell ExileApi still reads as an inventory item
            poeEntity = ReadOrDefault(() => uiHover.AsObject<NormalInventoryItem>().Item);
            if (poeEntity is not { Address: not 0, IsValid: true }) return;
        }

        var tooltip = ItemTooltip(hover);
        if (tooltip == null) return;

        // the same item under the cursor is read and priced again only a few times a second, not every frame;
        // a stack split or a price reload changes the key at once
        var key = (hover.Address, poeEntity.Address, CollectedData);
        var now = Environment.TickCount64;
        if (_hoveredCache.Item != null && _hoveredCache.Key == key && now - _hoveredCache.At < HoverRefreshMs)
        {
            HoveredItem = _hoveredCache.Item;
        }
        else if (GameController.Files.BaseItemTypes.Translate(poeEntity.Path) != null)
        {
            HoveredItem = new CustomItem(poeEntity, hover);
            if (HoveredItem.ItemType != ItemTypes.None)
                GetValue(HoveredItem);
            _hoveredCache = (key, now, HoveredItem);
            // an orb used on an item is used on the hovered one: its cell is read again at the next refresh, not after
            // the reuse time of the cells. Found by its cell, or by the item in it (the hovered element may be another
            // element of the cell than the one the grid hands out)
            if (!_itemCache.Remove((hover.Address, poeEntity.Address)))
            {
                foreach (var cached in _itemCache.Keys)
                {
                    if (cached.Entity != poeEntity.Address) continue;
                    _itemCache.Remove(cached);
                    break;
                }
            }
        }

        if (HoveredItem == null) return;
        if (Settings.DebugSettings.InspectHoverHotkey.PressedOnce()) _inspectedItem = HoveredItem;
        HoveredItemTooltipRect = tooltip.GetClientRectCache;
        // a cluster jewel of a kind not named yet: its name is in the game's tooltip
        LearnHoveredClusterName(hover, tooltip);
    }

    private T GetValue<T>(T items) where T : IReadOnlyCollection<CustomItem>
    {
        foreach (var customItem in items)
        {
            GetValue(customItem);
        }

        return items;
    }

    internal ItemTypes? FindUniqueType(string name)
    {
        var data = CollectedData;
        if (data == null || string.IsNullOrEmpty(name)) return null;
        if (data.UniqueAccessories.Named(name).Any()) return ItemTypes.UniqueAccessory;
        if (data.UniqueArmours.Named(name).Any()) return ItemTypes.UniqueArmour;
        if (data.UniqueFlasks.Named(name).Any()) return ItemTypes.UniqueFlask;
        if (data.UniqueJewels.Named(name).Any()) return ItemTypes.UniqueJewel;
        if (data.UniqueWeapons.Named(name).Any()) return ItemTypes.UniqueWeapon;
        if (data.UniqueMaps.Named(name).Any()) return ItemTypes.UniqueMap;
        return null;
    }

    /// <summary>Exchange overviews priced the same way: the stack times the price of one.</summary>
    private static readonly Dictionary<ItemTypes, Func<CollectiveApiData, CurrencyOverviewData.RootObject>> ExchangeSources = new()
    {
        [ItemTypes.DjinnCoin] = d => d.DjinnCoins,
        [ItemTypes.Astrolabe] = d => d.Astrolabe,
        [ItemTypes.Ducat] = d => d.Ducats,
        [ItemTypes.Catalyst] = d => d.Currency,
        [ItemTypes.DivinationCard] = d => d.DivinationCards,
        [ItemTypes.Essence] = d => d.Essences,
        [ItemTypes.Oil] = d => d.Oils,
        [ItemTypes.Tattoo] = d => d.Tattoos,
        [ItemTypes.Omen] = d => d.Omens,
        [ItemTypes.Artifact] = d => d.Artifacts,
        [ItemTypes.DeliriumOrbs] = d => d.DeliriumOrb,
        [ItemTypes.Scarab] = d => d.Scarabs,
        [ItemTypes.Resonator] = d => d.Resonators,
        [ItemTypes.Fossil] = d => d.Fossils,
        [ItemTypes.KalguuranRune] = d => d.KalguuranRunes,
        [ItemTypes.AllflameEmber] = d => d.AllflameEmbers,
    };

    /// <summary>Unique overviews, and whether poe.ninja splits their prices by links.</summary>
    private static readonly Dictionary<ItemTypes, (Func<CollectiveApiData, StashOverview> Source, bool ByLinks)> UniqueSources = new()
    {
        [ItemTypes.UniqueAccessory] = (d => d.UniqueAccessories, false),
        [ItemTypes.UniqueArmour] = (d => d.UniqueArmours, true),
        [ItemTypes.UniqueFlask] = (d => d.UniqueFlasks, false),
        [ItemTypes.UniqueJewel] = (d => d.UniqueJewels, false),
        [ItemTypes.UniqueWeapon] = (d => d.UniqueWeapons, true),
        [ItemTypes.UniqueMap] = (d => d.UniqueMaps, false),
    };

    private void GetValue(CustomItem item)
    {
        var data = CollectedData;
        // an item kept between refreshes is priced once per price load
        if (data != null && ReferenceEquals(item.PricedWith, data)) return;
        item.PricedWith = data;

        // an item may be priced again after a reload: nothing of the old price stays
        var price = item.PriceData;
        price.MinChaosValue = 0;
        price.MaxChaosValue = 0;
        price.ChangeInLast7Days = 0;
        price.ChangeSparkline7Days = [];
        price.DetailsId = null;

        try
        {
            // the cluster check: a cluster jewel that is not even taken for one is written down too
            if (item.ItemType != ItemTypes.ClusterJewel && item.Rarity != ItemRarity.Unique && item.Entity != null &&
                (item.BaseName?.Contains("Cluster Jewel") == true || item.Path?.Contains("JewelPassiveTreeExpansion") == true))
            {
                DumpUnpricedCluster(item, data);
            }

            if (data == null || item.BaseName == null || item.BaseName.Contains("Rogue's Marker") ||
                Settings.ValuationDisablingSettings.IsValuationDisabled(item.ItemType))
            {
                return;
            }

            if (ExchangeSources.TryGetValue(item.ItemType, out var exchange))
            {
                PriceFromExchange(item, exchange(data), item.BaseName);
                return;
            }

            if (UniqueSources.TryGetValue(item.ItemType, out var unique))
            {
                if (item.ItemType == ItemTypes.UniqueJewel && PriceForbiddenJewel(item, data)) return;
                PriceUnique(item, unique.Source(data), unique.ByLinks);
                return;
            }

            switch (item.ItemType)
            {
                case ItemTypes.Currency when item.BaseName.StartsWith("Chaos ", StringComparison.Ordinal):
                    // Chaos Orb or Chaos Shard: the unit of every price
                    price.MinChaosValue = item.CurrencyInfo.IsShard ? item.CurrencyInfo.StackSize / 20.0 : item.CurrencyInfo.StackSize;
                    break;
                case ItemTypes.Currency:
                    PriceCurrencyOrShard(item, data.Currency, data.Fragments);
                    break;
                case ItemTypes.Fragment:
                    PriceCurrencyOrShard(item, data.Fragments, data.Currency);
                    break;
                case ItemTypes.SkillGem:
                    PriceGem(item, data);
                    break;
                case ItemTypes.BaseType:
                    PriceBaseType(item, data);
                    break;
                case ItemTypes.ClusterJewel:
                    PriceClusterJewel(item, data);
                    if (item.PriceData.MinChaosValue <= 0) DumpUnpricedCluster(item, data);
                    break;
                case ItemTypes.Wombgift:
                {
                    // poe.ninja keeps a line per level bracket (40, 68, 75, 84): the highest one the Wombgift reaches
                    var brackets = data.Wombgifts.Named(item.BaseName).Where(x => (x.LevelRequired ?? 0) <= item.WombgiftLevel).ToList();
                    var bracket = brackets.Count > 0 ? brackets.Max(x => x.LevelRequired ?? 0) : -1;
                    PriceSingle(item, brackets.Where(x => (x.LevelRequired ?? 0) == bracket), 1);
                }
                    break;
                case ItemTypes.Invitation:
                    PriceSingle(item, data.Invitations.Named(item.BaseName), 1);
                    break;
                case ItemTypes.Vials:
                    PriceSingle(item, data.Vials.Named(item.BaseName), item.CurrencyInfo.StackSize);
                    break;
                case ItemTypes.Incubator:
                    PriceSingle(item, data.Incubators.Named(item.BaseName), item.CurrencyInfo.StackSize);
                    break;
                case ItemTypes.Beast:
                    PriceSingle(item, data.Beasts.Named(item.CapturedMonsterName), 1);
                    break;
                case ItemTypes.Map:
                    PriceMap(item, data);
                    break;
                case ItemTypes.InscribedUltimatum:
                    PriceInscribedUltimatum(item, data);
                    break;
            }
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogMessage($"Unable to price {item.BaseName}: {ex.Message}", 5, Color.Red);
        }
        finally
        {
            if (price.MaxChaosValue == 0)
            {
                price.MaxChaosValue = price.MinChaosValue;
            }
        }
    }

    private static void SetPrice(CustomItem item, double chaos, StashOverview.Line line)
    {
        item.PriceData.MinChaosValue = chaos;
        var history = line.History;
        SetPriceChangeData(item.PriceData, history?.TotalChange, history?.Data);
        item.PriceData.DetailsId = line.DetailsId;
    }

    /// <summary>The stack priced by one line of an exchange overview, the price of one divided by <paramref name="per"/>.</summary>
    private static bool PriceFromExchange(CustomItem item, CurrencyOverviewData.RootObject source, string name, int per = 1)
    {
        if (source == null || name == null || !source.LinesByName.TryGetValue(name, out var hit)) return false;
        item.PriceData.MinChaosValue = item.CurrencyInfo.StackSize * hit.ChaosEquivalent / per;
        SetPriceChangeData(item.PriceData, hit.Line.sparkline?.totalChange, hit.Line.sparkline?.data);
        item.PriceData.DetailsId = hit.Item.detailsId;
        return true;
    }

    /// <summary>
    /// A shard is a share of its whole orb ("Chaos Shard" of a "Chaos Orb"), looked up in both overviews:
    /// a Ritual Splinter is currency, its Ritual Vessel a fragment. Without a priced whole, its own line is tried.
    /// </summary>
    private static void PriceCurrencyOrShard(CustomItem item, CurrencyOverviewData.RootObject primary, CurrencyOverviewData.RootObject secondary)
    {
        // a shard's own price first: shards trade apart from their whole (a Mirror Shard far above a twentieth of a Mirror,
        // Timeless splinters below a hundredth of an emblem)
        if (PriceFromExchange(item, primary, item.BaseName) || PriceFromExchange(item, secondary, item.BaseName)) return;

        if (item.CurrencyInfo.IsShard && TryGetShardParent(item.BaseName, out var parent))
        {
            var perWhole = item.CurrencyInfo.MaxStackSize > 0 ? item.CurrencyInfo.MaxStackSize : 20;
            _ = PriceFromExchange(item, primary, parent, perWhole) || PriceFromExchange(item, secondary, parent, perWhole);
        }
    }

    /// <summary>A line found by name alone: the newest map generation, or the one with the most listings.</summary>
    private static void PriceSingle(CustomItem item, IEnumerable<StashOverview.Line> lines, int count)
    {
        if (StashOverview.Newest(lines) is { } line) SetPrice(item, count * (line.ChaosValue ?? 0), line);
    }

    private static void PriceMap(CustomItem item, CollectiveApiData data)
    {
        var tier = item.MapInfo.MapTier;
        var (source, name) = item.MapInfo.MapType switch
        {
            MapTypes.Blighted => (data.BlightedMaps, $"Blighted Map (Tier {tier})"),
            MapTypes.BlightRavaged => (data.BlightRavagedMaps, $"Blight-ravaged Map (Tier {tier})"),
            MapTypes.Valdo => (null, null),
            MapTypes.None => (data.WhiteMaps, OccupiedMapName(item)),
            _ => (null, null),
        };

        if (item.MapInfo.MapType == MapTypes.Valdo)
        {
            PriceValdoMap(item, data);
            return;
        }

        // one line per atlas generation and per old league: the newest generation is the map that drops today
        if (source == null) return;
        var lines = source.Named(name);
        // poe.ninja lists occupied maps only at tier 16: an occupied map below it is priced as the plain map
        if (!lines.Any() && name != item.BaseName && item.MapInfo.MapType == MapTypes.None) lines = source.Named(item.BaseName);
        PriceSingle(item, lines, 1);
    }

    /// <summary>
    /// A Valdo map by the reward it holds. Its name is random (each name is one line on poe.ninja), its reward is a variant
    /// ("Foil Mageblood"): the variant whose unique is named in the map's mods. The cheapest line of that reward, since the
    /// rest of the map (its mods, tier) also makes the price; no price when no reward is found.
    /// </summary>
    private static void PriceValdoMap(CustomItem item, CollectiveApiData data)
    {
        if (data.ValdoMaps.Lines is not { Count: > 0 } lines) return;

        string reward = null;
        var rewardLength = 0;
        foreach (var variant in lines.Select(x => x?.Variant).Where(x => !string.IsNullOrEmpty(x)).Distinct())
        {
            var unique = variant.StartsWith("Foil ", StringComparison.Ordinal) ? variant[5..] : variant;
            if (unique.Length < 4 || !item.ModTexts.Any(text => text.Contains(unique, StringComparison.OrdinalIgnoreCase))) continue;
            // the longest name that fits: "Forbidden Flame" over a shorter name inside it
            if (unique.Length <= rewardLength) continue;
            reward = variant;
            rewardLength = unique.Length;
        }

        if (reward == null)
        {
            // no reward found in the mods (a client in another language, a mod text ExileApi cannot write): the old way,
            // by the map's own name
            PriceSingle(item, data.ValdoMaps.Named(item.UniqueName), 1);
            return;
        }

        var line = lines.Where(x => x?.Variant == reward && x.ChaosValue is > 0).MinBy(x => x.ChaosValue);
        if (line != null) SetPrice(item, line.ChaosValue ?? 0, line);
    }

    private static string OccupiedMapName(CustomItem item)
    {
        var prefix = item.MapInfo.Occupier switch
        {
            MapOccupier.AlHezmin => "Al-Hezmin",
            MapOccupier.Baran => "Baran",
            MapOccupier.Drox => "Drox",
            MapOccupier.Veritania => "Veritania",
            MapOccupier.Constrictor => "The Constrictor",
            MapOccupier.Enslaver => "The Enslaver",
            MapOccupier.Eradicator => "The Eradicator",
            MapOccupier.Purifier => "The Purifier",
            _ => null,
        };

        return prefix == null ? item.BaseName : $"{prefix} {item.BaseName}";
    }

    private static void PriceGem(CustomItem item, CollectiveApiData data)
    {
        // a transfigured gem by its own name; the base gem only when that name is not listed (or not translated)
        var named = data.SkillGems.Named(item.GemName).ToList();
        if (named.Count == 0) named = data.SkillGems.Named(item.BaseName).ToList();
        if (named.Count == 0) return;

        // a listing above the item's level or quality is another, dearer gem (a corrupted 20/20 is not a 20/23):
        // it is used only when nothing at or below the item is listed
        var atMost = named.Where(x => (x.GemLevel ?? 0) <= item.GemLevel && (x.GemQuality ?? 0) <= item.Quality).ToList();

        // the closest listing: same level, corruption and quality first, then nearby quality, never a higher level
        var ranked = (atMost.Count > 0 ? atMost : named).Select(x =>
        {
            var level = x.GemLevel ?? 0;
            var quality = x.GemQuality ?? 0;
            return (Line: x, Rank: (level == item.GemLevel,
                (x.Corrupted ?? false) == item.IsCorrupted,
                quality == item.Quality,
                quality == item.Quality switch { > 15 and < 21 => 20, var o => o },
                quality <= item.Quality,
                level > item.GemLevel ? -level : 0,
                level + quality));
        }).ToList();

        var best = ranked.Max(x => x.Rank);
        var cheapest = ranked.Where(x => x.Rank.Equals(best)).MinBy(x => x.Line.ChaosValue ?? 0).Line;
        SetPrice(item, cheapest.ChaosValue ?? 0, cheapest);
    }

    private static void PriceBaseType(CustomItem item, CollectiveApiData data)
    {
        var influences = new (string Name, bool IsPresent)[]
        {
            ("Shaper", item.IsShaper),
            ("Elder", item.IsElder),
            ("Crusader", item.IsCrusader),
            ("Redeemer", item.IsRedeemer),
            ("Warlord", item.IsWarlord),
            ("Hunter", item.IsHunter),
        }.Where(x => x.IsPresent).Select(x => x.Name).ToList();
        var variant = string.Join("/", influences);
        var itemLevel = Math.Min(item.ItemLevel, 86);

        var cheapest = data.BaseType.ByBaseType[item.BaseName]
            .Where(line => line.LevelRequired == itemLevel && VariantMatches(line.Variant))
            .MinBy(line => line.ChaosValue ?? 0);
        if (cheapest != null) SetPrice(item, cheapest.ChaosValue ?? 0, cheapest);

        bool VariantMatches(string lineVariant) =>
            influences.Count == 0
                ? string.IsNullOrWhiteSpace(lineVariant)
                : !string.IsNullOrWhiteSpace(lineVariant) && string.Equals(lineVariant.Trim(), variant, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeClusterName(string text) =>
        string.Join(' ', (text ?? "").Replace('\x2019', '\x27').Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    /// <summary>
    /// A cluster jewel by the text of its small passives, its passive count and its item level. poe.ninja keeps a line
    /// per item level bracket (50, 68, 75, 84): the highest one the jewel reaches.
    /// The text is matched as it is first, then without regard to case and spacing, which the game and poe.ninja write apart.
    /// </summary>
    private static void PriceClusterJewel(CustomItem item, CollectiveApiData data)
    {
        var cluster = item.ClusterJewelData;
        if (string.IsNullOrEmpty(cluster?.Name) || cluster.PassiveCount <= 0) return;

        var passives = $"{cluster.PassiveCount} passives";
        var lines = data.ClusterJewels.Named(cluster.Name).Where(x => x.Variant == passives).ToList();
        if (lines.Count == 0)
        {
            var wanted = NormalizeClusterName(cluster.Name);
            lines = (data.ClusterJewels.Lines ?? [])
                .Where(x => x != null && x.Variant == passives && NormalizeClusterName(x.Name) == wanted)
                .ToList();
        }

        // the same text on another base is another jewel
        if (lines.Any(x => x.BaseType == item.BaseName)) lines = lines.Where(x => x.BaseType == item.BaseName).ToList();
        if (lines.Count == 0) return;

        // a jewel below every bracket is worth less than any line says: it stays unpriced rather than overpriced
        var jewel = lines.Where(x => (x.LevelRequired ?? 0) <= item.ItemLevel).MaxBy(x => x.LevelRequired ?? 0);
        if (jewel != null) SetPrice(item, jewel.ChaosValue ?? 0, jewel);
    }

    /// <summary>Forbidden Flame and Flesh are priced by the ascendancy passive they grant.</summary>
    private static bool PriceForbiddenJewel(CustomItem item, CollectiveApiData data)
    {
        if (string.IsNullOrEmpty(item.GrantedPassiveName) || string.IsNullOrEmpty(item.UniqueName)) return false;
        // a foil copy is listed for many passives and never for a normal twin: a normal jewel must not take its price
        var line = data.ForbiddenJewels.Lines?.Find(x =>
            data.ForbiddenJewels.Usable(x) && NinjaNameEquals(x.Variant, item.UniqueName) && NinjaNameEquals(x.Name, item.GrantedPassiveName));
        if (line == null) return false;
        SetPrice(item, line.ChaosValue ?? 0, line);
        return true;
    }

    /// <summary>
    /// A unique by its name, or by every name an unidentified one may be. poe.ninja keeps several lines for many uniques;
    /// they are narrowed by the item's base, its links, its Foulborn mods and its own mods. What stays more than one line is
    /// shown as a range.
    /// </summary>
    private static void PriceUnique(CustomItem item, StashOverview source, bool byLinks)
    {
        var name = item.UniqueName;
        if (item.FoulbornMods.Count > 0 && !string.IsNullOrEmpty(name) && !name.StartsWith("Foulborn ", StringComparison.Ordinal)) name = $"Foulborn {name}";

        var lines = source.Named(name).Concat(item.UniqueNameCandidates.SelectMany(source.Named)).Distinct().ToList();

        // one line per base for uniques found on several (Doryani's Delusion on six boots, The Searing Touch on two staves,
        // from 3c to millions): the line of the item's own base
        if (lines.Count > 1 && !string.IsNullOrEmpty(item.BaseName))
        {
            var sameBase = lines.Where(x => x.BaseType == item.BaseName).ToList();
            if (sameBase.Count > 0) lines = sameBase;
        }

        if (byLinks)
        {
            List<StashOverview.Line> WithLinks(List<StashOverview.Line> all, int links) => links switch
            {
                < 5 => all.Where(x => x.Links is not (5 or 6)).ToList(),
                5 => all.Where(x => x.Links == 5).ToList(),
                _ => all.Where(x => x.Links == 6).ToList(),
            };

            // poe.ninja keeps no 5 link line for many uniques: a linked item is then worth at least what the next lower
            // line says (6 link -> 5 link -> unlinked), instead of having no price at all
            var all = lines;
            lines = WithLinks(all, item.LargestLink);
            if (lines.Count == 0 && item.LargestLink >= 6) lines = WithLinks(all, 5);
            if (lines.Count == 0 && item.LargestLink >= 5) lines = WithLinks(all, 0);
        }

        if (lines.Count > 1)
        {
            var mutated = ModMatcher.Parse(item.FoulbornMods);
            if (lines.Where(x => ModMatcher.SameMutatedMods(x, mutated)).ToList() is { Count: > 0 } sameMutated) lines = sameMutated;
        }

        if (lines.Count > 1)
        {
            // the variant ("4 Flasks", "2 Jewels", "5 passives") by the item's own mods against the mods of each line
            var byMods = ModMatcher.RefineByMods(lines, item.ModTexts);
            if (byMods.Count < lines.Count)
            {
                lines = byMods;
            }
            else if (lines.Any(x => x.ExplicitPatterns.Length == 0))
            {
                // poe.ninja lists no mods for some lines (Mageblood "5 Flasks"): there the name of the variant is looked for in the mods
                lines = RefineByVariant(lines, x => x.Variant, item);
            }
        }

        switch (lines.Count)
        {
            case 0:
                break;
            case 1:
                SetPrice(item, lines[0].ChaosValue ?? 0, lines[0]);
                break;
            default:
                item.PriceData.MinChaosValue = lines.Min(x => x.ChaosValue) ?? 0;
                item.PriceData.MaxChaosValue = lines.Max(x => x.ChaosValue) ?? 0;
                item.PriceData.DetailsId = lines[0].DetailsId;
                break;
        }
    }

    /// <summary>Full stack sizes by item metadata, from the game's CurrencyItems file; read once, the file does not change.</summary>
    private Dictionary<string, int> _stackSizes;

    /// <summary>
    /// How many make a full stack of an item kind. A divination card has no currency component on its base type (the
    /// stack size read there was 1, so an Inscribed Ultimatum of The Sephirot read "1 in, 1 out"): the game's
    /// CurrencyItems file lists every stackable kind, cards included, with its stack size.
    /// </summary>
    private int StackSizeOf(ExileCore.PoEMemory.Models.BaseItemType type)
    {
        if (type == null) return 1;
        var fromBase = ReadOrDefault(() => type.CurrencyInfo?.MaxStackSize ?? 0);
        if (fromBase > 1) return fromBase;

        if (_stackSizes == null)
        {
            var sizes = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var entry in ReadOrDefault(() => GameController.Files.CurrencyItems.EntriesList) ?? [])
            {
                var metadata = ReadOrDefault(() => entry?.Type?.Metadata);
                var size = ReadOrDefault(() => entry?.StackSize ?? 0);
                if (!string.IsNullOrEmpty(metadata) && size > 0) sizes[metadata] = size;
            }

            // an empty answer (the game files not loaded yet) is asked again next time
            if (sizes.Count > 0) _stackSizes = sizes;
            else return 1;
        }

        return type.Metadata != null && _stackSizes.TryGetValue(type.Metadata, out var known) ? Math.Max(1, known) : 1;
    }

    private void PriceInscribedUltimatum(CustomItem item, CollectiveApiData data)
    {
        if (item.Entity?.TryGetComponent<UltimatumTrial>(out var trial) != true) return;
        var price = item.PriceData;
        switch (trial.Reward.RewardType)
        {
            case UltimatumItemisedRewardType.Mirror:
            {
                var known = data.Currency.LinesByName.TryGetValue("Mirror of Kalandra", out var mirror);
                var chaos = known ? mirror.ChaosEquivalent : 100000;
                price.MinChaosValue = chaos;
                if (known) SetPriceChangeData(price, mirror.Line.sparkline?.totalChange, mirror.Line.sparkline?.data);
                price.DetailsId = "ultimatum-inscribed-mirror";
                item.Ultimatum = new UltimatumDeal(null, 0, ToLocalName("Mirror of Kalandra"), chaos);
                break;
            }
            case UltimatumItemisedRewardType.Currency:
            {
                // the reward doubles the sacrificed currency
                var amount = trial.Reward.SacrificeAmount;
                var sacItem = new CustomItem(trial.Reward.SacrificeItem) { CurrencyInfo = { StackSize = amount } };
                GetValue(sacItem);
                var give = sacItem.PriceData.MinChaosValue;
                price.MinChaosValue = give;
                SetPriceChangeData(price, sacItem.PriceData.ChangeInLast7Days, sacItem.PriceData.ChangeSparkline7Days);
                price.DetailsId = $"ultimatum-inscribed-currency-{sacItem.PriceData.DetailsId}";
                item.Ultimatum = new UltimatumDeal($"{amount} x {sacItem}", give, $"{amount * 2} x {sacItem}", give * 2);
                break;
            }
            case UltimatumItemisedRewardType.DivinationCard:
            {
                // half a stack goes in, a full stack comes out: your half back and as much again
                var fullStack = StackSizeOf(trial.SacrificedItemType);
                var halfStack = (fullStack + 1) / 2;
                var sacItem = new CustomItem(trial.SacrificedItemType) { CurrencyInfo = { StackSize = halfStack } };
                GetValue(sacItem);
                var give = sacItem.PriceData.MinChaosValue;
                var get = give / halfStack * fullStack;
                // what the trial adds; never below zero, the totals of a tab add it up
                price.MinChaosValue = Math.Max(0, get - give);
                SetPriceChangeData(price, sacItem.PriceData.ChangeInLast7Days, sacItem.PriceData.ChangeSparkline7Days);
                price.DetailsId = $"ultimatum-inscribed-div-{sacItem.PriceData.DetailsId}";
                item.Ultimatum = new UltimatumDeal($"{halfStack} x {sacItem}", give, $"{fullStack} x {sacItem}", get);
                break;
            }
            case UltimatumItemisedRewardType.Unique:
            {
                // the words come straight from the game: typographic apostrophes, and the language of the client
                var sacUniqueName = ToEnglishName(trial.SacrificedItemWord?.Text?.Replace('\x2019', '\x27'));
                var gainUniqueName = ToEnglishName(trial.RewardItemWord?.Text?.Replace('\x2019', '\x27'));
                var sacItem = new CustomItem(sacUniqueName, FindUniqueType(sacUniqueName) ?? ItemTypes.None) { MapInfo = { MapTier = 16 } };
                GetValue(sacItem);
                var gainItem = new CustomItem(gainUniqueName, FindUniqueType(gainUniqueName) ?? ItemTypes.None) { MapInfo = { MapTier = 16 } };
                GetValue(gainItem);
                price.MinChaosValue = Math.Max(0, gainItem.PriceData.MinChaosValue - sacItem.PriceData.MinChaosValue);
                price.DetailsId = $"ultimatum-inscribed-unique-{sacItem.PriceData.DetailsId}-{gainItem.PriceData.DetailsId}";
                item.Ultimatum = new UltimatumDeal(sacItem.ToString(), sacItem.PriceData.MinChaosValue, gainItem.ToString(), gainItem.PriceData.MinChaosValue);
                break;
            }
        }
    }

    /// <summary>
    /// What a chanced base may turn into, for the Expedition gamble window: the price of every unique on that base.
    /// The kind of item is told by its class and components, not by its rarity: the stock is not unique yet.
    /// </summary>
    private void GetValueHaggle(CustomItem item)
    {
        item.PriceData.ItemBasePrices.Clear();
        var data = CollectedData;
        if (data == null || string.IsNullOrEmpty(item.BaseName)) return;

        IEnumerable<StashOverview.Line> outcomes;
        if (item.ClassName is "Amulet" or "Ring" or "Belt")
        {
            outcomes = data.UniqueAccessories.ByBaseType[item.BaseName];
        }
        else if (item.ClassName is "Jewel" or "AbyssJewel")
        {
            // jewel lines name the base only in their id ("...-cobalt-jewel")
            var idPart = item.BaseName.ToLowerInvariant().Replace(" ", "-");
            outcomes = (data.UniqueJewels.Lines ?? []).Where(x => data.UniqueJewels.Usable(x) && x.DetailsId?.Contains(idPart, StringComparison.Ordinal) == true);
        }
        else if (item.ClassName == "Quiver" || item.Entity?.HasComponent<Armour>() == true)
        {
            outcomes = data.UniqueArmours.ByBaseType[item.BaseName].Where(x => x.Links is null or < 5);
        }
        else if (item.Entity?.HasComponent<Weapon>() == true)
        {
            outcomes = data.UniqueWeapons.ByBaseType[item.BaseName].Where(x => x.Links is null or < 5);
        }
        else
        {
            return;
        }

        foreach (var line in outcomes)
        {
            // a Replica or a Foulborn unique cannot come out of a gamble
            if (line.ChaosValue is { } chaos && line.Name != null &&
                !line.Name.StartsWith("Replica ", StringComparison.Ordinal) && !line.Name.StartsWith("Foulborn ", StringComparison.Ordinal))
            {
                item.PriceData.ItemBasePrices.Add(chaos);
            }
        }
    }
}
