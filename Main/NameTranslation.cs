using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace i16xaNe.Ninja;

/// <summary>
/// poe.ninja only knows English item names, while a localized game client reports the names in its own language.
/// Names read from the game are translated to English before anything else looks at them, with a dictionary
/// built from the public trade data lists of pathofexile.com (a copy ships with the plugin, a newer one can be downloaded).
/// </summary>
public partial class Main
{
    private const string DefaultNameDictionaryPath = "ruNames.default.json";
    private const string CustomNameDictionaryPath = "ruNames.json";
    private const string EnglishTradeDataUrl = "https://www.pathofexile.com/api/trade/data/";
    private const string RussianTradeDataUrl = "https://ru.pathofexile.com/api/trade/data/";

    private static Dictionary<string, string> _localToEnglish = new(StringComparer.Ordinal);
    private static Dictionary<string, string> _englishToLocal = new(StringComparer.Ordinal);

    /// <summary>True when the game client reports item names in a language the dictionary knows.</summary>
    private static bool _clientUsesLocalNames;

    private int _nameDictionaryUpdating;

    /// <summary>Where the loaded dictionary came from, for the settings menu.</summary>
    internal bool NameDictionaryIsBuiltIn { get; private set; } = true;

    internal DateTime? NameDictionaryDate { get; private set; }
    internal static int NameDictionarySize => _localToEnglish.Count;
    internal static bool ClientUsesLocalNames => _clientUsesLocalNames;
    internal bool NameDictionaryUpdating => _nameDictionaryUpdating != 0;

    /// <summary>Null, or what happened to the last update attempt.</summary>
    internal string NameDictionaryUpdateError { get; private set; }

    internal static bool IsAsciiName(string name)
    {
        foreach (var c in name)
        {
            if (c > 0x7F) return false;
        }

        return true;
    }

    /// <summary>
    /// The English name of an item, unique, gem or beast as poe.ninja knows it. English names pass through untouched.
    /// </summary>
    internal static string ToEnglishName(string name)
    {
        if (string.IsNullOrEmpty(name) || IsAsciiName(name)) return name;
        return _localToEnglish.TryGetValue(name.Replace('\x2019', '\x27'), out var english) ? english : name;
    }

    /// <summary>
    /// The name to show to the player: in the language of the game client when it is known, the English one otherwise.
    /// </summary>
    internal static string ToLocalName(string englishName)
    {
        if (!_clientUsesLocalNames || string.IsNullOrEmpty(englishName)) return englishName;
        return _englishToLocal.TryGetValue(englishName, out var local) ? local : englishName;
    }

    private void LoadNameDictionary()
    {
        Dictionary<string, string> map = null;
        var customPath = Path.Join(ConfigDirectory, CustomNameDictionaryPath);
        if (File.Exists(customPath))
        {
            try
            {
                map = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(customPath));
                if (map is { Count: > 0 })
                {
                    NameDictionaryIsBuiltIn = false;
                    NameDictionaryDate = File.GetLastWriteTime(customPath);
                }
            }
            catch (Exception ex)
            {
                LogError($"Unable to load the downloaded item name dictionary, using the built-in one: {ex.Message}");
                map = null;
            }
        }

