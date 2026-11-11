using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace i16xaNe.Ninja;

/// <summary>
/// The drop sounds to choose from: the built-in ones, written once into the "sounds" folder of the plugin settings,
/// and any sound file the player puts into that folder. The ExileApi player takes 16 bit WAV only, so other files
/// (MP3, OGG, FLAC, M4A...) are converted once, in the background, into a cache folder next to it.
/// </summary>
public partial class Main
{
    private const string SoundResourcePrefix = "ninjaprice_sound_";

    /// <summary>The old default.wav next to the settings.</summary>
    internal const string ClassicSoundName = "Classic";

    internal const string DefaultValuableSound = "Chime";
    internal const string DefaultExtraValuableSound = "Arpeggio";

    /// <summary>A drop sound is a short cue: a longer file is cut here, with a fade.</summary>
    internal const double MaxSoundSeconds = 15;

    /// <summary>The built-in sounds in the order the menu lists them.</summary>
    internal static readonly string[] BuiltInSounds =
        ["Chime", "Arpeggio", "Bell", "Crystal", "Harp", "Marimba", "Coins", "Fanfare", "Magic", "Pluck", "Gong", "MusicBox"];

    // files the plugin wrote next to the settings before the library existed
    private static readonly string[] RetiredSoundFiles = ["ninjaprice_drop_valuable_v1.wav", "ninjaprice_drop_jackpot_v1.wav"];

    private static readonly (string Copy, string Original)[] RetiredSoundCopies = [("drop_valuable.wav", "Chime.wav"), ("drop_jackpot.wav", "Arpeggio.wav")];

    internal string SoundDirectory => Path.Join(ConfigDirectory, "sounds");

    /// <summary>Converted copies of sounds that are not 16 bit WAV. Rebuilt when needed, safe to delete.</summary>
    private string SoundCacheDirectory => Path.Join(ConfigDirectory, "sounds_converted");

    /// <summary>Every sound that can be picked: Classic, the built-in ones, then the player's own.</summary>
    internal List<string> SoundLibrary { get; private set; } = [];

    /// <summary>The file to play for each sound of the library.</summary>
    private Dictionary<string, string> _soundPaths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files that cannot be used, with the reason, to tell the player.</summary>
    internal List<string> RejectedSoundFiles { get; private set; } = [];

