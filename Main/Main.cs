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
        GameController.PluginBridge.SaveMethod("NinjaPrice.GetValue", (Entity e) =>
        {
            var customItem = new CustomItem(e, null);
            GetValue(customItem);
            return customItem.PriceData.MinChaosValue;
        });
        GameController.PluginBridge.SaveMethod("NinjaPrice.GetBaseItemTypeValue", (BaseItemType baseItemType) =>
        {
            var customItem = new CustomItem(baseItemType);
            GetValue(customItem);
            return customItem.PriceData.MinChaosValue;
        });

        ReloadSoundList();
        // also built on every area change; here for a plugin loaded while already in an area
        Guarded("unique art mapping", () => UniqueArtMapping = GetUniqueArtMapping());

        return true;
    }

    private void RebuildUniqueArtMappingBackup()
    {
        var mapping = GetGameFileUniqueArtMapping();
        if (mapping != null)
        {
            File.WriteAllText(Path.Join(DirectoryFullName, CustomUniqueArtMappingPath), JsonConvert.SerializeObject(mapping, Formatting.Indented));
        }
    }

    public override void AreaChange(AreaInstance area)
    {
        _inspectedItem = null;
        ForgetPlayedDrops();
        ResetDropAlerts();
        DetectClientLanguage();
        UniqueArtMapping = GetUniqueArtMapping();
        SyncCurrentLeague();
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
