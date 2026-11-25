using Newtonsoft.Json;
using i16xaNe.Ninja.API.PoeNinja;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace i16xaNe.Ninja;

/// <summary>
/// Loading the poe.ninja price lists: from poe.ninja when the saved copies are older than the reload period (or a reload is
/// forced), otherwise from the copies saved in NinjaData/&lt;league&gt;. Runs on a background task and publishes the finished
/// data in one assignment.
/// </summary>
public partial class Main
{
    private const string ExchangeUrl = "https://poe.ninja/poe1/api/economy/exchange/current/overview?league={0}&type={1}";
    private const string ItemUrl = "https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={0}&type={1}";

    /// <summary>Requests to poe.ninja and reads of saved copies that run at the same time.</summary>
    private const int ParallelLoads = 4;

    // every price list: the file it is saved as, its poe.ninja type, and where it goes
    private static readonly (string File, string Type, Action<CollectiveApiData, CurrencyOverviewData.RootObject> Set)[] ExchangeOverviews =
    [
        ("Currency2.json", "Currency", (d, x) => d.Currency = x),
        ("DivinationCards2.json", "DivinationCard", (d, x) => d.DivinationCards = x),
        ("Essences2.json", "Essence", (d, x) => d.Essences = x),
        ("Fragments2.json", "Fragment", (d, x) => d.Fragments = x),
        ("Resonators2.json", "Resonator", (d, x) => d.Resonators = x),
        ("Fossils2.json", "Fossil", (d, x) => d.Fossils = x),
        ("Oils2.json", "Oil", (d, x) => d.Oils = x),
        ("Scarabs2.json", "Scarab", (d, x) => d.Scarabs = x),
        ("DeliriumOrbs2.json", "DeliriumOrb", (d, x) => d.DeliriumOrb = x),
        ("Artifacts2.json", "Artifact", (d, x) => d.Artifacts = x),
        ("Tattoos2.json", "Tattoo", (d, x) => d.Tattoos = x),
        ("Omens2.json", "Omen", (d, x) => d.Omens = x),
        ("KalguuranRunes2.json", "Runegraft", (d, x) => d.KalguuranRunes = x),
        ("AllflameEmbers2.json", "AllflameEmber", (d, x) => d.AllflameEmbers = x),
        ("DjinnCoinsUrl2.json", "DjinnCoin", (d, x) => d.DjinnCoins = x),
        ("Astrolabe2.json", "Astrolabe", (d, x) => d.Astrolabe = x),
        ("Ducats.json", "Ducat", (d, x) => d.Ducats = x),
    ];

    private static readonly (string File, string Type, Action<CollectiveApiData, StashOverview> Set)[] ItemOverviews =
    [
        ("Invitations.json", "Invitation", (d, x) => d.Invitations = x),
        ("Vials.json", "Vial", (d, x) => d.Vials = x),
        ("Incubators.json", "Incubator", (d, x) => d.Incubators = x),
        ("Wombgifts.json", "Wombgift", (d, x) => d.Wombgifts = x),
        ("SkillGems.json", "SkillGem", (d, x) => d.SkillGems = x),
        ("ClusterJewels.json", "ClusterJewel", (d, x) => d.ClusterJewels = x),
        ("Beasts.json", "Beast", (d, x) => d.Beasts = x),
        ("UniqueAccessories.json", "UniqueAccessory", (d, x) => d.UniqueAccessories = x),
        ("UniqueArmours.json", "UniqueArmour", (d, x) => d.UniqueArmours = x),
        ("UniqueFlasks.json", "UniqueFlask", (d, x) => d.UniqueFlasks = x),
        ("UniqueJewels.json", "UniqueJewel", (d, x) => d.UniqueJewels = x),
        ("ForbiddenJewels.json", "ForbiddenJewel", (d, x) => d.ForbiddenJewels = x),
        ("UniqueMaps.json", "UniqueMap", (d, x) => d.UniqueMaps = x),
        ("UniqueWeapons.json", "UniqueWeapon", (d, x) => d.UniqueWeapons = x),
        ("WhiteMaps.json", "Map", (d, x) => d.WhiteMaps = x),
        ("BlightedMaps.json", "BlightedMap", (d, x) => d.BlightedMaps = x),
        ("BlightRavagedMaps.json", "BlightRavagedMap", (d, x) => d.BlightRavagedMaps = x),
        ("ValdoMaps.json", "ValdoMap", (d, x) => d.ValdoMaps = x),
        ("BaseTypes.json", "BaseType", (d, x) => d.BaseType = x),
    ];

