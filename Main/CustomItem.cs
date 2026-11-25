using ExileCore.PoEMemory;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.Elements.InventoryElements;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using i16xaNe.Ninja.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore.PoEMemory.Models;

namespace i16xaNe.Ninja;

/// <param name="Index">
/// The kind of small passives (the local_jewel_expansion_passive_node_index stat), -1 when unknown. ExileApi 330 cannot turn it
/// into text, so the name of a kind is learned from the game's own tooltip and kept by this index.
/// </param>
public record ClusterJewelData(string Name, int PassiveCount, int Index = -1);

/// <summary>
/// What an Inscribed Ultimatum takes and what it gives, both priced. Give is empty when nothing is sacrificed.
/// </summary>
public record UltimatumDeal(string GiveName, double GiveChaos, string GetName, double GetChaos)
{
    public double Profit => GetChaos - GiveChaos;
}

public class CustomItem
{
    //because inlining is weird
    private static readonly GameStat ClusterJewelPassiveCountStat = Enum.Parse<GameStat>(nameof(GameStat.LocalJewelExpansionPassiveNodeCount));
    private static readonly GameStat ClusterJewelKindStat = Enum.Parse<GameStat>(nameof(GameStat.LocalJewelExpansionPassiveNodeIndex));
    private static readonly GameStat ForbiddenFlameNotableStat = Enum.Parse<GameStat>(nameof(GameStat.UniqueJewelGrantsNotableHashPart1));
    private static readonly GameStat ForbiddenFleshNotableStat = Enum.Parse<GameStat>(nameof(GameStat.UniqueJewelGrantsNotableHashPart2));

    public static Main Core;
    public string BaseName;
    public string UniqueName;
    public readonly string ClassName;
    public bool IsIdentified;
    public bool IsCorrupted;
    public int CorruptionImplicitCount;
    public bool IsElder;
    public bool IsShaper;
    public bool IsCrusader;
    public bool IsRedeemer;
    public bool IsHunter;
    public bool IsWarlord;
    public bool IsMirrored;
    public Element Element;

    /// <summary>
    /// Where the item's cell is, read when the shown items of a grid (stash tab, inventory, league window) were picked:
    /// those grids keep still, and reading it for every strip every frame walked the parents of hundreds of cells.
    /// </summary>
    public SharpDX.RectangleF CellRect;
    internal Element LiveCellElement;

    public readonly Entity Entity;
    public int ItemLevel;
    public readonly int LargestLink = 0;
    public readonly string Path;
    public readonly int Quality;
    public readonly int GemLevel;
    public string GemName;
    public readonly ItemRarity Rarity;
    public readonly List<string> UniqueNameCandidates = [];
    public ItemTypes ItemType;
    public ClusterJewelData ClusterJewelData;
    public readonly string CapturedMonsterName;

    // never null: items built from a name alone (an Inscribed Ultimatum reward) are priced by the same code as real ones
    public HashSet<string> FoulbornMods = [];

    /// <summary>
    /// Implicit and explicit mod lines of an identified unique (or a Valdo map), used to pick a unique's variant ("4 Flasks").
    /// Translating every mod is the costly part of reading a unique and only a few uniques need it (several lines left on
    /// poe.ninja), so the lines are read the first time they are asked for, which is while the item is priced.
    /// </summary>
    public List<string> ModTexts => _modTexts ??= ReadModTexts();

    private List<string> _modTexts;

    /// <summary>The mods the texts are read from, kept only for an item that may need them.</summary>
    private Mods _modsForTexts;

