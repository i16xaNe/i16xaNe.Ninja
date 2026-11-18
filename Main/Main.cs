using ExileCore;
using ExileCore.PoEMemory.MemoryObjects;
using Newtonsoft.Json;
using i16xaNe.Ninja.API.PoeNinja;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ExileCore.PoEMemory.Models;

namespace i16xaNe.Ninja;

public partial class Main : BaseSettingsPlugin<Settings.Settings>
{
    private string NinjaDirectory;
    private CollectiveApiData CollectedData;
    private const string CustomUniqueArtMappingPath = "uniqueArtMapping.json";
    private const string DefaultUniqueArtMappingPath = "uniqueArtMapping.default.json";
    internal const string DefaultWav = "default.wav";
    private int _updating;
    public Dictionary<string, List<string>> UniqueArtMapping = new Dictionary<string, List<string>>();

    public override bool Initialise()
    {
        Name = "i16xaNe.Ninja";
        NinjaDirectory = Path.Join(DirectoryFullName, "NinjaData");
        Directory.CreateDirectory(NinjaDirectory);

        // before anything reads an item name from the game
        LoadNameDictionary();
        DetectClientLanguage();

        UpdateLeagueList();
        StartDataReload(Settings.DataSourceSettings.EffectiveLeague, false);

        // the menu draws its own buttons and calls the actions itself; only value changes are hooked here
        Settings.DataSourceSettings.UseCustomLeague.OnValueChanged += (_, _) =>
            StartDataReload(Settings.DataSourceSettings.EffectiveLeague, false);
        Settings.UniqueIdentificationSettings.IgnoreGameUniqueArtMapping.OnValueChanged += (_, _) =>
        {
            UniqueArtMapping = GetUniqueArtMapping();
        };
        Settings.DataSourceSettings.SyncCurrentLeague.OnValueChanged += (_, _) => SyncCurrentLeague();
        CustomItem.InitCustomItem(this);
        GameController.PluginBridge.SaveMethod("NinjaPrice.GetValue", (Entity e) => BridgeValue(e));
        GameController.PluginBridge.SaveMethod("NinjaPrice.GetBaseItemTypeValue", (BaseItemType baseItemType) =>
        {
            var customItem = new CustomItem(baseItemType);
            GetValue(customItem);
            return customItem.PriceData.MinChaosValue;
        });

        ReloadSoundList();
        RegisterHotkeys();
        // also built on every area change; here for a plugin loaded while already in an area
        Guarded("unique art mapping", () => UniqueArtMapping = GetUniqueArtMapping());

        return true;
    }

    /// <summary>Prices asked for through the plugin bridge, by item entity: pickit like plugins ask for every item every tick.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, (long At, int Stack, object Data, double Value)> _bridgeValues = new();

    /// <summary>The price of an item entity for another plugin. Kept two seconds, and read again at once when its stack changes.</summary>
    private double BridgeValue(Entity entity)
    {
        if (entity is not { Address: not 0 }) return 0;
        var now = Environment.TickCount64;
        var data = CollectedData;
        int stack;
        try
        {
            stack = entity.TryGetComponent<ExileCore.PoEMemory.Components.Stack>(out var s) ? s.Size : 1;
        }
        catch
        {
            stack = 1;
        }

        if (_bridgeValues.TryGetValue(entity.Address, out var known) && now - known.At < 2000 && known.Stack == stack && ReferenceEquals(known.Data, data))
        {
            return known.Value;
        }

        var customItem = new CustomItem(entity, null);
        GetValue(customItem);
        var value = customItem.PriceData.MinChaosValue;
        if (_bridgeValues.Count > 5000) _bridgeValues.Clear();
        if (!customItem.ReadFailed) _bridgeValues[entity.Address] = (now, stack, data, value);
        return value;
    }

    /// <summary>The menu's "save the mapping" button; its outcome is shown on screen, it used to say nothing either way.</summary>
    private void RebuildUniqueArtMappingBackup()
    {
        try
        {
            var mapping = GetGameFileUniqueArtMapping();
            if (mapping is not { Count: > 0 })
            {
                LogError("i16xaNe.Ninja: the game files gave no unique art mapping (not loaded yet?), nothing was saved");
                return;
            }

            var path = Path.Join(DirectoryFullName, CustomUniqueArtMappingPath);
            File.WriteAllText(path, JsonConvert.SerializeObject(mapping, Formatting.Indented));
            LogMessage($"i16xaNe.Ninja: {mapping.Count} art entries saved to {path}", 5);
        }
        catch (Exception ex)
        {
            LogError($"i16xaNe.Ninja: unable to save the unique art mapping: {ex.Message}");
        }
    }

