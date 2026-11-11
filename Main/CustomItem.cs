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

public record ClusterJewelData(string Name, int PassiveCount);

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

    /// <summary>Implicit and explicit mod lines of an identified item, used to pick a unique's variant ("4 Flasks").</summary>
    public readonly List<string> ModTexts = [];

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

    /// <summary>The price data the item was priced with: it is priced again only when new data is loaded.</summary>
    public object PricedWith;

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
        Path = baseItemType.Metadata;
        ClassName = baseItemType.ClassName ?? string.Empty;
        BaseName = Main.ToEnglishName(baseItemType.BaseName ?? string.Empty);
        // a type alone still knows its stack: a Chaos Shard is a twentieth of an orb, not a whole one
        CurrencyInfo.MaxStackSize = baseItemType.CurrencyInfo?.MaxStackSize ?? 0;
        CurrencyInfo.IsShard = IsShardName(BaseName);
        ComputeType(null);
    }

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
                GemName = Main.ToEnglishName(skillGem.GemEffect?.Name);
                // a gem name that could not be translated is useless for the lookup, the base name is used instead
                if (!string.IsNullOrEmpty(GemName) && !Main.IsAsciiName(GemName)) GemName = null;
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

                FoulbornMods = mods.ExplicitMods.Where(x => x.RawName.StartsWith("MutatedUnique", StringComparison.Ordinal)).Select(x => x.Translation).ToHashSet();

                // only what the player can see: an unidentified item must not give away its rolls.
                // Only uniques use them (to pick a variant), so other items skip translating every mod
                if (IsIdentified && Rarity == ItemRarity.Unique)
                {
                    ModTexts = mods.ImplicitMods.Concat(mods.ExplicitMods)
                        .Select(x => x.Translation)
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .ToList();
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

                foreach (var itemList in itemEntity.GetComponent<Mods>().ItemMods)
                {
                    if (itemList.RawName == "InfectedMap")
                    {
                        MapInfo.MapType = MapTypes.Blighted;
                        break;
                    }
                    else if (itemList.RawName == "UberInfectedMap__")
                    {
                        MapInfo.MapType = MapTypes.BlightRavaged;
                        break;
                    }
                }

                if (BaseName == "Valdo Map") MapInfo.MapType = MapTypes.Valdo;
            }

            if (itemEntity.TryGetComponent<Stack>(out var stack))
            {
                CurrencyInfo.StackSize = stack.Size;
                CurrencyInfo.MaxStackSize = stack.Info.MaxStackSize;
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
        // sort items into types to use correct json data later from poe.ninja
        // This might need tweaking since if this catches anything other than currency.
        if (Path.StartsWith("Metadata/Items/Currency/Runegraft", StringComparison.Ordinal))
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
                 !BaseName.StartsWith("Omen ", StringComparison.Ordinal) &&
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
        else if (BaseName.StartsWith("Omen ", StringComparison.Ordinal))
        {
            ItemType = ItemTypes.Omen;
        }
        else if (Path.Contains("Metadata/Items/DivinationCards"))
        {
            ItemType = ItemTypes.DivinationCard;
        }
        else if (BaseName.Contains("Essence") || BaseName.Contains("Remnant of"))
        {
            ItemType = ItemTypes.Essence;
        }
        else if (ClassName == "MapFragment" || BaseName.Contains("Timeless ") || BaseName.StartsWith("Simulacrum", StringComparison.Ordinal) ||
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
        else if (ClassName is "Support Skill Gem" or "Active Skill Gem")
        {
            ItemType = ItemTypes.SkillGem;
        }
        else if (Rarity != ItemRarity.Unique && BaseName is
                     "Large Cluster Jewel" or
                     "Medium Cluster Jewel" or
                     "Small Cluster Jewel")
        {
            ItemType = ItemTypes.ClusterJewel;
            var passiveCount = itemEntity?.GetComponent<LocalStats>()?.StatDictionary.GetValueOrDefault(ClusterJewelPassiveCountStat) ?? 0;
            const string namePrefix = "Added Small Passive Skills grant: ";
            var name = itemEntity?.GetComponent<Mods>()?.EnchantedStats.FirstOrDefault(x => x.StartsWith(namePrefix, StringComparison.Ordinal))?.Replace(namePrefix, null).Replace("\n", ", ");
            ClusterJewelData = new ClusterJewelData(name, passiveCount);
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
            }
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
}
