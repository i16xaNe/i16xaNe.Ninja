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

    /// <summary>Sounds of single uniques by the unique's name: "Mageblood.wav" or "Mageblood.mp3" next to the settings.</summary>
    private Dictionary<string, string> _soundFiles = new(StringComparer.OrdinalIgnoreCase);

    private long _soundListReloadedAt;

    /// <summary>A reload no one asked for (an empty list, a missing file): at most every few seconds, never every frame.</summary>
    private void ReloadSoundListSoon()
    {
        var now = Environment.TickCount64;
        if (_soundListReloadedAt != 0 && now - _soundListReloadedAt < 5000) return;
        _soundListReloadedAt = now;
        ReloadSoundList();
    }

    /// <summary>
    /// Reads the sound folders again: the library and the sounds of single uniques. Never throws; converted copies are
    /// cleaned up only after both folders were read, so a failed read never removes a copy still in use.
    /// </summary>
    private void ReloadSoundList()
    {
        var complete = true;
        try
        {
            // the classic sound lies next to the settings, as it always did
            var defaultPath = Path.Join(ConfigDirectory, DefaultWav);
            if (!File.Exists(defaultPath))
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(DefaultWav);
                if (stream != null)
                {
                    using var file = File.Create(defaultPath);
                    stream.CopyTo(file);
                }
            }
        }
        catch (Exception ex)
        {
            LogError($"Unable to write {DefaultWav}: {ex.Message}");
        }

        var usedCache = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        complete &= ReloadSoundLibrary(usedCache);

        try
        {
            _soundFiles = ScanSoundFolder(ConfigDirectory, usedCache, null);
        }
        catch (Exception ex)
        {
            complete = false;
            LogError($"Unable to read the sounds of single uniques: {ex.Message}");
        }

        if (complete) RemoveUnusedSoundCopies(usedCache);
    }

    /// <param name="usedCache">Collects the converted copies still needed, so the others can be removed</param>
    /// <returns>False when the folder could not be read: the library stays as it was</returns>
    private bool ReloadSoundLibrary(HashSet<string> usedCache)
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
            return true;
        }
        catch (Exception ex)
        {
            LogError($"Unable to read the sounds folder: {ex.Message}");
            return false;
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

    /// <summary>The file the converter works on right now. Guarded by _conversionLock.</summary>
    private string _convertingSource;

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
        // a long 16 bit WAV goes through the converter as well: that is where a whole song is cut down to a cue
        if (AudioConverter.PlainWavSeconds(source) is { } seconds && seconds <= MaxSoundSeconds + 0.5) return source;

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

            // the file being converted right now is not queued again: a second conversion would overwrite a copy in use
            if (string.Equals(_convertingSource, source, StringComparison.OrdinalIgnoreCase)) return null;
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
                        _convertingSource = source;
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
                    finally
                    {
                        lock (_conversionLock) _convertingSource = null;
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

    /// <summary>
    /// Set from any thread when the sound folders should be read again (a file a drop needs is gone). The reading itself is
    /// done by the render thread, so two threads never write the same file.
    /// </summary>
    private volatile bool _soundReloadWanted;

    /// <summary>Called every frame: reads the folders again once converted sounds are ready or a reload was asked for.</summary>
    private void UpdateSoundConversion()
    {
        if (_soundsConverted)
        {
            _soundsConverted = false;
            _soundReloadWanted = false;
            ReloadSoundList();
        }
        else if (_soundReloadWanted)
        {
            _soundReloadWanted = false;
            ReloadSoundListSoon();
        }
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

    /// <summary>The file of a sound of the library; null for no name.</summary>
    internal string SoundPath(string name) =>
        string.IsNullOrEmpty(name) ? null
        : name == ClassicSoundName ? Path.Join(ConfigDirectory, DefaultWav)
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
}
