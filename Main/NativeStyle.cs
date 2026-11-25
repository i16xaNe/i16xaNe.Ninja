using ExileCore.Shared.Helpers;
using Hexa.NET.ImGui;
using i16xaNe.Ninja.Settings;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Color = SharpDX.Color;
using RectangleF = SharpDX.RectangleF;

namespace i16xaNe.Ninja;

/// <summary>
/// Drawing primitives for item prices, tooltip-like panels and plaques docked to ground labels.
/// Everything is built from boxes, frames, gradients, circles, polygons and text.
/// </summary>
public partial class Main
{
    /// <summary>Every caption the overlay draws, in English and Russian.</summary>
    private sealed class StyleLabels
    {
        public string TabValue { get; private init; }
        public string MostValuable { get; private init; }
        public string OnOfferCaption { get; private init; }
        public string Cached { get; private init; }
        public string Trade { get; private init; }
        public string Theirs { get; private init; }
        public string Yours { get; private init; }
        public string Profit { get; private init; }
        public string Loss { get; private init; }
        public string Give { get; private init; }
        public string Get { get; private init; }
        public string Change7Days { get; private init; }
        public string PerOne { get; private init; }
        public string Owned { get; private init; }
        public string TrappedStash { get; private init; }
        public string Ritual { get; private init; }
        public string Kingsmarch { get; private init; }
        public string Mercenary { get; private init; }
        public string Vendor { get; private init; }
        public string Ultimatum { get; private init; }
        public string WavesDone { get; private init; }
        public string Earned { get; private init; }
        public string NextWave { get; private init; }
        public string LastRound { get; private init; }
        public string IfYouPass { get; private init; }
        public string DisenchantWindow { get; private init; }
        public string MoveHint { get; private init; }
        public string Chaos { get; private init; }
        public string Divine { get; private init; }

        public static readonly StyleLabels English = new()
        {
            TabValue = "TAB VALUE", MostValuable = "MOST VALUABLE", OnOfferCaption = "On offer", Cached = "cached",
            Trade = "TRADE", Theirs = "Theirs", Yours = "Yours", Profit = "Profit", Loss = "Loss",
            Give = "Give", Get = "Get", Change7Days = "Change in last 7 days", PerOne = "per one", Owned = "Owned",
            TrappedStash = "TRAPPED STASH", Ritual = "RITUAL", Kingsmarch = "KINGSMARCH", Mercenary = "MERCENARY", Vendor = "VENDOR",
            Ultimatum = "ULTIMATUM", WavesDone = "waves beaten", Earned = "Earned", NextWave = "Next wave",
            LastRound = "Final round", IfYouPass = "If you beat it",
            DisenchantWindow = "Unique disenchant values",
            MoveHint = "Drag to move, double click to put it back",
            Chaos = "Chaos",
            Divine = "Divine",
        };

        public static readonly StyleLabels Russian = new()
        {
            TabValue = "ЦЕННОСТЬ ВКЛАДКИ", MostValuable = "САМОЕ ЦЕННОЕ", OnOfferCaption = "На столе", Cached = "кэш",
            Trade = "ОБМЕН", Theirs = "Их", Yours = "Ваше", Profit = "Выгода", Loss = "Убыток",
            Give = "Отдаёте", Get = "Получаете", Change7Days = "Изменение за 7 дней", PerOne = "за шт.", Owned = "Есть",
            TrappedStash = "СУНДУК С ЛОВУШКОЙ", Ritual = "РИТУАЛ", Kingsmarch = "КИНГСМАРШ", Mercenary = "НАЁМНИК", Vendor = "ТОРГОВЕЦ",
            Ultimatum = "УЛЬТИМАТУМ", WavesDone = "пройдено волн", Earned = "Заработано", NextWave = "Следующая волна",
            LastRound = "Последний раунд", IfYouPass = "Если пройдёте",
            DisenchantWindow = "Ценность распыления уников",
            MoveHint = "Тяните, чтобы передвинуть; двойной щелчок - вернуть на место",
            Chaos = "Хаос",
            Divine = "Див.",
        };
    }

    private enum TooltipRowKind
    {
        Text,
        Price,
    }

    /// <summary>
    /// One line of the hovered item tooltip: free text, or a price: a caption on the left, the currency icon and the value in a column on the right.
    /// </summary>
    private readonly record struct TooltipRow(TooltipRowKind Kind, string Text, string Value = null, bool Divine = false, Color? ValueColor = null);

    /// <summary>A Divine Orb priced in divines says nothing, so it is always shown in chaos.</summary>
    private static bool IsDivineOrb(CustomItem item) => item?.BaseName == "Divine Orb";

    private static readonly StashPriceOverlayLayout BottomInsideLayout = new() { Vertical = PriceOverlayVertical.Bottom, Edge = PriceOverlayEdge.Inside };
    private static readonly StashPriceOverlayLayout TopInsideLayout = new() { Vertical = PriceOverlayVertical.Top, Edge = PriceOverlayEdge.Inside };

    private readonly Stopwatch _styleStateTimer = Stopwatch.StartNew();
    private bool _styleStateReady;
    private CollectiveApiData _stylePrices;

    /// <summary>Chaos per divine, 0 while the price is unknown.</summary>
    private double _divineValue;

    private StyleLabels _labels = StyleLabels.English;

    /// <summary>
    /// The text of a strip by its value, with its size: every strip of a tab formatted and measured its price every frame.
    /// Dropped when the divine price, the price settings, the font or the language change (checked every two seconds).
    /// </summary>
    private readonly Dictionary<(double Value, bool AllowDivines, bool Quad), (string Text, bool InDivines, Vector2 Size)> _stripTexts = new();
    private Vector2 _quadDigits;