    private class LeagueMetadata
    {
        public DateTime LastLoadTime { get; set; }
    }

    private readonly object _reloadLock = new();
    private string _requestedPriceLeague;
    private string _loadedPriceLeague;
    private volatile bool _lastPriceReloadFailed;

    /// <summary>A reload asked for while another one runs: it runs right after, so a league switch is never lost.</summary>
    private (string League, bool Force)? _pendingReload;

    /// <summary>When the last load was asked for, in ticks of this session: the automatic reload counts from it.</summary>
    private long _lastReloadStartedAt = Environment.TickCount64;

    private static bool IsValidLeagueName(string league) =>
        !string.IsNullOrWhiteSpace(league) && league.Length <= 200 && !league.EndsWith('.') &&
        league.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private void StartDataReload(string league, bool forceRefresh)
    {
        _lastReloadStartedAt = Environment.TickCount64;
        var valid = IsValidLeagueName(league);

        lock (_reloadLock)
        {
            var leagueChanged = !string.Equals(_requestedPriceLeague, league, StringComparison.OrdinalIgnoreCase);
            _requestedPriceLeague = league;
            if (!valid || !string.Equals(_loadedPriceLeague, league, StringComparison.OrdinalIgnoreCase))
            {
                CollectedData = null;
                _loadedPriceLeague = null;
            }

            if (leagueChanged)
            {
                lock (_dropAlertLock) ResetActiveDropAlerts();
            }

            if (!valid)
            {
                _pendingReload = null;
                return;
            }

            if (_updating != 0)
            {
                // the newest request wins, and a forced one stays forced
                _pendingReload = (league, forceRefresh || _pendingReload is { Force: true } pending &&
                    string.Equals(pending.League, league, StringComparison.OrdinalIgnoreCase));
                LogMessage($"Prices for {league} will load after the current update", 5);
                return;
            }

            _updating = 1;
        }

        RunDataReload(league, forceRefresh);
    }

    /// <summary>Runs one load; the caller has taken the "updating" mark. A request that came in meanwhile runs next, under the same mark.</summary>
    private void RunDataReload(string league, bool forceRefresh)
    {
        Task.Run(async () =>
        {
            try
            {
                await ReloadData(league, forceRefresh);
            }
            catch (Exception ex)
            {
                _lastPriceReloadFailed = true;
                LogError($"Price update for {league} failed: {ex.Message}");
            }

            (string League, bool Force)? next;
            lock (_reloadLock)
            {
                next = _pendingReload;
                _pendingReload = null;
                // the mark is given up only when nothing waits: no other request can slip in between and publish out of order
                if (next == null) _updating = 0;
            }

            if (next is { } request) RunDataReload(request.League, request.Force);
        });
    }

