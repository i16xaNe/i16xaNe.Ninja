using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace i16xaNe.Ninja;

/// <summary>
/// The drop sounds to choose from: the built-in ones, written once into the "sounds" folder of the plugin settings,
/// and any .wav the player puts into that folder.
/// </summary>
public partial class Main
{
    private const string SoundResourcePrefix = "ninjaprice_sound_";

    /// <summary>The old default.wav next to the settings.</summary>
    internal const string ClassicSoundName = "Classic";

    internal const string DefaultValuableSound = "Chime";
    internal const string DefaultExtraValuableSound = "Arpeggio";

    /// <summary>The built-in sounds in the order the menu lists them.</summary>
    internal static readonly string[] BuiltInSounds =
        ["Chime", "Arpeggio", "Bell", "Crystal", "Harp", "Marimba", "Coins", "Fanfare", "Magic", "Pluck", "Gong", "MusicBox"];

    // files the plugin wrote next to the settings before the library existed
    private static readonly string[] RetiredSoundFiles = ["ninjaprice_drop_valuable_v1.wav", "ninjaprice_drop_jackpot_v1.wav"];

    private static readonly (string Copy, string Original)[] RetiredSoundCopies = [("drop_valuable.wav", "Chime.wav"), ("drop_jackpot.wav", "Arpeggio.wav")];

    internal string SoundDirectory => Path.Join(ConfigDirectory, "sounds");

    /// <summary>Every sound that can be picked: Classic, the built-in ones, then the player's own.</summary>
    internal List<string> SoundLibrary { get; private set; } = [];

    /// <summary>Files in the sounds folder that are not WAV files, to tell the player.</summary>
    internal List<string> RejectedSoundFiles { get; private set; } = [];

    internal static bool IsBuiltInSound(string name) => name == ClassicSoundName || BuiltInSounds.Contains(name, StringComparer.OrdinalIgnoreCase);

    private void ReloadSoundLibrary()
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
            var found = new List<string>();
            foreach (var path in Directory.EnumerateFiles(SoundDirectory))
            {
                var fileName = Path.GetFileName(path);
                if (!fileName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || !LooksLikeWav(path))
                {
                    rejected.Add(fileName);
                    continue;
                }

                found.Add(Path.GetFileNameWithoutExtension(path));
            }

            var builtIn = BuiltInSounds.Where(x => found.Contains(x, StringComparer.OrdinalIgnoreCase));
            var own = found.Where(x => !IsBuiltInSound(x)).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase);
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

    /// <summary>A RIFF file of the WAVE kind; anything else (an mp3 renamed to .wav) cannot be played.</summary>
    private static bool LooksLikeWav(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[12];
            if (stream.Read(header) < 12) return false;
            return header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WAVE"u8);
        }
        catch
        {
            return false;
        }
    }

    internal string SoundPath(string name) =>
        name == ClassicSoundName ? Path.Join(ConfigDirectory, DefaultWav) : Path.Join(SoundDirectory, name + ".wav");

    /// <summary>The chosen sound of a tier; the built-in one when the chosen file is gone.</summary>
    private string ChosenSoundPath(bool extraValuable)
    {
        var settings = Settings.SoundNotificationSettings;
        var chosen = extraValuable ? settings.ExtraValuableSound.Value : settings.ValuableSound.Value;
        var path = SoundPath(string.IsNullOrEmpty(chosen) ? extraValuable ? DefaultExtraValuableSound : DefaultValuableSound : chosen);
        return File.Exists(path) ? path : SoundPath(extraValuable ? DefaultExtraValuableSound : DefaultValuableSound);
    }

    /// <summary>
    /// Plays a sound file. A file the sound engine cannot read (an unusual WAV format) is reported instead of breaking the overlay.
    /// </summary>
    private void PlaySoundFile(string path)
    {
        try
        {
            GameController.SoundController.PlaySound(path, Settings.SoundNotificationSettings.Volume);
        }
        catch (Exception ex)
        {
            LogError($"Unable to play {Path.GetFileName(path)}: {ex.Message}. Save it as a 16 bit PCM WAV.");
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