    /// <summary>The price segments of a ground plaque by its range, dropped like the strip texts.</summary>
    private readonly Dictionary<(double Min, double Max, bool AllowDivines), List<PriceSegment>> _segmentCache = new();

    private (string Text, bool InDivines, Vector2 Size) StripText(double value, bool allowDivines, bool quad = false)
    {
        var key = (value, allowDivines, quad);
        if (_stripTexts.TryGetValue(key, out var known)) return known;
        if (_stripTexts.Count > 4096) _stripTexts.Clear();
        var (text, inDivines) = FormatStripPrice(value, allowDivines, _labels == StyleLabels.Russian, quad: quad);
        return _stripTexts[key] = (text, inDivines, Graphics.MeasureText(text));
    }

    /// <summary>What the kept price texts were formatted and measured with: they are dropped only when one of these changes.</summary>
    private (double Divine, bool InDivines, float Switch, int Digits, float FontSize, StyleLabels Labels) _styleKey;

    private void UpdateStyleFrameState()
    {
        var prices = CollectedData;
        if (_styleStateReady && ReferenceEquals(_stylePrices, prices) && _styleStateTimer.ElapsedMilliseconds < 2000) return;
        _styleStateTimer.Restart();
        _styleStateReady = true;
        _stylePrices = prices;

        try
        {
            _divineValue = DivinePrice;
        }
        catch
        {
            _divineValue = 0;
        }

        _labels = UseRussianCaptions() ? StyleLabels.Russian : StyleLabels.English;

        // dropping them every two seconds formatted and measured every strip and plaque again in one frame
        var st = Settings.StyleSettings;
        var key = (_divineValue, st.ShowExpensiveInDivines.Value, st.DivineSwitchThreshold.Value, Settings.VisualPriceSettings.SignificantDigits.Value,
            ImGui.GetFontSize(), _labels);
        if (key == _styleKey) return;
        _styleKey = key;
        _stripTexts.Clear();
        _quadDigits = default;
        _segmentCache.Clear();
    }

    /// <summary>Things that are checked every frame but are cheap until there is something to do.</summary>
    private void UpdateStyleEveryFrame()
    {
        UpdateCurrencyIcons();
        UpdateSoundConversion();
    }

    /// <summary>Whether the ExileApi font has Cyrillic glyphs. Without them Russian text is a row of question marks.</summary>
    private static bool FontHasCyrillic()
    {
        try
        {
            // ImGui 1.92 loads glyphs on demand, so the font file itself decides; 'Ж' stands for the whole alphabet
            return ImGui.GetFont().IsGlyphInFont('Ж');
        }
        catch
        {
            return false;
        }
    }

    /// <summary>The language of the settings menu and of the panel captions.</summary>
    private bool UseRussianCaptions() => RussianWanted() && FontHasCyrillic();

    /// <summary>Russian is chosen, or Auto finds a Russian Windows or a Russian game client; whether it can be drawn is apart.</summary>
    private bool RussianWanted() => Settings.StyleSettings.Language.Value switch
    {
        StyleSettings.LanguageRussian => true,
        StyleSettings.LanguageEnglish => false,
        _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" || _clientUsesLocalNames,
    };

    #region Tiers and colours

    /// <summary>1 = normal, 2 = semi valuable, 3 = valuable, 4 = extra valuable. Thresholds come from VisualPriceSettings.</summary>
    private int GetPriceTier(double chaosValue)
    {
        var v = Settings.VisualPriceSettings;
        if (chaosValue >= v.ExtraValuableColorThreshold.Value) return 4;
        if (chaosValue >= v.ValuableColorThreshold.Value) return 3;
        if (chaosValue >= v.SemiValuableColorThreshold.Value) return 2;
        return 1;
    }

    /// <summary>The chaos value where a price colour level starts: 1 notable, 2 valuable, 3 extra valuable.</summary>
    private double LevelFloor(int level)
    {
        var v = Settings.VisualPriceSettings;
        return level switch
        {
            <= 1 => v.SemiValuableColorThreshold.Value,
            2 => v.ValuableColorThreshold.Value,
            _ => v.ExtraValuableColorThreshold.Value,
        };
    }

    /// <summary>
    /// The fixed presets of the ground, the glow, the alerts and the sound: everything, notable 30+, valuable 50+, extra valuable 500+.
    /// They do not follow the price colour levels, so recolouring prices never moves what gets an alert.
    /// </summary>
    private static double PresetFloor(int level) => level switch
    {
        <= 0 => double.Epsilon,
        1 => 30,
        2 => 50,
        _ => 500,
    };

    /// <summary>The chaos value a choice starts at: its preset, or the number the player typed.</summary>
    private static double Threshold(LevelChoice choice) =>
        choice.IsCustom ? Math.Max(choice.Chaos.Value, double.Epsilon) : PresetFloor(choice.Level.Value);

    private Color TierTextColor(int tier)
    {
        var st = Settings.StyleSettings;
        return tier switch
        {
            4 => st.ExtraValuableTextColor,
            3 => st.ValuableTextColor,
            2 => st.SemiValuableTextColor,
            _ => st.NormalTextColor,
        };
    }

    private static Color Alpha(Color c, float alpha) =>
        new(c.R, c.G, c.B, (byte)Math.Clamp((int)MathF.Round(c.A * alpha), 0, 255));