    private async Task ReloadData(string league, bool forceRefresh)
    {
        var newData = new CollectiveApiData();
        var metadataPath = Path.Join(NinjaDirectory, league, "meta.json");
        // saved copies older than the reload period are replaced whether the automatic reload is on or not:
        // that setting is about reloading while playing, not about starting with last week's prices
        var tryWebFirst = forceRefresh || await IsLocalCacheStale(metadataPath);

        using var gate = new SemaphoreSlim(ParallelLoads);
        var downloaded = 0;
        var loaded = 0;
        var webAnswers = 0;
        var webFailures = 0;

        async Task Load<T>(string file, string url, string type, Action<CollectiveApiData, T> set) where T : class
        {
            await gate.WaitAsync();
            try
            {
                // no answer for the first few lists and none downloaded: poe.ninja cannot be reached, the saved copies are
                // read at once instead of waiting for every other list to time out
                var unreachable = tryWebFirst && Volatile.Read(ref webFailures) >= ParallelLoads && Volatile.Read(ref webAnswers) == 0;
                var web = tryWebFirst && !unreachable;
                // once poe.ninja is known to be unreachable, a list without a saved copy is not asked for either: each ask
                // would wait out the whole timeout, and nothing is shown until every list is done
                var result = await LoadData<T>(file, string.Format(url, Uri.EscapeDataString(league), type), league, web, x =>
                {
                    set(newData, x);
                    Interlocked.Increment(ref loaded);
                }, webFallback: !unreachable);

                if (result == WebResult.Loaded) Interlocked.Increment(ref downloaded);
                if (result != WebResult.Failed) Interlocked.Increment(ref webAnswers);
                else if (web) Interlocked.Increment(ref webFailures);
            }
            finally
            {
                gate.Release();
            }
        }

        await Task.WhenAll(ExchangeOverviews.Select(x => Load(x.File, ExchangeUrl, x.Type, x.Set))
            .Concat(ItemOverviews.Select(x => Load(x.File, ItemUrl, x.Type, x.Set))));

        // the time of the copies is the time they were downloaded: reading them again must not make them look fresh
        if (tryWebFirst && downloaded > 0)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(metadataPath)!);
                await File.WriteAllTextAsync(metadataPath, JsonConvert.SerializeObject(new LeagueMetadata { LastLoadTime = DateTime.UtcNow }));
            }
            catch (Exception ex)
            {
                // only the next start's freshness check needs it
                if (Settings.DebugSettings.EnableDebugLogging) LogError($"Unable to save {metadataPath}: {ex.Message}");
            }
        }

        if (loaded > 0) newData.BuildIndex();

        // a newer request for another league is waiting: these prices are already stale, it publishes its own
        lock (_reloadLock)
        {
            if (!string.Equals(_requestedPriceLeague, league, StringComparison.OrdinalIgnoreCase)) return;
            _lastPriceReloadFailed = loaded == 0 || tryWebFirst && downloaded == 0;
            if (loaded > 0)
            {
                _loadedPriceLeague = league;
                CollectedData = newData;
            }
        }

        if (loaded == 0) LogError($"No price lists available for {league}.");
        else LogMessage($"Loaded {loaded} price lists for {league} ({downloaded} from poe.ninja).", 5);
    }

    private async Task<bool> IsLocalCacheStale(string metadataPath)
    {
        if (!File.Exists(metadataPath)) return true;

        try
        {
            var metadata = JsonConvert.DeserializeObject<LeagueMetadata>(await File.ReadAllTextAsync(metadataPath));
            return metadata == null || DateTime.UtcNow - metadata.LastLoadTime > TimeSpan.FromMinutes(Settings.DataSourceSettings.ReloadPeriod);
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"Metadata loading failed: {ex}");
            return true;
        }
    }

    /// <summary>
    /// Loads one overview: from poe.ninja first when the saved copy is stale, otherwise from the saved copy, each one the
    /// fallback of the other. When both fail the empty default stays, so one missing list never stops the rest.
    /// </summary>
    /// <returns>The result of the web request, if one was made.</returns>
    private async Task<WebResult> LoadData<T>(string fileName, string url, string league, bool tryWebFirst, Action<T> dataAction, bool webFallback)
        where T : class
    {
        var backupFile = Path.Join(NinjaDirectory, league, fileName);
        if (tryWebFirst)
        {
            var result = await LoadDataFromWeb(fileName, url, dataAction, backupFile);
            if (result != WebResult.Loaded) await LoadDataFromBackup(fileName, dataAction, backupFile);
            return result;
        }

        if (await LoadDataFromBackup(fileName, dataAction, backupFile) || !webFallback) return WebResult.Failed;
        return await LoadDataFromWeb(fileName, url, dataAction, backupFile);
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
            if (JsonConvert.DeserializeObject<T>(await File.ReadAllTextAsync(backupFile)) is not { } data || IsEmptyOverview(data)) return false;
            dataAction(data);
            return true;
        }
        catch (Exception backupEx)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"{fileName} backup data load failed: {backupEx}");
            return false;
        }
    }

    private enum WebResult
    {
        Failed,
        Loaded,
        Empty,
    }

    private static bool IsEmptyOverview(object data) => data switch
    {
        CurrencyOverviewData.RootObject exchange => exchange.LinesByName.Count == 0,
        StashOverview stash => stash.Lines is not { Count: > 0 } ||
                               !stash.Lines.Exists(line => (line is { Name: not null } or { BaseType: not null }) && stash.Usable(line)),
        _ => false,
    };

    private async Task<WebResult> LoadDataFromWeb<T>(string fileName, string url, Action<T> dataAction, string backupFile) where T : class
    {
        string text;
        T data;
        try
        {
            text = await Utils.DownloadFromUrl(url);
            // an empty answer is a failed download: it must neither replace the prices nor the saved copy
            if (JsonConvert.DeserializeObject<T>(text) is not { } parsed) return WebResult.Failed;
            data = parsed;
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"{fileName} fresh data download failed: {ex}");
            return WebResult.Failed;
        }

        // an empty list (poe.ninja having a bad moment, a league just started) does not wipe out a saved copy with prices
        if (IsEmptyOverview(data)) return WebResult.Empty;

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
        return WebResult.Loaded;
    }
}
