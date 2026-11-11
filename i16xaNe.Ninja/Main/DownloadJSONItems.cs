using Newtonsoft.Json;
using i16xaNe.Ninja.API.PoeNinja;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace i16xaNe.Ninja;

public partial class Main
{
    private const string CurrencyUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Currency";
    private const string FragmentsUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Fragment";
    private const string DivinationCardsUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=DivinationCard";
    private const string EssencesUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Essence";
    private const string ResonatorsUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Resonator";
    private const string FossilsUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Fossil";
    private const string ScarabsUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Scarab";
    private const string OilUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Oil";
    private const string DeliriumOrbUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=DeliriumOrb";
    private const string ArtifactsUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Artifact";
    private const string TattooUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Tattoo";
    private const string OmenUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Omen";
    private const string KalguuranRunesUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Runegraft";
    private const string AllflameEmbersUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=AllflameEmber";
    private const string DjinnCoinsUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=DjinnCoin";
    private const string AstrolabeUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Astrolabe";
    private const string DucatUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type=Ducat";

    private const string InvitationUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=Invitation";
    private const string UniqueAccessoriesUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=UniqueAccessory";
    private const string UniqueArmoursUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=UniqueArmour";
    private const string UniqueFlasksUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=UniqueFlask";
    private const string UniqueJewelsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=UniqueJewel";
    private const string ForbiddenJewelsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=ForbiddenJewel";
    private const string UniqueMapsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=UniqueMap";
    private const string UniqueWeaponsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=UniqueWeapon";
    private const string WhiteMapsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=Map";
    private const string BlightedMapsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=BlightedMap";
    private const string BlightRavagedMapsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=BlightRavagedMap";
    private const string ValdoMapsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=ValdoMap";
    private const string IncubatorsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=Incubator";
    private const string WombgiftsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=Wombgift";
    private const string SkillGemsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=SkillGem";
    private const string ClusterJewelsUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=ClusterJewel";
    private const string BeastUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=Beast";
    private const string VialUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=Vial";
    private const string BaseTypeUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type=BaseType";

    private class LeagueMetadata
    {
        public DateTime LastLoadTime { get; set; }
    }

    private readonly object _reloadLock = new();

    /// <summary>A reload asked for while another one runs: it runs right after, so a league switch is never lost.</summary>
    private (string League, bool Force)? _pendingReload;

    private void StartDataReload(string league, bool forceRefresh)
    {
        lock (_reloadLock)
        {
            if (_updating != 0)
            {
                // the newest request wins, and a forced one stays forced
                _pendingReload = (league, forceRefresh || _pendingReload is { Force: true } && _pendingReload.Value.League == league);
                LogMessage($"Prices for {league} will load after the current update", 5);
                return;
            }

            _updating = 1;
        }

        LogMessage($"Getting data for {league}", 5);
        Task.Run(async () =>
        {
            try
            {
                await ReloadData(league, forceRefresh);
            }
            catch (Exception ex)
            {
                LogError($"Price update for {league} failed: {ex.Message}");
            }
            finally
            {
                (string League, bool Force)? next;
                lock (_reloadLock)
                {
                    next = _pendingReload;
                    _pendingReload = null;
                    _updating = 0;
                }

                if (next is { } request) StartDataReload(request.League, request.Force);
            }
        });
    }