    private static Color Mix(Color a, Color b, float t) =>
        new((byte)MathF.Round(a.R + (b.R - a.R) * t),
            (byte)MathF.Round(a.G + (b.G - a.G) * t),
            (byte)MathF.Round(a.B + (b.B - a.B) * t),
            (byte)MathF.Round(a.A + (b.A - a.A) * t));

    #endregion

    #region Number formatting

    // prices are formatted for every strip and plaque every frame: the format strings are made once
    private static readonly string[] CompactFormats = ["#,##0", "#,##0.#", "#,##0.##", "#,##0.###"];
    private static readonly string[] StripUnitsEnglish = ["k", "M", "B", "T"];
    private static readonly string[] StripUnitsRussian = ["к", "млн", "млрд", "трлн"];

    private static string FormatCompact(double value, int maxDecimals)
    {
        if (double.IsNaN(value)) return "NaN";
        var abs = Math.Abs(value);
        if (double.IsInfinity(value) || abs >= 1e12) return value.ToString("0.#E+0", CultureInfo.InvariantCulture);

        var decimals = Math.Clamp(abs >= 100 ? 0 : abs >= 10 ? Math.Min(maxDecimals, 1) : maxDecimals, 0, CompactFormats.Length - 1);
        return Math.Round((decimal)value, decimals).ToString(CompactFormats[decimals], CultureInfo.InvariantCulture).Replace(',', ' ');
    }

    private string FormatChaos(double chaosValue) => FormatCompact(chaosValue, Settings.VisualPriceSettings.SignificantDigits.Value);

    /// <summary>Chooses the display currency before formatting. Divine Orbs themselves are priced in chaos.</summary>
    private (double Amount, bool InDivines) PriceInDisplayCurrency(double chaosValue, bool allowDivines, double? sampleDivine)
    {
        var st = Settings.StyleSettings;
        var divine = sampleDivine ?? _divineValue;
        if (allowDivines && st.ShowExpensiveInDivines && divine > 0 && chaosValue >= divine * st.DivineSwitchThreshold)
        {
            return (chaosValue / divine, true);
        }

        return (chaosValue, false);
    }

    private (string Text, bool InDivines) FormatPrice(double chaosValue, bool allowDivines = true, double? sampleDivine = null)
    {
        var (amount, inDivines) = PriceInDisplayCurrency(chaosValue, allowDivines, sampleDivine);
        return (inDivines ? FormatCompact(amount, 1) : FormatChaos(amount), inDivines);
    }

    private (string Text, bool InDivines) FormatStripPrice(double chaosValue, bool allowDivines, bool russian,
        double? sampleDivine = null, bool quad = false)
    {
        var (amount, inDivines) = PriceInDisplayCurrency(chaosValue, allowDivines, sampleDivine);
        var magnitude = Math.Abs(amount);
        if (!double.IsFinite(amount) || magnitude is < 999.5 or >= 1e15)
        {
            if (quad && amount is > 0 and < 0.1) return ("<.1", inDivines);
            if (quad && magnitude < 999.5)
            {
                var decimals = amount is > 0 and < 1 ? 1
                    : magnitude < 10 ? Math.Min(1, Settings.VisualPriceSettings.SignificantDigits.Value) : 0;
                return (FormatCompact(amount, decimals), inDivines);
            }
            return (inDivines ? FormatCompact(amount, 1) : FormatChaos(amount), inDivines);
        }

        var scaled = amount / 1000;
        var whole = quad && Math.Abs(scaled) >= 10;
        var unit = 0;
        while (unit < StripUnitsEnglish.Length - 1 && Math.Abs(scaled) >= (whole ? 999.5 : 999.95))
        {
            scaled /= 1000;
            unit++;
            whole = quad && Math.Abs(scaled) >= 10;
        }

        var suffix = russian && (!quad || unit == 0) ? StripUnitsRussian[unit] : StripUnitsEnglish[unit];
        return (scaled.ToString(whole ? "0" : "0.#", CultureInfo.InvariantCulture) + suffix, inDivines);
    }

    #endregion

    #region Shapes

    private static Vector2 Snap(float x, float y) => new(MathF.Round(x), MathF.Round(y));

    private void FillVertical(RectangleF r, Color top, Color bottom) =>
        Graphics.DrawRectFilledMultiColor(new Vector2(r.Left, r.Top), new Vector2(r.Right, r.Bottom), top, top, bottom, bottom);

    private void FillHorizontal(RectangleF r, Color left, Color right) =>
        Graphics.DrawRectFilledMultiColor(new Vector2(r.Left, r.Top), new Vector2(r.Right, r.Bottom), left, right, right, left);

    /// <summary>A line that fades out towards both ends.</summary>
    private void DrawFadingLine(float left, float right, float y, Color color)
    {
        var mid = (left + right) / 2f;
        var clear = Alpha(color, 0);
        FillHorizontal(new RectangleF(left, y, mid - left, 1), clear, color);
        FillHorizontal(new RectangleF(mid, y, right - mid, 1), color, clear);
    }

    private void DrawDiamond(Vector2 center, float size, Color color)
    {
        var r = size / 2f;
        Graphics.DrawConvexPolyFilled(
        [
            center with { Y = center.Y - r },
            center with { X = center.X + r },
            center with { Y = center.Y + r },
            center with { X = center.X - r },
        ], color);
    }

    /// <summary>Chaos is a disc, divine is a diamond.</summary>
    private void DrawCurrencyGlyph(Vector2 center, float size, bool divine, Color color)
    {
        if (divine)
        {
            DrawDiamond(center, size, color);
        }
        else
        {
            Graphics.DrawCircleFilled(center, size / 2f, color, 12);
        }
    }