    public override void AreaChange(AreaInstance area)
    {
        _inspectedItem = null;
        // the game frees and reuses memory across a loading screen: items kept by address must not live on into the new area
        _groundItemCache.Clear();
        _groundReadFailedAt.Clear();
        _spawnedItems.Clear();
        _bridgeValues.Clear();
        _openLeagueWindow = default;
        _itemCache.Clear();
        _windowItemCache.Clear();
        _ultimatumEarnedCache.Clear();
        _ultimatumEarnedInventory = default;
        _ultimatumServerEarned = default;
        _hoveredCache = default;
        _heistArea = null;
        _pickerChips = default;
        ResetPickupForArea();
        SwitchDropArea(area?.Hash ?? 0);
        // each step on its own: one that fails (game files half loaded) must not skip the league sync after it
        Guarded("client language", DetectClientLanguage);
        // a name of its own: a failure at the start must not make this one skipped as the same part
        Guarded("unique art mapping on area change", RefreshUniqueArtMapping);
        Guarded("league sync", SyncCurrentLeague);
    }

    // the left button is never left pressed by a pickup cut short
    public override void OnClose()
    {
        StopPickup(false);
        base.OnClose();
    }

    public override void OnPluginDestroyForHotReload()
    {
        StopPickup(false);
        base.OnPluginDestroyForHotReload();
    }

    private void SyncCurrentLeague()
    {
        if (Settings.DataSourceSettings.UseCustomLeague)
            return;

        if (Settings.DataSourceSettings.SyncCurrentLeague)
        {
            var playerLeague = PlayerLeague;
            if (playerLeague != null)
            {
                if (!Settings.DataSourceSettings.League.Values.Contains(playerLeague))
                {
                    Settings.DataSourceSettings.League.Values.Add(playerLeague);
                }

                if (Settings.DataSourceSettings.League.Value != playerLeague)
                {
                    Settings.DataSourceSettings.League.Value = playerLeague;
                    StartDataReload(Settings.DataSourceSettings.EffectiveLeague, false);
                }
            }
        }
    }

    /// <summary>What the unique art mapping was built from: it is built again only when one of these changes.</summary>
    private (bool Ignore, int Uniques, int Visuals, string Excluded, bool LocalNames, DateTime CustomFile)? _artMappingKey;

    /// <summary>
    /// The mapping on an area change: joining the game's unique and art lists is not cheap, and they stay the same from one
    /// area to the next. Built again when the game files, the settings, the client language or the custom file change.
    /// </summary>
    private void RefreshUniqueArtMapping()
    {
        var customFile = Path.Join(DirectoryFullName, CustomUniqueArtMappingPath);
        // with the game files ignored (they may not be readable at all) they are not touched for the key either
        var ignore = Settings.UniqueIdentificationSettings.IgnoreGameUniqueArtMapping.Value;
        var key = (
            ignore,
            ignore ? 0 : ReadOrDefault(() => GameController.Files.UniqueItemDescriptions.EntriesList.Count),
            ignore ? 0 : ReadOrDefault(() => GameController.Files.ItemVisualIdentities.EntriesList.Count),
            string.Join('\n', Settings.UniqueIdentificationSettings.ExcludedUniques.Content.Select(x => x.Value)),
            _clientUsesLocalNames,
            File.Exists(customFile) ? File.GetLastWriteTimeUtc(customFile) : default);
        if (_artMappingKey == key && UniqueArtMapping.Count > 0) return;
        UniqueArtMapping = GetUniqueArtMapping();
        _artMappingKey = key;
    }

    private Dictionary<string, List<string>> GetUniqueArtMapping()
    {
        Dictionary<string, List<string>> mapping = null;
        if (!Settings.UniqueIdentificationSettings.IgnoreGameUniqueArtMapping &&
            GameController.Files.UniqueItemDescriptions.EntriesList.Count != 0 &&
            GameController.Files.ItemVisualIdentities.EntriesList.Count != 0)
        {
            mapping = GetGameFileUniqueArtMapping();
        }

        var customFilePath = Path.Join(DirectoryFullName, CustomUniqueArtMappingPath);
        if (File.Exists(customFilePath))
        {
            try
            {
                mapping ??= JsonConvert.DeserializeObject<Dictionary<string, List<string>>>(File.ReadAllText(customFilePath));
            }
            catch (Exception ex)
            {
                LogError($"Unable to load custom art mapping: {ex}");
            }
        }

        mapping ??= GetEmbeddedUniqueArtMapping();
        mapping ??= [];
        // the game files name uniques in the language of the client, the exclusion list may be typed in either language
        var excluded = Settings.UniqueIdentificationSettings.ExcludedUniques.Content
            .Select(c => ToEnglishName(c.Value?.Trim().Replace('’', '\'')))
            .Where(name => !string.IsNullOrEmpty(name))
            .ToList();
        return mapping.ToDictionary(x => x.Key, x =>
            x.Value.Select(str => ToEnglishName(str.Replace('’', '\'')))
            .Distinct()
            .Except(excluded, StringComparer.InvariantCultureIgnoreCase)
            .ToList());
    }

