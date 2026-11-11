using i16xaNe.Ninja.API.PoeNinja;
using System.Collections.Generic;

namespace i16xaNe.Ninja;

public class CollectiveApiData
{
    public CurrencyOverviewData.RootObject Currency { get; set; } = new();
    public CurrencyOverviewData.RootObject DivinationCards { get; set; } = new();
    public CurrencyOverviewData.RootObject Essences { get; set; } = new();
    public CurrencyOverviewData.RootObject Fragments { get; set; } = new();
    public CurrencyOverviewData.RootObject Resonators { get; set; } = new();
    public CurrencyOverviewData.RootObject Fossils { get; set; } = new();
    public CurrencyOverviewData.RootObject Scarabs { get; set; } = new();
    public CurrencyOverviewData.RootObject Oils { get; set; } = new();
    public CurrencyOverviewData.RootObject DeliriumOrb { get; set; } = new();
    public CurrencyOverviewData.RootObject Artifacts { get; set; } = new();
    public CurrencyOverviewData.RootObject Tattoos { get; set; } = new();
    public CurrencyOverviewData.RootObject Omens { get; set; } = new();
    public CurrencyOverviewData.RootObject KalguuranRunes { get; set; } = new();
    public CurrencyOverviewData.RootObject AllflameEmbers { get; set; } = new();
    public CurrencyOverviewData.RootObject DjinnCoins { get; set; } = new();
    public CurrencyOverviewData.RootObject Astrolabe { get; set; } = new();
    public CurrencyOverviewData.RootObject Ducats { get; set; } = new();

    public StashOverview Invitations { get; set; } = new();
    public StashOverview Vials { get; set; } = new();
    public StashOverview Incubators { get; set; } = new();
    public StashOverview Wombgifts { get; set; } = new();
    public StashOverview UniqueAccessories { get; set; } = new();
    public StashOverview UniqueArmours { get; set; } = new();
    public StashOverview UniqueFlasks { get; set; } = new();
    public StashOverview UniqueJewels { get; set; } = new();
    public StashOverview ForbiddenJewels { get; set; } = new();
    public StashOverview UniqueMaps { get; set; } = new();
    public StashOverview UniqueWeapons { get; set; } = new();
    public StashOverview WhiteMaps { get; set; } = new();
    public StashOverview BlightedMaps { get; set; } = new();
    public StashOverview BlightRavagedMaps { get; set; } = new();
    public StashOverview ValdoMaps { get; set; } = new();
    public StashOverview SkillGems { get; set; } = new();
    public StashOverview Beasts { get; set; } = new();
    public StashOverview ClusterJewels { get; set; } = new();
    public StashOverview BaseType { get; set; } = new();

    private IEnumerable<CurrencyOverviewData.RootObject> ExchangeOverviews =>
    [
        Currency, DivinationCards, Essences, Fragments, Resonators, Fossils, Scarabs, Oils, DeliriumOrb, Artifacts, Tattoos, Omens,
        KalguuranRunes, AllflameEmbers, DjinnCoins, Astrolabe, Ducats,
    ];

    private IEnumerable<StashOverview> ItemOverviews =>
    [
        Invitations, Vials, Incubators, Wombgifts, UniqueAccessories, UniqueArmours, UniqueFlasks, UniqueJewels, ForbiddenJewels, UniqueMaps,
        UniqueWeapons, WhiteMaps, BlightedMaps, BlightRavagedMaps, ValdoMaps, SkillGems, Beasts, ClusterJewels, BaseType,
    ];

    /// <summary>
    /// Builds every lookup table on the loading thread, before the data is published: the render thread and the
    /// drop handlers then only read finished tables.
    /// </summary>
    public void BuildIndex()
    {
        foreach (var overview in ExchangeOverviews) overview?.BuildIndex();
        foreach (var overview in ItemOverviews) overview?.BuildIndex();
    }
}