    private static float GlyphSizeFor(float textHeight) => Math.Clamp(MathF.Round(textHeight * 0.45f), 5f, 12f);

    #endregion

    #region Item strip

    private const float StripVerticalPadding = 4f;

    private float PriceStripHeight(float lineHeight)
    {
        var overlay = Settings.PriceOverlaySettings;
        return MathF.Max(Math.Abs(overlay.BoxHeight.Value), MathF.Ceiling(lineHeight * overlay.TextScale.Value) + StripVerticalPadding);
    }

    private static float StripSidePadding(float width) => MathF.Min(2, MathF.Floor(width / 10));

    private static float QuadStripHeight(float cellHeight) => MathF.Floor(cellHeight * 0.45f);

    private static RectangleF ItemStripBounds(RectangleF box, float width, float height, StashPriceOverlayLayout layout, bool quad)
    {
        var gap = quad ? 1 : 2;
        var h = layout.Edge == PriceOverlayEdge.Outside ? height : MathF.Min(height, box.Height - gap * 2);
        var top = (layout.Vertical, layout.Edge) switch
        {
            (PriceOverlayVertical.Top, PriceOverlayEdge.Outside) => box.Top - gap - h,
            (PriceOverlayVertical.Top, PriceOverlayEdge.Inside) => box.Top + gap,
            (PriceOverlayVertical.Bottom, PriceOverlayEdge.Outside) => box.Bottom + gap,
            _ => box.Bottom - gap - h,
        };
        return new RectangleF(box.Left, top, width, h);
    }

    private (float Icon, float Scale) FitQuadStripPrice(float width, float height, Vector2 digits, float textWidth)
    {
        var verticalRoom = MathF.Max(1, height - 2);
        var icon = MathF.Max(1, MathF.Floor(MathF.Min(verticalRoom, width * 0.27f)));
        var gap = MathF.Min(1, width * 0.1f);
        var widthForText = MathF.Max(1, MathF.Max(digits.X, textWidth));
        var scale = MathF.Min(Settings.PriceOverlaySettings.TextScale.Value,
            MathF.Min(verticalRoom / MathF.Max(digits.Y, 1), (width - icon - gap) / widthForText));
        return (icon, scale);
    }

    private (float Icon, float Scale) FitStripPrice(float width, float height, Vector2 textSize)
    {
        var verticalRoom = MathF.Max(1, height - StripVerticalPadding);
        // Keep the same icon slot for every price in equally sized cells.
        var icon = MathF.Max(1, MathF.Floor(MathF.Min(verticalRoom * 0.85f, width * 0.30f)));
        var gap = MathF.Min(2, width * 0.1f);
        var textWidth = MathF.Max(textSize.X, 1);
        var targetScale = MathF.Min(Settings.PriceOverlaySettings.TextScale.Value, verticalRoom / MathF.Max(textSize.Y, 1));
        var scale = MathF.Min(targetScale, (width - icon - gap) / textWidth);
        return (icon, scale);
    }

    private (Color Top, Color Bottom, Color Edge) PricePlateColors(int tier, Color background)
    {
        var style = Settings.StyleSettings;
        if (tier == 4) return (style.PlateTopColor, style.PlateBottomColor, style.GoldAccentColor);

        var border = style.PanelBorderColor.Value;
        if (tier == 3)
        {
            var tint = Alpha(style.ValuableTextColor, background.A / 255f);
            return (Mix(background, tint, 0.09f), background, Mix(border, style.ValuableTextColor, 0.70f));
        }
        else if (tier == 2)
        {
            border = Mix(border, style.SemiValuableTextColor, 0.22f);
        }

        return (background, background, Alpha(border, tier == 1 ? 0.65f : 1f));
    }

    private void FillPricePlate(RectangleF rect, Color top, Color bottom)
    {
        if (top == bottom) Graphics.DrawBox(rect, top);
        else FillVertical(rect, top, bottom);
    }

    /// <summary>
    /// The price strip of one item.
    /// </summary>
    /// <param name="itemBox">The item cell, framed when the item is extra valuable</param>
    /// <param name="strip">Where the strip goes, already placed according to <paramref name="layout"/></param>
    /// <param name="layout">Tells which edge of the strip touches the item art</param>
    /// <param name="tierValue">Chaos value that picks the colour tier</param>
    /// <param name="shownValue">Chaos value that is printed</param>
    /// <param name="textOverride">Replaces the tier text colour, used for the unit value hint</param>
    /// <param name="allowDivines">False for Divine Orbs</param>
    private void DrawPriceStrip(RectangleF itemBox, RectangleF strip, StashPriceOverlayLayout layout, double tierValue, double shownValue, Color? textOverride = null,
        bool allowDivines = true, bool quad = false, bool canFrame = true)
    {
        if (strip.Width <= 2 || strip.Height <= 2) return;

        var st = Settings.StyleSettings;
        var tier = GetPriceTier(tierValue);
        var inside = layout.Edge == PriceOverlayEdge.Inside;
        // the strip edge that faces the item art
        var artEdgeY = layout.Vertical == PriceOverlayVertical.Bottom ? strip.Top : strip.Bottom - 1;
        var (top, bottom, edge) = PricePlateColors(tier, st.StripBackgroundColor);
        FillPricePlate(strip, top, bottom);

        if (tier >= 3 || st.OutlineAllPrices)
        {
            if (inside)
            {
                Graphics.DrawBox(new RectangleF(strip.Left, artEdgeY, strip.Width, 1), edge);
            }
            else
            {
                Graphics.DrawFrame(strip, edge, 1);
            }
        }

        if (tier == 4 && canFrame && st.FrameExtraValuableItems) Graphics.DrawFrame(itemBox, edge, 1);

        var textColor = textOverride ?? TierTextColor(tier);
        var (text, inDivines, textSize) = StripText(shownValue, allowDivines, quad);
        var padding = quad ? MathF.Min(1, StripSidePadding(strip.Width)) : StripSidePadding(strip.Width);
        var available = strip.Width - padding * 2;
        if (quad && _quadDigits == default) _quadDigits = Graphics.MeasureText("888");
        var (icon, textScale) = quad
            ? FitQuadStripPrice(available, strip.Height, _quadDigits, textSize.X)
            : FitStripPrice(available, strip.Height, textSize);
        if (textScale <= 0) return;
        DrawCurrencyMark(Snap(strip.Left + padding + icon / 2f, strip.Center.Y), icon, inDivines, textColor);

        var textAt = Snap(strip.Right - padding - textSize.X * textScale, strip.Center.Y - textSize.Y * textScale / 2f);
        if (textScale != 1)
        {
            using (Graphics.SetTextScale(textScale)) Graphics.DrawText(text, textAt, textColor);
        }
        else
        {
            Graphics.DrawText(text, textAt, textColor);
        }
    }