    private Dictionary<string, List<string>> GetEmbeddedUniqueArtMapping()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(DefaultUniqueArtMappingPath);
            if (stream == null)
            {
                if (Settings.DebugSettings.EnableDebugLogging)
                {
                    LogMessage($"Embedded stream {DefaultUniqueArtMappingPath} is missing");
                }

                return null;
            }

            using var reader = new StreamReader(stream);
            var content = reader.ReadToEnd();
            return JsonConvert.DeserializeObject<Dictionary<string, List<string>>>(content);
        }
        catch (Exception ex)
        {
            LogError($"Unable to load embedded art mapping: {ex}");
            return null;
        }
    }

    private Dictionary<string, List<string>> GetGameFileUniqueArtMapping()
    {
        return GameController.Files.ItemVisualIdentities.EntriesList.Where(x => x.ArtPath != null)
            .GroupJoin(GameController.Files.UniqueItemDescriptions.EntriesList.Where(x => x.ItemVisualIdentity != null),
                x => x,
                x => x.ItemVisualIdentity, (ivi, descriptions) => (ivi.ArtPath, descriptions: descriptions.ToList()))
            .GroupBy(x => x.ArtPath, x => x.descriptions)
            .Select(x => (x.Key, Names: x
                .SelectMany(items => items)
                .Select(item => item.UniqueName?.Text)
                .Where(name => name != null)
                .Distinct()
                .ToList()))
            .Where(x => x.Names.Any())
            .ToDictionary(x => x.Key, x => x.Names);
    }

    private void UpdateLeagueList()
    {
        var leagueList = new HashSet<string>(StringComparer.InvariantCultureIgnoreCase);
        var playerLeague = PlayerLeague;
        if (playerLeague != null)
        {
            leagueList.Add(playerLeague);
        }

        var listKnown = false;
        try
        {
            // the start waits for this list, so it gets a short timeout
            var leagueListFromUrl = Utils.DownloadFromUrl("https://poe.ninja/poe1/api/data/index-state", TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
            var leagueData = JsonConvert.DeserializeObject<NinjaLeagueListRootObject>(leagueListFromUrl);
            if (leagueData?.economyLeagues != null)
            {
                leagueList.UnionWith(leagueData.economyLeagues.Select(league => league.name).Where(name => !string.IsNullOrEmpty(name)));
                listKnown = true;
            }
        }
        catch (Exception ex)
        {
            LogError($"Failed to download the league list: {ex.Message}");
        }

        // offline the list is not known, so the saved league cannot be called gone: it is kept
        var saved = Settings.DataSourceSettings.League.Value;
        if (!listKnown && !string.IsNullOrWhiteSpace(saved)) leagueList.Add(saved);

        leagueList.Add("Standard");
        leagueList.Add("Hardcore");

        if (!Settings.DataSourceSettings.UseCustomLeague)
        {
            if (!leagueList.Contains(Settings.DataSourceSettings.League.Value))
            {
                Settings.DataSourceSettings.League.Value = leagueList.MaxBy(x => x == playerLeague);
            }
        }

        Settings.DataSourceSettings.League.SetListValues(leagueList.ToList());
    }

    private string PlayerLeague
    {
        get
        {
            var playerLeague = GameController.IngameState.ServerData.League;
            if (string.IsNullOrWhiteSpace(playerLeague))
            {
                playerLeague = null;
            }
            else
            {
                // poe.ninja has no solo self-found leagues: their items are priced by the trade league of the same kind
                if (playerLeague.StartsWith("HC SSF ", StringComparison.Ordinal))
                {
                    playerLeague = "Hardcore " + playerLeague["HC SSF ".Length..];
                }
                else if (playerLeague.StartsWith("SSF ", StringComparison.Ordinal))
                {
                    playerLeague = playerLeague["SSF ".Length..];
                }
            }

            return playerLeague;
        }
    }
}