    private async Task ReloadData(string league, bool forceRefresh)
    {
        LogMessage("Gathering Data from Poe.Ninja.", 5);

        var newData = new CollectiveApiData();
        var tryWebFirst = forceRefresh;
        var metadataPath = Path.Join(NinjaDirectory, league, "meta.json");
        if (!tryWebFirst && Settings.DataSourceSettings.AutoReload)
        {
            tryWebFirst = await IsLocalCacheStale(metadataPath);
        }

        await LoadData<CurrencyOverviewData.RootObject>("Currency2.json", CurrencyUrl, league, tryWebFirst, t => newData.Currency = t);
        await LoadData<CurrencyOverviewData.RootObject>("DivinationCards2.json", DivinationCardsUrl, league, tryWebFirst, t => newData.DivinationCards = t);
        await LoadData<CurrencyOverviewData.RootObject>("Essences2.json", EssencesUrl, league, tryWebFirst, t => newData.Essences = t);
        await LoadData<CurrencyOverviewData.RootObject>("Fragments2.json", FragmentsUrl, league, tryWebFirst, t => newData.Fragments = t);
        await LoadData<CurrencyOverviewData.RootObject>("Resonators2.json", ResonatorsUrl, league, tryWebFirst, t => newData.Resonators = t);
        await LoadData<CurrencyOverviewData.RootObject>("Fossils2.json", FossilsUrl, league, tryWebFirst, t => newData.Fossils = t);
        await LoadData<CurrencyOverviewData.RootObject>("Oils2.json", OilUrl, league, tryWebFirst, t => newData.Oils = t);
        await LoadData<CurrencyOverviewData.RootObject>("Scarabs2.json", ScarabsUrl, league, tryWebFirst, t => newData.Scarabs = t);
        await LoadData<CurrencyOverviewData.RootObject>("DeliriumOrbs2.json", DeliriumOrbUrl, league, tryWebFirst, t => newData.DeliriumOrb = t);
        await LoadData<CurrencyOverviewData.RootObject>("Artifacts2.json", ArtifactsUrl, league, tryWebFirst, t => newData.Artifacts = t);
        await LoadData<CurrencyOverviewData.RootObject>("Tattoos2.json", TattooUrl, league, tryWebFirst, t => newData.Tattoos = t);
        await LoadData<CurrencyOverviewData.RootObject>("Omens2.json", OmenUrl, league, tryWebFirst, t => newData.Omens = t);
        await LoadData<CurrencyOverviewData.RootObject>("KalguuranRunes2.json", KalguuranRunesUrl, league, tryWebFirst, t => newData.KalguuranRunes = t);
        await LoadData<CurrencyOverviewData.RootObject>("AllflameEmbers2.json", AllflameEmbersUrl, league, tryWebFirst, t => newData.AllflameEmbers = t);
        await LoadData<CurrencyOverviewData.RootObject>("DjinnCoinsUrl2.json", DjinnCoinsUrl, league, tryWebFirst, t => newData.DjinnCoins = t);
        await LoadData<CurrencyOverviewData.RootObject>("Astrolabe2.json", AstrolabeUrl, league, tryWebFirst, t => newData.Astrolabe = t);
        await LoadData<CurrencyOverviewData.RootObject>("Ducats.json", DucatUrl, league, tryWebFirst, t => newData.Ducats = t);


        await LoadData<StashOverview>("Invitations.json", InvitationUrl, league, tryWebFirst, t => newData.Invitations = t);
        await LoadData<StashOverview>("Vials.json", VialUrl, league, tryWebFirst, t => newData.Vials = t);
        await LoadData<StashOverview>("Incubators.json", IncubatorsUrl, league, tryWebFirst, t => newData.Incubators = t);
        await LoadData<StashOverview>("Wombgifts.json", WombgiftsUrl, league, tryWebFirst, t => newData.Wombgifts = t);
        await LoadData<StashOverview>("SkillGems.json", SkillGemsUrl, league, tryWebFirst, t => newData.SkillGems = t);
        await LoadData<StashOverview>("ClusterJewels.json", ClusterJewelsUrl, league, tryWebFirst, t => newData.ClusterJewels = t);
        await LoadData<StashOverview>("Beasts.json", BeastUrl, league, tryWebFirst, t => newData.Beasts = t);
        await LoadData<StashOverview>("UniqueAccessories.json", UniqueAccessoriesUrl, league, tryWebFirst, t => newData.UniqueAccessories = t);
        await LoadData<StashOverview>("UniqueArmours.json", UniqueArmoursUrl, league, tryWebFirst, t => newData.UniqueArmours = t);
        await LoadData<StashOverview>("UniqueFlasks.json", UniqueFlasksUrl, league, tryWebFirst, t => newData.UniqueFlasks = t);
        await LoadData<StashOverview>("UniqueJewels.json", UniqueJewelsUrl, league, tryWebFirst, t => newData.UniqueJewels = t);
        await LoadData<StashOverview>("ForbiddenJewels.json", ForbiddenJewelsUrl, league, tryWebFirst, t => newData.ForbiddenJewels = t);
        await LoadData<StashOverview>("UniqueMaps.json", UniqueMapsUrl, league, tryWebFirst, t => newData.UniqueMaps = t);
        await LoadData<StashOverview>("UniqueWeapons.json", UniqueWeaponsUrl, league, tryWebFirst, t => newData.UniqueWeapons = t);
        await LoadData<StashOverview>("WhiteMaps.json", WhiteMapsUrl, league, tryWebFirst, t => newData.WhiteMaps = t);
        await LoadData<StashOverview>("BlightedMaps.json", BlightedMapsUrl, league, tryWebFirst, t => newData.BlightedMaps = t);
        await LoadData<StashOverview>("BlightRavagedMaps.json", BlightRavagedMapsUrl, league, tryWebFirst, t => newData.BlightRavagedMaps = t);
        await LoadData<StashOverview>("ValdoMaps.json", ValdoMapsUrl, league, tryWebFirst, t => newData.ValdoMaps = t);
        await LoadData<StashOverview>("BaseTypes.json", BaseTypeUrl, league, tryWebFirst, t => newData.BaseType = t);


        try
        {
            new FileInfo(metadataPath).Directory?.Create();
            await File.WriteAllTextAsync(metadataPath, JsonConvert.SerializeObject(new LeagueMetadata { LastLoadTime = DateTime.UtcNow }));
        }
        catch (Exception ex)
        {
            // only the next start's freshness check needs it
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"Unable to save {metadataPath}: {ex.Message}");
        }