    #endregion

    #region Plaque and panel

    private float PlaqueHeight => MathF.Round(Graphics.MeasureText("0").Y + 8f);

    /// <summary>A one line total: icon chaos | icon divine. Anchored by its top right or its top left corner.</summary>
    private void DrawTotalPlaque(Vector2 anchor, bool anchorIsTopRight, double chaosValue)
    {
        var st = Settings.StyleSettings;
        const float padX = 9f, gap = 5f, separatorGap = 9f;

        var chaosText = FormatChaos(chaosValue);
        var hasDivine = _divineValue > 0;
        var divineText = hasDivine ? FormatCompact(chaosValue / _divineValue, 1) : null;

        var chaosSize = Graphics.MeasureText(chaosText);
        var divineSize = hasDivine ? Graphics.MeasureText(divineText) : default;
        var height = PlaqueHeight;
        var mark = Math.Min(MarkSizeFor(chaosSize.Y), height - 4);

        var width = padX * 2 + mark + gap + chaosSize.X;
        if (hasDivine) width += separatorGap * 2 + 1 + mark + gap + divineSize.X;
        width = MathF.Round(width);

        var rect = new RectangleF(MathF.Round(anchorIsTopRight ? anchor.X - width : anchor.X), MathF.Round(anchor.Y), width, height);
        Graphics.DrawBox(rect, st.PanelBackgroundColor);
        Graphics.DrawFrame(rect, st.PanelBorderColor, 1);

        var x = rect.Left + padX;
        var centerY = rect.Center.Y;
        var textY = centerY - chaosSize.Y / 2f;
        DrawCurrencyMark(Snap(x + mark / 2f, centerY), mark, false, st.SemiValuableTextColor);
        x += mark + gap;
        Graphics.DrawText(chaosText, Snap(x, textY), st.SemiValuableTextColor);
        x += chaosSize.X;

        if (hasDivine)
        {
            x += separatorGap;
            Graphics.DrawBox(new RectangleF(MathF.Round(x), MathF.Round(centerY - 5), 1, 10), Alpha(st.PanelBorderColor, 0.7f));
            x += 1 + separatorGap;
            DrawCurrencyMark(Snap(x + mark / 2f, centerY), mark, true, st.ValuableTextColor);
            x += mark + gap;
            Graphics.DrawText(divineText, Snap(x, textY), st.ValuableTextColor);
        }
    }

    private readonly Dictionary<(string Text, int Width), string> _fittedText = new();
    private long _fittedTextClearedAt;

    /// <summary>
    /// The text cut to a width, ending in ".." when it was cut. Panels ask every frame for the same few names, so the answers
    /// are kept; they are dropped every few seconds, which also follows a changed font.
    /// </summary>
    private string FitText(string text, float maxWidth)
    {
        if (string.IsNullOrEmpty(text)) return "";

        var now = Environment.TickCount64;
        if (now - _fittedTextClearedAt > 5000 || _fittedText.Count > 256)
        {
            _fittedText.Clear();
            _fittedTextClearedAt = now;
        }

        var key = (text, (int)maxWidth);
        if (_fittedText.TryGetValue(key, out var fitted)) return fitted;

        fitted = text;
        if (Graphics.MeasureText(text).X > maxWidth)
        {
            var length = text.Length;
            while (length > 3 && Graphics.MeasureText(text[..length] + "..").X > maxWidth)
            {
                length--;
            }

            fitted = text[..length].TrimEnd() + "..";
        }

        return _fittedText[key] = fitted;
    }

    private void DrawPanelRule(float left, float right, float centerY)
    {
        var st = Settings.StyleSettings;
        var centerX = MathF.Round((left + right) / 2f);
        var y = MathF.Round(centerY);
        var line = st.PanelBorderColor.Value;
        var clear = Alpha(line, 0);
        FillHorizontal(new RectangleF(left, y, centerX - 8 - left, 1), clear, line);
        FillHorizontal(new RectangleF(centerX + 8, y, right - centerX - 8, 1), line, clear);
        DrawDiamond(new Vector2(centerX, y + 0.5f), 6, Mix(st.GoldAccentColor, Color.Black, 0.2f));
    }

    /// <summary>Distance between the outer border of a panel and its inner hairline frame.</summary>
    private const float PanelInset = 3f;

