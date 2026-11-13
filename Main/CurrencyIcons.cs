using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Color = SharpDX.Color;
using RectangleF = SharpDX.RectangleF;

namespace i16xaNe.Ninja;

/// <summary>
/// The Chaos Orb and Divine Orb icons next to prices. They are downloaded once from the image server of the game
/// into the config folder of the plugin and registered as ExileApi textures. Until then, or when anything fails,
/// prices keep the drawn disc and diamond.
/// </summary>
public partial class Main
{
    private sealed class CurrencyIcon(string textureName, string fileName, string url)
    {
        public readonly string TextureName = textureName;
        public readonly string FileName = fileName;
        public readonly string Url = url;
        public IntPtr TextureId;
        /// <summary>The texture as ImGui 1.92 draw lists take it (Hexa.NET.ImGui).</summary>
        public Hexa.NET.ImGui.ImTextureRef Texture => new() { TexID = TextureId };
        public bool Ready;
        public bool Failed;
    }

    private readonly CurrencyIcon _chaosIcon = new("ninjaprice_chaos_icon", "chaos.png",
        "https://web.poecdn.com/image/Art/2DItems/Currency/CurrencyRerollRare.png");

    private readonly CurrencyIcon _divineIcon = new("ninjaprice_divine_icon", "divine.png",
        "https://web.poecdn.com/image/Art/2DItems/Currency/CurrencyModValues.png");

    private readonly Stopwatch _iconCheckTimer = Stopwatch.StartNew();
    private int _iconDownloadStarted;

    private string IconDirectory => Path.Join(ConfigDirectory, "icons");

    private bool AnyIconReady => _chaosIcon.Ready || _divineIcon.Ready;

    /// <summary>Nothing more to do for the icons in this session: each one is a texture, or its file was broken.</summary>
    private bool IconsSettled => (_chaosIcon.Ready || _chaosIcon.Failed) && (_divineIcon.Ready || _divineIcon.Failed);

    private long _iconRetryAt;

    private void StartIconDownload()
    {
        if (Environment.TickCount64 < _iconRetryAt || Interlocked.CompareExchange(ref _iconDownloadStarted, 1, 0) != 0) return;

        Task.Run(async () =>
        {
            try
            {
                Directory.CreateDirectory(IconDirectory);
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                foreach (var icon in new[] { _chaosIcon, _divineIcon })
                {
                    var path = Path.Join(IconDirectory, icon.FileName);
                    if (File.Exists(path) && new FileInfo(path).Length > 0) continue;
                    var bytes = await client.GetByteArrayAsync(icon.Url).ConfigureAwait(false);
                    // write next to it first, so a broken download never leaves a half file behind
                    var temporary = path + ".part";
                    await File.WriteAllBytesAsync(temporary, bytes).ConfigureAwait(false);
                    File.Move(temporary, path, true);
                }
            }
            catch (Exception ex)
            {
                // no network right now: tried again in a minute, not given up for the session
                _iconRetryAt = Environment.TickCount64 + 60_000;
                Interlocked.Exchange(ref _iconDownloadStarted, 0);
                if (Settings.DebugSettings.EnableDebugLogging) LogError($"Currency icon download failed: {ex.Message}");
            }
        });
    }

    /// <summary>
    /// Registers the downloaded icons as textures. Called on the render thread, at most once a second until both are settled.
    /// </summary>
    private void UpdateCurrencyIcons()
    {
        if (IconsSettled || _iconCheckTimer.ElapsedMilliseconds < 1000) return;
        _iconCheckTimer.Restart();
        StartIconDownload();
        RegisterIcon(_chaosIcon);
        RegisterIcon(_divineIcon);
    }

    private void RegisterIcon(CurrencyIcon icon)
    {
        if (icon.Ready || icon.Failed) return;
        var path = Path.Join(IconDirectory, icon.FileName);
        if (!File.Exists(path)) return;

        try
        {
            using (var stream = File.OpenRead(path))
            {
                Graphics.AddOrUpdateImage(icon.TextureName, Image.Load<Rgba32>(stream));
            }

            icon.TextureId = Graphics.GetTextureId(icon.TextureName);
            icon.Ready = icon.TextureId != IntPtr.Zero;
        }
        catch (Exception ex)
        {
            // a broken file is deleted, so the next start downloads it again
            icon.Failed = true;
            LogError($"Unable to load the currency icon {icon.FileName}: {ex.Message}");
            try
            {
                File.Delete(path);
            }
            catch
            {
                // ignored
            }
        }
    }

    /// <summary>Icons are a little taller than the text they stand next to, the drawn marks are smaller.</summary>
    private float MarkSizeFor(float textHeight) =>
        AnyIconReady ? Math.Clamp(MathF.Round(textHeight * 1.15f), 10f, 40f) : GlyphSizeFor(textHeight);

    /// <summary>The currency icon centred on a point, or the drawn disc / diamond while there is no icon.</summary>
    private void DrawCurrencyMark(Vector2 center, float size, bool divine, Color fallbackColor)
    {
        var icon = divine ? _divineIcon : _chaosIcon;
        if (icon.Ready)
        {
            var half = size / 2f;
            Graphics.DrawImage(icon.TextureName, new RectangleF(MathF.Round(center.X - half), MathF.Round(center.Y - half), size, size));
            return;
        }

        DrawCurrencyGlyph(center, size, divine, fallbackColor);
    }
}