        LogMessage("Finished Gathering Data from Poe.Ninja.", 5);
        RemoveUnlikelyItems(newData);
        newData.BuildIndex();

        // a newer request for another league is waiting: these prices are already stale, it publishes its own
        lock (_reloadLock)
        {
            if (_pendingReload is { } pending && pending.League != league) return;
        }

        CollectedData = newData;
        LogMessage("Updated CollectedData.", 5);
    }

    private static void RemoveUnlikelyItems(CollectiveApiData data)
    {
        foreach (var overview in new[] { data.UniqueAccessories, data.UniqueArmours, data.UniqueFlasks, data.UniqueJewels, data.UniqueWeapons })
        {
            overview.Lines?.RemoveAll(x => x?.DetailsId?.Contains("-relic") == true);
        }
    }

    private async Task<bool> IsLocalCacheStale(string metadataPath)
    {
        if (!File.Exists(metadataPath))
        {
            return true;
        }

        try
        {
            var metadata = JsonConvert.DeserializeObject<LeagueMetadata>(await File.ReadAllTextAsync(metadataPath));
            return metadata == null || DateTime.UtcNow - metadata.LastLoadTime > TimeSpan.FromMinutes(Settings.DataSourceSettings.ReloadPeriod);
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging)
            {
                LogError($"Metadata loading failed: {ex}");
            }

            return true;
        }
    }

    /// <summary>
    /// Loads one overview: from poe.ninja first when the saved copy is stale, otherwise from the saved copy, each one the
    /// fallback of the other. When both fail the empty default stays, so one missing list never stops the rest.
    /// </summary>
    private async Task LoadData<T>(string fileName, string url, string league, bool tryWebFirst, Action<T> dataAction) where T : class
    {
        var backupFile = Path.Join(NinjaDirectory, league, fileName);
        if (tryWebFirst && await LoadDataFromWeb(fileName, url, league, dataAction, backupFile)) return;
        if (await LoadDataFromBackup(fileName, dataAction, backupFile)) return;
        if (!tryWebFirst) await LoadDataFromWeb(fileName, url, league, dataAction, backupFile);
    }

    private async Task<bool> LoadDataFromBackup<T>(string fileName, Action<T> dataAction, string backupFile) where T : class
    {
        if (!File.Exists(backupFile))
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"No backup for {fileName}");
            return false;
        }

        try
        {
            if (JsonConvert.DeserializeObject<T>(await File.ReadAllTextAsync(backupFile)) is not { } data) return false;
            dataAction(data);
            return true;
        }
        catch (Exception backupEx)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"{fileName} backup data load failed: {backupEx}");
            return false;
        }
    }

    private async Task<bool> LoadDataFromWeb<T>(string fileName, string url, string league, Action<T> dataAction, string backupFile) where T : class
    {
        string text;
        T data;
        try
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogMessage($"Downloading {fileName}");
            text = await Utils.DownloadFromUrl(string.Format(url, Uri.EscapeDataString(league)));
            // an empty answer is a failed download: it must neither replace the prices nor the saved copy
            if (JsonConvert.DeserializeObject<T>(text) is not { } parsed) return false;
            data = parsed;
            if (Settings.DebugSettings.EnableDebugLogging) LogMessage($"{fileName} downloaded");
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"{fileName} fresh data download failed: {ex}");
            return false;
        }

        try
        {
            // the answer is saved as it came: nothing to write again, and nothing the plugin does not read is lost
            Directory.CreateDirectory(Path.GetDirectoryName(backupFile)!);
            var temporary = backupFile + ".part";
            await File.WriteAllTextAsync(temporary, text);
            File.Move(temporary, backupFile, true);
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"{fileName} save failed: {ex}");
        }

        dataAction(data);
        return true;
    }
}