    /// <summary>Background and the double border shared by every panel, with gold corner studs.</summary>
    private void DrawPanelChrome(RectangleF outer)
    {
        var st = Settings.StyleSettings;
        Graphics.DrawBox(outer, st.PanelBackgroundColor);
        Graphics.DrawFrame(outer, st.PanelBorderColor, 1);
        Graphics.DrawFrame(new RectangleF(outer.X + PanelInset, outer.Y + PanelInset, outer.Width - PanelInset * 2, outer.Height - PanelInset * 2),
            Alpha(st.PanelBorderColor, 0.45f), 1);
        var stud = Mix(st.GoldAccentColor, Color.Black, 0.1f);
        DrawDiamond(new Vector2(outer.Left + 0.5f, outer.Top + 0.5f), 7, stud);
        DrawDiamond(new Vector2(outer.Right - 0.5f, outer.Top + 0.5f), 7, stud);
        DrawDiamond(new Vector2(outer.Left + 0.5f, outer.Bottom - 0.5f), 7, stud);
        DrawDiamond(new Vector2(outer.Right - 0.5f, outer.Bottom - 0.5f), 7, stud);
    }

    /// <summary>The stash tab value: chaos and divines in large print, then the most valuable items.</summary>
    private void DrawValuePanel(Vector2 pos, string title, double chaosValue, IReadOnlyList<CustomItem> topValueItems, bool drawBackground)
    {
        var rows = new List<PanelRow>
        {
            PanelRow.Header(title),
            PanelRow.Line(),
            PanelRow.Price(_labels.Chaos, chaosValue, PriceMode.Chaos, big: true),
        };
        if (_divineValue > 0) rows.Add(PanelRow.Price(_labels.Divine, chaosValue, PriceMode.Divine, big: true));
        AddTopItems(rows, topValueItems);
        DrawPanel(pos, PanelPlacement.TopLeft, rows, drawBackground, moveId: "stash");
    }

    #endregion

    #region Trade panel

    /// <summary>
    /// Both sides of a trade and the difference between them, in chaos and in divines. Anchored by the middle of its left edge.
    /// </summary>
    private void DrawTradePanel(Vector2 leftCenter, double theirs, double yours)
    {
        var st = Settings.StyleSettings;
        var diff = theirs - yours;
        var diffColor = diff switch
        {
            > 0 => st.ProfitColor.Value,
            < 0 => st.LossColor.Value,
            0 => st.NormalTextColor.Value,
            _ => Color.Purple,
        };

        var rows = new List<PanelRow>
        {
            PanelRow.Header(_labels.Trade),
            PanelRow.Line(),
            PanelRow.Both(_labels.Theirs, theirs),
            PanelRow.Both(_labels.Yours, yours),
            PanelRow.Line(),
            PanelRow.Both(diff < 0 ? _labels.Loss : _labels.Profit, diff, diffColor, signed: true),
        };
        DrawPanel(leftCenter, PanelPlacement.LeftCenter, rows, moveId: "trade");
    }

    #endregion

    #region Hovered item tooltip

    /// <summary>
    /// The price tooltip of the hovered item. It stays an ImGui tooltip, so it keeps following the cursor and sizing itself,
    /// only its look is replaced: panel colours, double border, rules with a diamond and currency marks on the price lines.
    /// </summary>
    private void DrawPriceTooltip(List<List<TooltipRow>> sections, double tierValue, bool showChangeLine)
    {
        var st = Settings.StyleSettings;
        var tier = GetPriceTier(tierValue);
        var labelColor = st.NormalTextColor.Value;
        var textColor = Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.6f);
        var chaosColor = tier == 1 ? st.SemiValuableTextColor.Value : TierTextColor(tier);
        var divineColor = tier == 4 ? st.ExtraValuableTextColor.Value : st.ValuableTextColor.Value;
        var border = st.PanelBorderColor.Value;
        const float padX = 13f, padY = 10f;