        if (map is not { Count: > 0 })
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(DefaultNameDictionaryPath);
                if (stream != null)
                {
                    using var reader = new StreamReader(stream);
                    map = JsonConvert.DeserializeObject<Dictionary<string, string>>(reader.ReadToEnd());
                }
            }
            catch (Exception ex)
            {
                LogError($"Unable to load the built-in item name dictionary: {ex.Message}");
            }

            NameDictionaryIsBuiltIn = true;
            NameDictionaryDate = null;
        }

        SetNameDictionary(map ?? []);
    }

    private static void SetNameDictionary(Dictionary<string, string> map)
    {
        var forward = new Dictionary<string, string>(map.Count, StringComparer.Ordinal);
        var reverse = new Dictionary<string, string>(map.Count, StringComparer.Ordinal);
        foreach (var (local, english) in map)
        {
            if (string.IsNullOrEmpty(local) || string.IsNullOrEmpty(english)) continue;
            forward.TryAdd(local.Replace('\x2019', '\x27'), english);
            reverse.TryAdd(english, local);
        }

        _localToEnglish = forward;
        _englishToLocal = reverse;
    }

    /// <summary>
    /// Looks at the name the client gives to the Chaos Orb to tell whether item names need translating.
    /// </summary>
    private void DetectClientLanguage()
    {
        try
        {
            var chaosOrb = GameController.Files.BaseItemTypes.Translate("Metadata/Items/Currency/CurrencyRerollRare")?.BaseName;
            _clientUsesLocalNames = !string.IsNullOrEmpty(chaosOrb) && !IsAsciiName(chaosOrb) && _localToEnglish.ContainsKey(chaosOrb);
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"Unable to detect the client language: {ex.Message}");
        }
    }

    /// <summary>
    /// Downloads the trade data lists in English and Russian and rebuilds the dictionary. Started from the settings menu only.
    /// </summary>
    private void StartNameDictionaryUpdate()
    {
        if (Interlocked.CompareExchange(ref _nameDictionaryUpdating, 1, 0) != 0) return;
        NameDictionaryUpdateError = null;

        Task.Run(async () =>
        {
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                client.DefaultRequestHeaders.Accept.ParseAdd("application/json");

                async Task<JObject> Get(string url)
                {
                    var text = await client.GetStringAsync(url).ConfigureAwait(false);
                    // the lists are four separate requests, keep them well apart
                    await Task.Delay(1500).ConfigureAwait(false);
                    return JObject.Parse(text);
                }

                var staticEnglish = await Get(EnglishTradeDataUrl + "static");
                var staticLocal = await Get(RussianTradeDataUrl + "static");
                var itemsEnglish = await Get(EnglishTradeDataUrl + "items");
                var itemsLocal = await Get(RussianTradeDataUrl + "items");

                var map = BuildNameDictionary(staticEnglish, staticLocal, itemsEnglish, itemsLocal);
                if (map.Count < 1000)
                {
                    throw new Exception($"only {map.Count} names came back, keeping the current dictionary");
                }

                var customPath = Path.Join(ConfigDirectory, CustomNameDictionaryPath);
                Directory.CreateDirectory(ConfigDirectory);
                await File.WriteAllTextAsync(customPath, JsonConvert.SerializeObject(map, Formatting.Indented)).ConfigureAwait(false);
                SetNameDictionary(map);
                NameDictionaryIsBuiltIn = false;
                NameDictionaryDate = DateTime.Now;
                LogMessage($"Item name dictionary updated: {map.Count} names", 5);
            }
            catch (Exception ex)
            {
                NameDictionaryUpdateError = ex.Message;
                LogError($"Item name dictionary update failed: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _nameDictionaryUpdating, 0);
            }
        });
    }

    /// <summary>
    /// "static" lists stackable items with an id that is the same in every language.
    /// "items" lists bases, uniques, gems, maps, cards and beasts in the same order in every language,
    /// so entries are paired by position, and only when both lists have the same shape.
    /// </summary>
    private static Dictionary<string, string> BuildNameDictionary(JObject staticEnglish, JObject staticLocal, JObject itemsEnglish, JObject itemsLocal)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        void Add(string local, string english)
        {
            local = local?.Replace('\x2019', '\x27').Trim();
            english = english?.Replace('\x2019', '\x27').Trim();
            if (string.IsNullOrEmpty(local) || string.IsNullOrEmpty(english) || local == english || IsAsciiName(local)) return;
            // two items can share a local name: the first one wins, as in the built-in dictionary
            map.TryAdd(local, english);
        }

        var englishById = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var category in staticEnglish["result"] ?? new JArray())
        {
            foreach (var entry in category["entries"] ?? new JArray())
            {
                englishById[$"{category["id"]}|{entry["id"]}"] = (string)entry["text"];
            }
        }

        foreach (var category in staticLocal["result"] ?? new JArray())
        {
            foreach (var entry in category["entries"] ?? new JArray())
            {
                if (englishById.TryGetValue($"{category["id"]}|{entry["id"]}", out var english))
                {
                    Add((string)entry["text"], english);
                }
            }
        }

        var englishCategories = new Dictionary<string, JArray>(StringComparer.Ordinal);
        foreach (var category in itemsEnglish["result"] ?? new JArray())
        {
            if (category["entries"] is JArray entries) englishCategories[(string)category["id"] ?? ""] = entries;
        }

        foreach (var category in itemsLocal["result"] ?? new JArray())
        {
            if (category["entries"] is not JArray localEntries ||
                !englishCategories.TryGetValue((string)category["id"] ?? "", out var englishEntries) ||
                localEntries.Count != englishEntries.Count)
            {
                continue;
            }

            for (var i = 0; i < localEntries.Count; i++)
            {
                var local = localEntries[i];
                var english = englishEntries[i];
                var localName = (string)local["name"];
                var englishName = (string)english["name"];
                if (localName == null != (englishName == null) ||
                    local["flags"]?["unique"] == null != (english["flags"]?["unique"] == null) ||
                    (string)local["disc"] != (string)english["disc"])
                {
                    continue;
                }

                Add(localName, englishName);
                Add((string)local["type"], (string)english["type"]);
                // a transfigured gem has the type of its base gem; its own name is only in the text
                Add((string)local["text"], (string)english["text"]);
            }
        }

        return map;
    }
}