    internal static bool IsBuiltInSound(string name) => name == ClassicSoundName || BuiltInSounds.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <param name="usedCache">Collects the converted copies still needed, so the others can be removed</param>
    private void ReloadSoundLibrary(HashSet<string> usedCache)
    {
        try
        {
            Directory.CreateDirectory(SoundDirectory);

            // a built-in sound is written only when it is missing, so a player's edit of it stays
            var assembly = Assembly.GetExecutingAssembly();
            foreach (var resource in assembly.GetManifestResourceNames().Where(x => x.StartsWith(SoundResourcePrefix, StringComparison.Ordinal)))
            {
                var path = Path.Join(SoundDirectory, resource[SoundResourcePrefix.Length..]);
                if (File.Exists(path)) continue;
                using var stream = assembly.GetManifestResourceStream(resource);
                if (stream == null) continue;
                using var file = File.Create(path);
                stream.CopyTo(file);
            }

            foreach (var retired in RetiredSoundFiles)
            {
                var path = Path.Join(ConfigDirectory, retired);
                if (File.Exists(path)) File.Delete(path);
            }

            // an early build wrote these copies of Chime and Arpeggio into the sounds folder; removed only while byte for byte the same,
            // so a player's own file under that name stays
            foreach (var (copy, original) in RetiredSoundCopies)
            {
                var path = Path.Join(SoundDirectory, copy);
                if (!File.Exists(path)) continue;
                using var stream = assembly.GetManifestResourceStream(SoundResourcePrefix + original);
                if (stream == null) continue;
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                if (File.ReadAllBytes(path).AsSpan().SequenceEqual(buffer.ToArray())) File.Delete(path);
            }

            var rejected = new List<string>();
            var paths = ScanSoundFolder(SoundDirectory, usedCache, rejected);
            var builtIn = BuiltInSounds.Where(paths.ContainsKey);
            var own = paths.Keys.Where(x => !IsBuiltInSound(x)).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase);
            _soundPaths = paths;
            SoundLibrary = [ClassicSoundName, .. builtIn, .. own];
            RejectedSoundFiles = rejected;

            var settings = Settings.SoundNotificationSettings;
            settings.ValuableSound.SetListValues(SoundLibrary);
            settings.ExtraValuableSound.SetListValues(SoundLibrary);
        }
        catch (Exception ex)
        {
            LogError($"Unable to read the sounds folder: {ex.Message}");
        }
    }

    /// <summary>
    /// The sounds of a folder by name, each with the file to play. A WAV wins over another file of the same name.
    /// Files still being converted are left out until they are ready; files that cannot be used go to <paramref name="rejected"/>.
    /// </summary>
    private Dictionary<string, string> ScanSoundFolder(string folder, HashSet<string> usedCache, List<string> rejected)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(folder)) return result;

        var files = Directory.EnumerateFiles(folder)
            .OrderBy(x => !Path.GetExtension(x).Equals(".wav", StringComparison.OrdinalIgnoreCase))
            .ThenBy(x => x, StringComparer.OrdinalIgnoreCase);
        foreach (var path in files)
        {
            var fileName = Path.GetFileName(path);
            if (fileName.EndsWith(".part", StringComparison.OrdinalIgnoreCase)) continue;
            if (!AudioConverter.IsSupported(path))
            {
                rejected?.Add(fileName);
                continue;
            }

            var name = Path.GetFileNameWithoutExtension(path);
            if (result.ContainsKey(name)) continue;
            var playable = PlayableSoundPath(path, usedCache, out var error);
            if (playable != null) result[name] = playable;
            else if (error != null) rejected?.Add($"{fileName} ({error})");
        }

        return result;
    }

    #region Conversion

    private readonly object _conversionLock = new();
    private readonly Dictionary<string, string> _conversionQueue = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime Written, string Error)> _conversionFailures = new(StringComparer.OrdinalIgnoreCase);
    private int _converting;

    /// <summary>Set by the converter when it is done; the next frame reads the sound folders again.</summary>
    private volatile bool _soundsConverted;

    internal int SoundConversionsPending
    {
        get
        {
            lock (_conversionLock) return _conversionQueue.Count + (_converting != 0 ? 1 : 0);
        }
    }

    /// <summary>
    /// The file to play for a sound file: the file itself when it is a 16 bit WAV, else its converted copy. Null while the copy
    /// is being made, or with <paramref name="error"/> when the file cannot be read; it is tried again once the file changes.
    /// </summary>
    private string PlayableSoundPath(string source, HashSet<string> usedCache, out string error)
    {
        error = null;
        if (AudioConverter.IsPlainWav(source)) return source;

        // the copy is named after the path and the time the file was written: an edited file gets a new copy (the player may keep
        // the old one by its name), and the clock of the file never matters
        var written = File.GetLastWriteTimeUtc(source);
        var copy = Path.Join(SoundCacheDirectory,
            $"{Path.GetFileNameWithoutExtension(source)}_{StableHash(Path.GetFullPath(source)):x8}_{written.Ticks:x}.wav");
        usedCache?.Add(copy);
        if (File.Exists(copy)) return copy;

        lock (_conversionLock)
        {
            if (_conversionFailures.TryGetValue(source, out var failure) && failure.Written == written)
            {
                error = failure.Error;
                return null;
            }

            _conversionQueue[source] = copy;
        }

        StartSoundConversion();
        return null;
    }

    private void StartSoundConversion()
    {
        if (Interlocked.CompareExchange(ref _converting, 1, 0) != 0) return;
        Task.Run(() =>
        {
            try
            {
                while (true)
                {
                    string source, copy;
                    lock (_conversionLock)
                    {
                        if (_conversionQueue.Count == 0) break;
                        (source, copy) = _conversionQueue.First();
                        _conversionQueue.Remove(source);
                    }

                    var written = File.GetLastWriteTimeUtc(source);
                    try
                    {
                        AudioConverter.ToWav(source, copy, MaxSoundSeconds);
                        lock (_conversionLock) _conversionFailures.Remove(source);
                    }
                    catch (Exception ex)
                    {
                        lock (_conversionLock) _conversionFailures[source] = (written, ex.Message);
                        LogError($"Unable to convert the sound {Path.GetFileName(source)}: {ex.Message}");
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _converting, 0);
                _soundsConverted = true;
            }

            // a file queued while the loop was ending
            bool more;
            lock (_conversionLock) more = _conversionQueue.Count > 0;
            if (more) StartSoundConversion();
        });
    }

    /// <summary>Called every frame: reads the folders again once converted sounds are ready.</summary>
    private void UpdateSoundConversion()
    {
        if (!_soundsConverted) return;
        _soundsConverted = false;
        ReloadSoundList();
    }

    /// <summary>Removes converted copies whose source is gone or changed.</summary>
    private void RemoveUnusedSoundCopies(HashSet<string> usedCache)
    {
        try
        {
            if (!Directory.Exists(SoundCacheDirectory)) return;
            lock (_conversionLock)
            {
                if (_converting != 0 || _conversionQueue.Count > 0) return;
            }

            foreach (var file in Directory.EnumerateFiles(SoundCacheDirectory))
            {
                if (!usedCache.Contains(file)) File.Delete(file);
            }
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"Unable to clean the converted sounds: {ex.Message}");
        }
    }

    /// <summary>The same number for the same path in every run (string.GetHashCode changes from run to run).</summary>
    private static uint StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text.ToLowerInvariant())
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }

    #endregion

    internal string SoundPath(string name) =>
        name == ClassicSoundName ? Path.Join(ConfigDirectory, DefaultWav)
        : _soundPaths.TryGetValue(name, out var path) ? path
        : Path.Join(SoundDirectory, name + ".wav");

    /// <summary>The chosen sound of a tier; the built-in one when the chosen file is gone.</summary>
    private string ChosenSoundPath(bool extraValuable)
    {
        var settings = Settings.SoundNotificationSettings;
        var chosen = extraValuable ? settings.ExtraValuableSound.Value : settings.ValuableSound.Value;
        var path = SoundPath(string.IsNullOrEmpty(chosen) ? extraValuable ? DefaultExtraValuableSound : DefaultValuableSound : chosen);
        return File.Exists(path) ? path : SoundPath(extraValuable ? DefaultExtraValuableSound : DefaultValuableSound);
    }

    /// <summary>
    /// Plays a sound file. A file the sound engine cannot read is reported instead of breaking the overlay.
    /// </summary>
    private void PlaySoundFile(string path)
    {
        try
        {
            GameController.SoundController.PlaySound(path, Settings.SoundNotificationSettings.Volume);
        }
        catch (Exception ex)
        {
            LogError($"Unable to play {Path.GetFileName(path)}: {ex.Message}");
        }
    }

    /// <summary>The old "Classic" sound style becomes the Classic sound for both tiers, once.</summary>
    private void MigrateSoundStyle()
    {
        var settings = Settings.SoundNotificationSettings;
        if (settings.SoundStyle.Value != i16xaNe.Ninja.Settings.SoundNotificationSettings.StyleClassic) return;
        settings.ValuableSound.Value = ClassicSoundName;
        settings.ExtraValuableSound.Value = ClassicSoundName;
        settings.SoundStyle.Value = i16xaNe.Ninja.Settings.SoundNotificationSettings.StyleChimes;
    }
}