        ImGui.PushStyleColor(ImGuiCol.PopupBg, st.PanelBackgroundColor.Value.ToImgui());
        ImGui.PushStyleColor(ImGuiCol.Border, border.ToImgui());
        ImGui.PushStyleColor(ImGuiCol.Text, textColor.ToImgui());
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(padX, padY));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 5));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 1f);
        var began = false;
        try
        {
            began = ImGui.BeginTooltip();
            if (!began) return;

            var drawList = ImGui.GetWindowDrawList();
            var windowPos = ImGui.GetWindowPos();
            var windowSize = ImGui.GetWindowSize();
            var lineHeight = ImGui.GetTextLineHeight();
            // the tooltip is a panel: prices carry the currency icon, never a letter
            var mark = AnyIconReady ? Math.Min(MarkSizeFor(lineHeight), lineHeight + 3) : GlyphSizeFor(lineHeight) + 1;

            // one value column for the whole tooltip, just past the widest caption.
            // SameLine counts from the window edge, the content starts after the padding: GetCursorStartPos has both.
            var captionWidth = 0f;
            foreach (var section in sections)
            {
                foreach (var row in section)
                {
                    if (row.Kind == TooltipRowKind.Price) captionWidth = Math.Max(captionWidth, ImGui.CalcTextSize(row.Text).X);
                }
            }

            var valueColumn = ImGui.GetCursorStartPos().X + captionWidth + 22;

            // the inner hairline frame lies in the window padding, outside of the content clip rectangle
            drawList.PushClipRectFullScreen();
            drawList.AddRect(windowPos + new Vector2(PanelInset), windowPos + windowSize - new Vector2(PanelInset), Alpha(border, 0.45f).ToImgui());
            drawList.PopClipRect();

            void Text(Color color, string text)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, color.ToImgui());
                ImGui.TextUnformatted(text);
                ImGui.PopStyleColor();
            }

            void Rule()
            {
                var y = MathF.Round(ImGui.GetCursorScreenPos().Y + 4);
                var left = windowPos.X + padX;
                var right = windowPos.X + windowSize.X - padX;
                if (right - left > 28)
                {
                    var centerX = MathF.Round((left + right) / 2f);
                    var line = border.ToImgui();
                    var clear = Alpha(border, 0).ToImgui();
                    drawList.AddRectFilledMultiColor(new Vector2(left, y), new Vector2(centerX - 8, y + 1), clear, line, line, clear);
                    drawList.AddRectFilledMultiColor(new Vector2(centerX + 8, y), new Vector2(right, y + 1), line, clear, clear, line);
                    var c = new Vector2(centerX, y + 0.5f);
                    drawList.AddQuadFilled(c with { Y = c.Y - 3 }, c with { X = c.X + 3 }, c with { Y = c.Y + 3 }, c with { X = c.X - 3 },
                        Mix(st.GoldAccentColor, Color.Black, 0.2f).ToImgui());
                }

                // reserves the height only, so the rule never widens the tooltip
                ImGui.Dummy(new Vector2(1, 9));
            }

            void Mark(bool divine)
            {
                var cursor = ImGui.GetCursorScreenPos();
                var c = new Vector2(MathF.Round(cursor.X + mark / 2f), MathF.Round(cursor.Y + lineHeight / 2f));
                var icon = divine ? _divineIcon : _chaosIcon;
                if (icon.Ready)
                {
                    var half = mark / 2f;
                    drawList.AddImage(icon.Texture, c - new Vector2(half), c + new Vector2(half));
                }
                else
                {
                    var markColor = (divine ? st.ValuableTextColor.Value : labelColor).ToImgui();
                    if (divine)
                    {
                        var r = (mark + 1) / 2f;
                        drawList.AddQuadFilled(c with { Y = c.Y - r }, c with { X = c.X + r }, c with { Y = c.Y + r }, c with { X = c.X - r }, markColor);
                    }
                    else
                    {
                        drawList.AddCircleFilled(c, mark / 2f, markColor, 12);
                    }
                }

                ImGui.Dummy(new Vector2(mark, lineHeight));
                ImGui.SameLine(0, 5);
            }

            void PriceRow(TooltipRow row)
            {
                Text(labelColor, row.Text);
                ImGui.SameLine(valueColumn);
                Mark(row.Divine);
                Text(row.ValueColor ?? (row.Divine ? divineColor : chaosColor), row.Value);
            }

            var hasSections = sections.Count > 0;
            if (showChangeLine)
            {
                var change = HoveredItem.PriceData.ChangeInLast7Days;
                var sparkline = Settings.HoveredItemSettings.Sparkline;
                Text(labelColor, _labels.Change7Days);
                ImGui.SameLine(0, 8);
                Text(change > 0 ? sparkline.UpTrendColor.Value : change < 0 ? sparkline.DownTrendColor.Value : textColor, $"{change:+#;-#;0}%");
                if (sparkline.Enabled)
                {
                    ImGui.SameLine();
                    DrawInlineSparkline(HoveredItem.PriceData.ChangeSparkline7Days, sparkline);
                }

                if (hasSections) Rule();
            }

            for (var i = 0; i < sections.Count; i++)
            {
                if (i > 0) Rule();
                foreach (var row in sections[i])
                {
                    if (row.Kind == TooltipRowKind.Price)
                    {
                        PriceRow(row);
                    }
                    else
                    {
                        ImGui.TextUnformatted(row.Text);
                    }
                }
            }
        }
        finally
        {
            // closed whatever happened inside, an open tooltip would break every later ImGui window
            if (began) ImGui.EndTooltip();
            ImGui.PopStyleVar(5);
            ImGui.PopStyleColor(3);
        }
    }

    #endregion

    #region Ground

    /// <summary>One piece of a price line: a number with its currency (drawn with the currency mark in front), or a plain separator.</summary>
    private readonly record struct PriceSegment(string Text, bool? Divine);

    /// <summary>
    /// The price of an item as segments: one number, or "min - max" for an unidentified unique that can be one of several,
    /// each end with its own currency, so "1 chaos - 8 divine" reads with two icons instead of letters.
    /// </summary>
    /// <remarks>The result is shared through a cache (ground plaques and drop alerts ask every frame): it is never changed.</remarks>
    private List<PriceSegment> PriceSegments(double minChaos, double maxChaos, bool allowDivines, double? sampleDivine = null)
    {
        var key = (minChaos, maxChaos, allowDivines);
        if (sampleDivine == null)
        {
            if (_segmentCache.TryGetValue(key, out var known)) return known;
            if (_segmentCache.Count > 2048) _segmentCache.Clear();
        }

        PriceSegment Part(double chaos)
        {
            var (text, inDivines) = FormatPrice(chaos, allowDivines, sampleDivine);
            return new PriceSegment(text, inDivines);
        }

        List<PriceSegment> segments;
        // nearly every item has one price: it is formatted once
        if (maxChaos <= minChaos)
        {
            segments = [Part(minChaos)];
        }
        else
        {
            var high = Part(maxChaos);
            var low = Part(minChaos);
            segments = low == high ? [high] : [low, new PriceSegment("-", null), high];
        }

        if (sampleDivine == null) _segmentCache[key] = segments;
        return segments;
    }

    /// <summary>Width of a segment line at the current text scale.</summary>
    private float SegmentsWidth(List<PriceSegment> segments, float mark, float markGap, float partGap)
    {
        var width = 0f;
        for (var i = 0; i < segments.Count; i++)
        {
            if (i > 0) width += partGap;
            if (segments[i].Divine != null) width += mark + markGap;
            width += Graphics.MeasureText(segments[i].Text).X;
        }

        return width;
    }

    /// <summary>Draws a segment line at the current text scale, starting at <paramref name="x"/>, centred on <paramref name="centerY"/>.</summary>
    /// <param name="skipMarks">Leave room for the marks without drawing them: for a text shadow under the line</param>
    private void DrawSegments(List<PriceSegment> segments, float x, float centerY, float mark, float markGap, float partGap,
        Color color, Color separatorColor, bool skipMarks = false)
    {
        var textHeight = Graphics.MeasureText("0").Y;
        for (var i = 0; i < segments.Count; i++)
        {
            if (i > 0) x += partGap;
            var segment = segments[i];
            if (segment.Divine is { } divine)
            {
                if (!skipMarks) DrawCurrencyMark(Snap(x + mark / 2f, centerY), mark, divine, color);
                x += mark + markGap;
            }

            Graphics.DrawText(segment.Text, Snap(x, centerY - textHeight / 2f), segment.Divine == null ? separatorColor : color);
            x += Graphics.MeasureText(segment.Text).X;
        }
    }

    /// <summary>
    /// A plaque docked to a ground label. A range is printed when the item can be one of several uniques.
    /// </summary>
    private RectangleF DrawGroundPrice(RectangleF label, double minChaos, double maxChaos, bool allowDivines, GroundLabelSpace space)
    {
        if (!double.IsFinite(minChaos) || !double.IsFinite(maxChaos) || maxChaos <= 0) return RectangleF.Empty;
        label = new RectangleF(MathF.Round(label.X), MathF.Round(label.Y), MathF.Round(label.Width), MathF.Round(label.Height));
        if (label.Width <= 0 || label.Height <= 4) return RectangleF.Empty;
        var st = Settings.StyleSettings;
        var tier = GetPriceTier(Math.Max(minChaos, maxChaos));
        var textColor = TierTextColor(tier);
        var segments = PriceSegments(minChaos, maxChaos, allowDivines);

        // never let the text grow taller than the label it is docked to
        var baseLineHeight = Math.Max(1f, Graphics.MeasureText("0").Y);
        var fit = (label.Height - 4f) / baseLineHeight;
        var scale = Math.Clamp(Math.Min(Settings.GroundItemSettings.GroundPriceTextScale.Value, fit), 0.5f, 3f);

        using (Graphics.SetTextScale(scale))
        {
            const float padX = 7f, markGap = 4f, partGap = 5f;
            var textHeight = Graphics.MeasureText("0").Y;
            var mark = Math.Min(MarkSizeFor(textHeight), label.Height - 4);
            var width = MathF.Ceiling(padX * 2 + SegmentsWidth(segments, mark, markGap, partGap));
            if (space.Dock(label, width) is not { } plaque) return RectangleF.Empty;

            var (top, bottom, edge) = PricePlateColors(tier, st.PanelBackgroundColor);
            FillPricePlate(plaque, top, bottom);
            var border = tier == 4 && !st.FrameExtraValuableItems ? st.PanelBorderColor.Value : edge;
            Graphics.DrawFrame(plaque, border, 1);

            DrawSegments(segments, plaque.Left + padX, plaque.Center.Y, mark, markGap, partGap, textColor, st.NormalTextColor);
            return plaque;
        }
    }

    private sealed class GroundLabelSpace
    {
        private const int BandHeight = 32;
        private readonly Dictionary<int, List<RectangleF>> _bands = [];
        private Vector2 _display;

        public void Reset(Vector2 display)
        {
            _display = display;
            foreach (var band in _bands.Values) band.Clear();
        }

        public void Reserve(RectangleF rect)
        {
            if (!IsDrawableRect(rect) || rect.Bottom <= 0 || rect.Top >= _display.Y || rect.Right <= 0 || rect.Left >= _display.X) return;
            var first = (int)(MathF.Max(0, rect.Top) / BandHeight);
            var last = (int)(MathF.Min(rect.Bottom, _display.Y) / BandHeight);
            for (var band = first; band <= last; band++)
            {
                if (!_bands.TryGetValue(band, out var row)) _bands.Add(band, row = []);
                row.Add(rect);
            }
        }

        public RectangleF? Dock(RectangleF label, float width)
        {
            var plaque = new RectangleF(label.Right + 1, label.Top, width, label.Height);
            if (!IsFree(plaque))
            {
                plaque.X = label.Left - width - 1;
                if (!IsFree(plaque)) return null;
            }

            Reserve(plaque);
            return plaque;
        }

        private bool IsFree(RectangleF candidate)
        {
            if (!IsDrawableRect(candidate) || candidate.Left < 0 || candidate.Top < 0 ||
                candidate.Right > _display.X || candidate.Bottom > _display.Y) return false;
            var last = (int)(candidate.Bottom / BandHeight);
            for (var band = (int)(candidate.Top / BandHeight); band <= last; band++)
            {
                if (!_bands.TryGetValue(band, out var row)) continue;
                foreach (var rect in row)
                    if (candidate.Intersects(rect)) return false;
            }

            return true;
        }
    }

    #endregion
}