    private List<string> ReadModTexts()
    {
        var mods = _modsForTexts;
        _modsForTexts = null;
        if (mods == null) return [];
        try
        {
            return mods.ImplicitMods.Concat(mods.ExplicitMods)
                .Select(x => x?.Translation)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Set for an Inscribed Ultimatum once it is priced.</summary>
    public UltimatumDeal Ultimatum;

    /// <summary>The names an unidentified unique may be, split into lines that fit its ground label, and their scale; for the label size it was made for.</summary>
    public (float Width, float Height, float Size, string Text, float Ratio) GroundNameLayout;
    public readonly string GrantedPassiveName;
    public readonly int WombgiftLevel;

    /// <summary>Reading the item from the game failed half way: it has no type and no price, and must not be kept.</summary>
    public readonly bool ReadFailed;

    /// <summary>When the item was read, and when it was last seen in its cell or label (ticks): for the item caches.</summary>
    public long ReadAt;
    public long SeenAt;

    /// <summary>When the drop banner and sound were last decided for this item on the ground (ticks).</summary>
    public long DropCheckedAt;

    /// <summary>How often this ground item was read again because its stats were not there yet (cluster jewels).</summary>
    public int Rereads;

    /// <summary>The price data the item was priced with: it is priced again only when new data is loaded.</summary>
    public object PricedWith;
    internal bool[] PricedUnder;

    public MapData MapInfo { get; set; } =  new MapData();
    public CurrencyData CurrencyInfo { get; set; } =  new CurrencyData();
    public RelevantPriceData PriceData { get; set; } = new();

    public static void InitCustomItem(Main core)
    {
        Core = core;
    }

    public class MapData
    {
        public bool IsMap;
        public MapTypes MapType;
        public int MapTier;
        public MapOccupier Occupier { get; set; } = MapOccupier.None;
    }

    public class CurrencyData
    {
        public bool IsShard;
        public int StackSize = 1;
        public int MaxStackSize = 0;
    }

    public CustomItem()
    {
    }

    public CustomItem(NormalInventoryItem item) : this(item.Item, item)
    {
    }

    public CustomItem(BaseItemType baseItemType)
    {
        Path = baseItemType.Metadata ?? string.Empty;
        ClassName = baseItemType.ClassName ?? string.Empty;
        BaseName = Main.ToEnglishName(baseItemType.BaseName ?? string.Empty);
        // a type alone still knows its stack: a Chaos Shard is a twentieth of an orb, not a whole one
        CurrencyInfo.MaxStackSize = baseItemType.CurrencyInfo?.MaxStackSize ?? 0;
        CurrencyInfo.IsShard = IsShardName(BaseName);
        ComputeType(null);
    }

    /// <summary>Timeless splinters and emblems; a Timeless Jewel is a unique jewel.</summary>
    private static bool IsTimelessFragment(string baseName) =>
        baseName.StartsWith("Timeless ", StringComparison.Ordinal) &&
        (baseName.EndsWith(" Splinter", StringComparison.Ordinal) || baseName.EndsWith(" Emblem", StringComparison.Ordinal));

    private static bool IsShardName(string baseName) =>
        baseName.EndsWith(" Shard", StringComparison.Ordinal) ||
        baseName.EndsWith(" Fragment", StringComparison.Ordinal) ||
        baseName.EndsWith(" Splinter", StringComparison.Ordinal) ||
        baseName.StartsWith("Splinter of", StringComparison.Ordinal);

    public CustomItem(string uniqueName, ItemTypes type)
    {
        UniqueName = Main.ToEnglishName(uniqueName?.Replace('\x2019', '\x27'));
        ItemType = type;
        ClassName = "";
        BaseName = "";
        UniqueNameCandidates = [];
    }

    internal CustomItem(string gemName, int level, int quality, bool corrupted)
    {
        ItemType = ItemTypes.SkillGem;
        BaseName = GemName = gemName;
        ClassName = "Support Skill Gem";
        GemLevel = level;
        Quality = quality;
        IsIdentified = true;
        IsCorrupted = corrupted;
    }

    public CustomItem(Entity itemEntity, Element element)
    {
        try
        {
            if (element != null && element.Address != 0)
                Element = element;

            Path = itemEntity.Path;
            Entity = itemEntity;
            var baseItemType = Core.GameController.Files.BaseItemTypes.Translate(itemEntity.Path);
            ClassName = baseItemType?.ClassName ?? string.Empty;
            // every name read from the game goes through ToEnglishName: poe.ninja and the checks below only know English
            BaseName = Main.ToEnglishName(baseItemType?.BaseName ?? string.Empty);
            if (itemEntity.TryGetComponent<Quality>(out var quality))
            {
                Quality = quality.ItemQuality;
            }

            if (itemEntity.TryGetComponent<BrequelFruit>(out var wombgift))
            {
                WombgiftLevel = wombgift.Level;
            }

            if (itemEntity.TryGetComponent<SkillGem>(out var skillGem))
            {
                GemLevel = skillGem.Level;
                // the name of a transfigured gem ("Summon Chaos Golem of the Maelström", not ASCII in English either) is what
                // poe.ninja prices it by; one that could not be translated finds nothing and the base name is used instead
                GemName = Main.ToEnglishName(skillGem.GemEffect?.Name);
            }

            if (itemEntity.TryGetComponent<Base>(out var @base))
            {
                IsElder = @base.isElder;
                IsShaper = @base.isShaper;
                IsHunter = @base.isHunter;
                IsWarlord = @base.isWarlord;
                IsCrusader = @base.isCrusader;
                IsRedeemer = @base.isRedeemer;
                IsCorrupted = @base.isCorrupted;
                ItemLevel = @base.CurrencyItemLevel;
            }

            if (itemEntity.TryGetComponent<NecropolisCorpse>(out var corpse))
            {
                ItemLevel = corpse.Level;
            }

            if (itemEntity.TryGetComponent<Mods>(out var mods))
            {
                Rarity = mods.ItemRarity;
                IsIdentified = mods.Identified;
                ItemLevel = mods.ItemLevel;
                UniqueName = Main.ToEnglishName(mods.UniqueName?.Replace('\x2019', '\x27'));
                IsMirrored = mods.IsMirrored;
                CorruptionImplicitCount = IsCorrupted ? mods.ImplicitMods.Count : 0;
                if (!IsIdentified && Rarity == ItemRarity.Unique)
                {
                    var artPath = itemEntity.GetComponent<RenderItem>()?.ResourcePath;
                    if (artPath != null)
                    {
                        UniqueNameCandidates = (Core.UniqueArtMapping.GetValueOrDefault(artPath) ?? Enumerable.Empty<string>())
                            .Where(x => !x.StartsWith("Replica ", StringComparison.Ordinal) || x.StartsWith("Replica Dragonfang's Flight", StringComparison.Ordinal))
                            .ToList();
                    }
                }

                // only uniques can be Foulborn: other items skip reading every mod name.
                // A mod without a name (not read yet) must not throw: that would leave the whole item without a price
                if (Rarity == ItemRarity.Unique)
                {
                    FoulbornMods = mods.ExplicitMods.Where(x => x?.RawName?.StartsWith("MutatedUnique", StringComparison.Ordinal) == true)
                        .Select(x => x.Translation).Where(x => x != null).ToHashSet();
                }

                // only what the player can see: an unidentified item must not give away its rolls.
                // Only uniques use them (to pick a variant) and a Valdo map (its reward, "Foil Mageblood", is named in its
                // mods): they are read when asked for
                if (IsIdentified && Rarity == ItemRarity.Unique || BaseName == "Valdo Map")
                {
                    _modsForTexts = mods;
                }

                if (UniqueName == "Forbidden Flesh" ||
                    UniqueName == "Forbidden Flame")
                {
                    GrantedPassiveName = GetForbiddenJewelGrantedPassiveName(mods.ExplicitMods);
                }

                // the guardian or conqueror of a map is in its implicit stats; nothing else reads them
                if (itemEntity.HasComponent<MapKey>())
                {
                    var itemStats = GetGameStats(mods.ImplicitMods);
                    var elder = itemStats.GetValueOrDefault(GameStat.MapElderBossVariation);
                    var conqueror = itemStats.GetValueOrDefault(GameStat.MapContainsCitadel);

                    MapInfo.Occupier = elder switch
                    {
                        1 => MapOccupier.Enslaver,
                        2 => MapOccupier.Eradicator,
                        3 => MapOccupier.Constrictor,
                        4 => MapOccupier.Purifier,
                        _ => conqueror switch
                        {
                            1 => MapOccupier.Baran,
                            2 => MapOccupier.Veritania,
                            3 => MapOccupier.AlHezmin,
                            4 => MapOccupier.Drox,
                            _ => MapOccupier.None
                        }
                    };
                }
            }

            UniqueNameCandidates ??= [];

            if (itemEntity.TryGetComponent<Sockets>(out var sockets))
            {
                try
                {
                    LargestLink = sockets.LargestLinkSize;
                }
                catch
                {
                    // a broken socket read only costs the link count
                }
            }

            MapInfo.MapTier = itemEntity.TryGetComponent<MapKey>(out var map) ? map.Tier : 0;
            MapInfo.IsMap = MapInfo.MapTier > 0;

            if (Rarity != ItemRarity.Unique && MapInfo.IsMap)
            {
                MapInfo.MapType = MapTypes.None;

                foreach (var itemList in itemEntity.GetComponent<Mods>()?.ItemMods ?? [])
                {
                    if (itemList?.RawName == "InfectedMap")
                    {
                        MapInfo.MapType = MapTypes.Blighted;
                        break;
                    }
                    else if (itemList?.RawName == "UberInfectedMap__")
                    {
                        MapInfo.MapType = MapTypes.BlightRavaged;
                        break;
                    }
                }

                if (BaseName == "Valdo Map") MapInfo.MapType = MapTypes.Valdo;
            }

            if (itemEntity.TryGetComponent<Stack>(out var stack))
            {
                CurrencyInfo.StackSize = Math.Max(1, stack.Size);
                CurrencyInfo.MaxStackSize = stack.Info?.MaxStackSize ?? baseItemType?.CurrencyInfo?.MaxStackSize ?? 0;
                CurrencyInfo.IsShard = IsShardName(BaseName);
            }

            if (itemEntity.TryGetComponent<CapturedMonster>(out var capturedMonster))
            {
                CapturedMonsterName = Main.ToEnglishName(capturedMonster.MonsterVariety?.MonsterName);
            }

            ComputeType(itemEntity);
        }
        catch (Exception exception)
        {
            ReadFailed = true;
            if (Core.Settings.DebugSettings.EnableDebugLogging)
                Core.LogError($"i16xaNe.Ninja, CustomItem: {exception}");
        }

    }

    private void ComputeType(Entity itemEntity)
    {
        // sort items into types to use correct json data later from poe.ninja.
        // What the class and the path tell comes first: the checks by name below would catch a gem named "Essence Drain",
        // a card named "The Catalyst" or a Timeless Jewel
        if (ClassName is "Support Skill Gem" or "Active Skill Gem")
        {
            ItemType = ItemTypes.SkillGem;
        }
        else if (ClassName != "StackableCurrency" && Path.Contains("Metadata/Items/DivinationCards"))
        {
            // the Stacked Deck lies with the cards (DivinationCardDeck) but is currency, priced from the currency list
            ItemType = ItemTypes.DivinationCard;
        }
        else if (BaseName == "Valdo Map")
        {
            // whatever its rarity, a Valdo map is priced by the reward it holds, not by its random name
            ItemType = ItemTypes.Map;
            MapInfo.MapType = MapTypes.Valdo;
        }
        else if (Path.StartsWith("Metadata/Items/Currency/Runegraft", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.KalguuranRune;
        }
        else if (Path.StartsWith("Metadata/Items/MapFragments/", StringComparison.Ordinal) &&
                Path.EndsWith("AllflamePack", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.AllflameEmber;
        }
        else if (BaseName == "Imprinted Bestiary Orb")
        {
            ItemType = ItemTypes.Beast;
        }
        else if (ClassName == "MiscMapItem" &&
                 Path.StartsWith("Metadata/Items/MapFragments/Primordial/", StringComparison.Ordinal) &&
                 Path.EndsWith("Key", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.Invitation;
        }
        else if (ClassName == "MiscMapItem" && BaseName.StartsWith("Maven's Invitation", StringComparison.Ordinal))
        {
            // priced with the other invitations, by name, when poe.ninja lists them (it did not in Covens)
            ItemType = ItemTypes.Invitation;
        }
        else if (ClassName == "MiscMapItem" && Path == "Metadata/Items/Ultimatum/ItemisedTrial")
        {
            ItemType = ItemTypes.InscribedUltimatum;
        }
        else if (ClassName == "MapFragment" && Path.StartsWith("Metadata/Items/Scarabs/", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.Scarab;
        }
        else if (BaseName.EndsWith(" Ducat", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.Ducat;
        }
        else if (ClassName == "StackableCurrency" &&
                 !BaseName.StartsWith("Crescent Splinter", StringComparison.Ordinal) &&
                 !BaseName.StartsWith("Simulacrum", StringComparison.Ordinal) &&
                 !BaseName.EndsWith("Delirium Orb", StringComparison.Ordinal) &&
                 !BaseName.Contains("Essence") &&
                 !BaseName.EndsWith(" Oil", StringComparison.Ordinal) &&
                 !BaseName.Contains("Tattoo ") &&
                 !BaseName.StartsWith("Omen of ", StringComparison.Ordinal) &&
                 !BaseName.EndsWith("Artifact", StringComparison.Ordinal) &&
                 !BaseName.Contains("Astragali") &&
                 !BaseName.Contains("Burial Medallion") &&
                 !BaseName.Contains("Scrap Metal") &&
                 !BaseName.Contains("Exotic Coinage") &&
                 !BaseName.Contains("Remnant of") &&
                 !BaseName.Contains("Timeless ") &&
                 BaseName != "Prophecy" &&
                 BaseName != "Charged Compass" &&
                 !BaseName.EndsWith(" Fossil", StringComparison.Ordinal) &&
                 !BaseName.StartsWith("Splinter of ", StringComparison.Ordinal) &&
                 !BaseName.EndsWith(" Catalyst", StringComparison.Ordinal) &&
                 BaseName != "Valdo's Puzzle Box" &&
                 !BaseName.StartsWith("Coin of", StringComparison.Ordinal) &&
                 !BaseName.EndsWith(" Astrolabe", StringComparison.Ordinal) &&
                 !BaseName.StartsWith("Vial ", StringComparison.Ordinal) &&
                 !BaseName.StartsWith("Memory of ", StringComparison.OrdinalIgnoreCase))
        {
            ItemType = ItemTypes.Currency;
        }
        else if (BaseName.EndsWith(" Astrolabe", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.Astrolabe;
        }
        else if (BaseName.StartsWith("Coin of", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.DjinnCoin;
        }
        else if (ClassName == "BrequelFruit")
        {
            ItemType = ItemTypes.Wombgift;
        }
        else if (BaseName.EndsWith(" Catalyst", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.Catalyst;
        }
        else if (BaseName.Contains("Astragali") || BaseName.Contains("Burial Medallion") || BaseName.Contains("Scrap Metal") || BaseName.Contains("Exotic Coinage"))
        {
            ItemType = ItemTypes.Artifact;
        }
        else if (BaseName.EndsWith(" Oil", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.Oil;
        }
        else if (BaseName.Contains("Tattoo "))
        {
            ItemType = ItemTypes.Tattoo;
        }
        else if (BaseName.StartsWith("Omen of ", StringComparison.Ordinal))
        {
            // "Omen of ...": the "Omen Wand" base of Apep's Rage is a weapon
            ItemType = ItemTypes.Omen;
        }
        else if (ClassName == "StackableCurrency" && (BaseName.Contains("Essence") || BaseName.Contains("Remnant of")))
        {
            ItemType = ItemTypes.Essence;
        }
        // a unique on a fragment base (the Curio uniques on "Primordial Fragment") is priced as the unique it is, below
        else if (ClassName == "MapFragment" && Rarity != ItemRarity.Unique || IsTimelessFragment(BaseName) || BaseName.StartsWith("Simulacrum", StringComparison.Ordinal) ||
                 ClassName == "StackableCurrency" && BaseName.StartsWith("Splinter of ", StringComparison.Ordinal) ||
                 BaseName.StartsWith("Crescent Splinter", StringComparison.Ordinal) ||
                 ClassName == "VaultKey" ||
                 BaseName == "Valdo's Puzzle Box" || 
                 BaseName.StartsWith("Memory of ", StringComparison.OrdinalIgnoreCase))
        {
            ItemType = ItemTypes.Fragment;
        }
        else if (MapInfo.IsMap && Rarity != ItemRarity.Unique)
        {
            ItemType = ItemTypes.Map;
        }
        else if (BaseName.EndsWith(" Fossil", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.Fossil;
        }
        else if (ClassName == "DelveStackableSocketableCurrency")
        {
            ItemType = ItemTypes.Resonator;
        }
        else if (ClassName is "Incubator" or "IncubatorStackable")
        {
            ItemType = ItemTypes.Incubator;
        }
        else if (BaseName.EndsWith("Delirium Orb", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.DeliriumOrbs;
        }
        else if (BaseName.StartsWith("Vial ", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.Vials;
        }
        else if (Rarity != ItemRarity.Unique && BaseName is
                     "Large Cluster Jewel" or
                     "Medium Cluster Jewel" or
                     "Small Cluster Jewel")
        {
            ItemType = ItemTypes.ClusterJewel;
            ClusterJewelData = ReadClusterJewel(itemEntity);
        }
        else if (Rarity != ItemRarity.Unique && !IsMirrored && !IsCorrupted)
        {
            ItemType = ItemTypes.BaseType;
        }
        else
        {
            switch (Rarity) // Unique information
            {
                case ItemRarity.Unique when ClassName is "Amulet" or "Ring" or "Belt":
                    ItemType = ItemTypes.UniqueAccessory;
                    break;
                case ItemRarity.Unique when itemEntity?.HasComponent<Armour>() == true || ClassName == "Quiver":
                    ItemType = ItemTypes.UniqueArmour;
                    break;
                case ItemRarity.Unique when itemEntity?.HasComponent<Flask>() == true:
                    ItemType = ItemTypes.UniqueFlask;
                    break;
                case ItemRarity.Unique when ClassName is "Jewel" or "AbyssJewel":
                    ItemType = ItemTypes.UniqueJewel;
                    break;
                case ItemRarity.Unique when MapInfo.IsMap:
                    ItemType = ItemTypes.UniqueMap;
                    break;
                case ItemRarity.Unique when itemEntity?.HasComponent<Weapon>() == true:
                    ItemType = ItemTypes.UniqueWeapon;
                    break;
                case ItemRarity.Unique:
                    // a base none of the above knows (Curio uniques, new jewel bases such as Vaal Aspect): the unique list
                    // that has its name, or the name of what an unidentified one can be, decides
                    ItemType = Core?.FindUniqueType(UniqueName) ??
                               UniqueNameCandidates.Select(name => Core?.FindUniqueType(name)).FirstOrDefault(type => type != null) ??
                               ItemTypes.None;
                    break;
            }
        }
    }

    private const string ClusterNamePrefix = "Added Small Passive Skills grant:";
    private static readonly System.Text.RegularExpressions.Regex ClusterPassiveCount =
        new(@"^Adds (\d+) Passive Skills", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex TextTags =
        new(@"<[^>]*>\{|\}|\r", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// What poe.ninja prices a cluster jewel by: the text of its small passives ("12% increased Fire Damage"; two of them
    /// joined by ", ") and how many passives it adds. Both are enchantments. Every source is tried, and none may throw:
    /// a failed read used to leave the jewel without any type and price.
    /// </summary>
    private static ClusterJewelData ReadClusterJewel(Entity itemEntity)
    {
        Mods mods = null;
        try
        {
            mods = itemEntity?.GetComponent<Mods>();
        }
        catch
        {
            // the lines below cope without
        }

        // the enchantment text, as lines: ExileApi hands it out as a list, an entry may hold several lines
        var lines = new List<string>();
        void AddLines(IEnumerable<string> texts)
        {
            if (texts == null) return;
            foreach (var text in texts)
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                lines.AddRange(TextTags.Replace(text, "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0));
            }
        }

        try { AddLines(mods?.EnchantedStats); } catch { /* the mods below */ }
        if (!lines.Any(x => x.StartsWith(ClusterNamePrefix, StringComparison.OrdinalIgnoreCase)))
        {
            try { AddLines(mods?.EnchantedMods?.Select(x => x?.Translation)); } catch { /* nothing more to read */ }
        }

        var names = lines
            .Where(x => x.StartsWith(ClusterNamePrefix, StringComparison.OrdinalIgnoreCase))
            .Select(x => x[ClusterNamePrefix.Length..].Trim())
            .Where(x => x.Length > 0)
            .Distinct()
            .ToList();
        var name = names.Count > 0 ? string.Join(", ", names) : null;

        // the number of passives and their kind: the local stats, then the stats of the mods; the count also from
        // the "Adds 8 Passive Skills" line
        var count = 0;
        var index = -1;
        try
        {
            var local = itemEntity?.GetComponent<LocalStats>()?.StatDictionary;
            count = local?.GetValueOrDefault(ClusterJewelPassiveCountStat) ?? 0;
            if (local != null && local.TryGetValue(ClusterJewelKindStat, out var kind)) index = kind;
        }
        catch
        {
            // the next source
        }

        if ((count <= 0 || index < 0) && mods != null)
        {
            try
            {
                var allMods = (mods.EnchantedMods ?? []).Concat(mods.ImplicitMods ?? []).Where(x => x != null);
                var stats = GetGameStats(allMods);
                if (count <= 0) count = stats.GetValueOrDefault(ClusterJewelPassiveCountStat);
                if (index < 0 && stats.TryGetValue(ClusterJewelKindStat, out var kind)) index = kind;
            }
            catch
            {
                // the next source
            }
        }

        // ExileApi 330 has no text for the kind: the name the game showed for it once is used
        if (name == null && index >= 0) name = Core?.LearnedClusterName(BaseNameOf(itemEntity), index);

        if (count <= 0)
        {
            foreach (var line in lines)
            {
                var match = ClusterPassiveCount.Match(line);
                if (match.Success && int.TryParse(match.Groups[1].ValueSpan, out var parsed))
                {
                    count = parsed;
                    break;
                }
            }
        }

        return new ClusterJewelData(name, count, index);
    }

    private static string BaseNameOf(Entity itemEntity)
    {
        try
        {
            return Main.ToEnglishName(Core?.GameController.Files.BaseItemTypes.Translate(itemEntity?.Path)?.BaseName ?? "");
        }
        catch
        {
            return "";
        }
    }

    // Forbidden Flame/Flesh's mod stat value is the passive id that it grants
    private static string GetForbiddenJewelGrantedPassiveName(IEnumerable<ItemMod> mods)
    {
        foreach (var mod in mods)
        {
            var statNames = mod.ModRecord?.StatNames;
            if (statNames == null) continue;

            for (var i = 0; i < statNames.Length && i < mod.Values.Count; i++)
            {
                var stat = statNames[i]?.MatchingStat;
                if (stat != ForbiddenFlameNotableStat && stat != ForbiddenFleshNotableStat) continue;

                // The hash is stored as a signed 16 bit value, so node ids above 32767 arrive negative
                // (61355 reads as -4181). Mask it back into the unsigned id space before looking up.
                var name = Core.GameController.Files.PassiveSkills
                    .GetPassiveSkillByPassiveId(mod.Values[i] & 0xFFFF)?.Name;
                if (!string.IsNullOrEmpty(name)) return name;
            }
        }

        return null;
    }

    public static Dictionary<GameStat, int> GetGameStats(IEnumerable<ItemMod> mods)
    {
        var stats = new Dictionary<GameStat, int>();

        foreach (var mod in mods)
        {
            var statNames = mod.ModRecord?.StatNames;
            if (statNames == null || mod.Values == null) continue;

            // a mod may carry fewer values than stat names, and a stat name may be missing
            for (var i = 0; i < statNames.Length && i < mod.Values.Count; i++)
            {
                if (statNames[i] is not { } statName) continue;
                var stat = statName.MatchingStat;
                stats[stat] = stats.GetValueOrDefault(stat) + mod.Values[i];
            }
        }

        return stats;
    }

    /// <summary>
    /// The name for the player to read, in the language of the game client
    /// </summary>
    public override string ToString()
    {
        return Main.ToLocalName(string.IsNullOrWhiteSpace(UniqueName) ? BaseName : UniqueName);
    }
}

/// <summary>What poe.ninja says about an item: its price in chaos (a range for an unidentified unique), and how the price moved.</summary>
public class RelevantPriceData
{
    public double MinChaosValue { get; set; }
    public double MaxChaosValue { get; set; }
    public double ChangeInLast7Days { get; set; }
    public List<float?> ChangeSparkline7Days { get; set; } = [];

    /// <summary>Expedition gamble: the prices of the uniques the base may turn into.</summary>
    public List<double> ItemBasePrices { get; set; } = [];
    public string DetailsId { get; set; }

    internal void ResetMarketPrice()
    {
        MinChaosValue = 0;
        MaxChaosValue = 0;
        ChangeInLast7Days = 0;
        ChangeSparkline7Days = [];
        DetailsId = null;
    }
}
