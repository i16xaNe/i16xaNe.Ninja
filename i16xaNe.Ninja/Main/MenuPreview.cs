using ImGuiNET;
using i16xaNe.Ninja.Settings;
using System;
using System.Collections.Generic;
using System.Numerics;
using Color = SharpDX.Color;

namespace i16xaNe.Ninja;

/// <summary>
/// The preview next to the settings: a drop alert, three item prices and a ground plaque, drawn from the current settings
/// so every change shows at once. The overlay itself draws behind the settings window, so these are ImGui copies of the
/// real pieces, built from the same sizes, colours, levels and price formatting.
/// </summary>
public partial class Main
{
    private void DrawMenuPreview()
    {
        var width = ImGui.GetContentRegionAvail().X;

        MenuTheme.Spaced(ImGui.GetWindowDrawList(), T("PREVIEW", "ПРЕДПРОСМОТР"), ImGui.GetCursorScreenPos(), MenuTheme.TextDim);
        ImGui.Dummy(new Vector2(1, ImGui.GetTextLineHeight() + 18));

        PreviewCaption(T("Drop alert", "Уведомление о дропе"));
        DrawAlertPreview(width);

        PreviewCaption(T("Price on an item", "Цена на предмете"));
        DrawCellsPreview(width);

        PreviewCaption(T("On the ground", "На земле"));
        DrawGroundPreview(width);

        PreviewCaption(T("Price colour by value", "Цвет цены по величине"));
        DrawLevelsPreview(width);

        // the hint in a dashed box, as in the other i16xaNe plugins
        ImGui.Dummy(new Vector2(1, 10));
        var hint = T(
            "The example follows the settings at once. The real alert can be shown on the screen from the Alerts page.",
            "Пример меняется сразу вместе с настройками. Настоящее уведомление можно показать на экране в разделе «Уведомления».");
        var lines = MenuTheme.Wrap(hint, width - 32);
        var line = ImGui.GetTextLineHeightWithSpacing();
        var min = ImGui.GetCursorScreenPos();
        var max = min + new Vector2(width, lines.Length * line + 26);
        var dl = ImGui.GetWindowDrawList();
        MenuTheme.DashedRect(dl, min, max, MenuTheme.SegmentBorder);
        for (var i = 0; i < lines.Length; i++) dl.AddText(min + new Vector2(16, 13 + i * line), MenuTheme.U32(MenuTheme.TextDim), lines[i]);
        ImGui.Dummy(max - min + new Vector2(0, 4));
    }

    private static void PreviewCaption(string text)
    {
        ImGui.Dummy(new Vector2(1, 4));
        MenuColoredText(MenuTheme.TextDim, text);
    }

    private double PreviewDivine => _divineValue > 0 ? _divineValue : 200;

    #region Drawing

    private static Vector2 PvMeasure(string text, float scale) => ImGui.CalcTextSize(text) * scale;

    private static void PvText(ImDrawListPtr drawList, Vector2 position, string text, Color color, float scale) =>
        drawList.AddText(ImGui.GetFont(), ImGui.GetFontSize() * scale, new Vector2(MathF.Round(position.X), MathF.Round(position.Y)), ToU32(color), text);

    private static void PvFillVertical(ImDrawListPtr drawList, Vector2 min, Vector2 max, Color top, Color bottom) =>
        drawList.AddRectFilledMultiColor(min, max, ToU32(top), ToU32(top), ToU32(bottom), ToU32(bottom));

    private static void PvFillHorizontal(ImDrawListPtr drawList, Vector2 min, Vector2 max, Color left, Color right) =>
        drawList.AddRectFilledMultiColor(min, max, ToU32(left), ToU32(right), ToU32(right), ToU32(left));

    /// <summary>A one pixel line that fades out towards both ends.</summary>
    private static void PvFadingLine(ImDrawListPtr drawList, float left, float right, float y, Color color)
    {
        var mid = (left + right) / 2f;
        var clear = Alpha(color, 0);
        PvFillHorizontal(drawList, new Vector2(left, y), new Vector2(mid, y + 1), clear, color);
        PvFillHorizontal(drawList, new Vector2(mid, y), new Vector2(right, y + 1), color, clear);
    }

    private static void PvFrame(ImDrawListPtr drawList, Vector2 min, Vector2 max, Color color) =>
        drawList.AddRect(min, max, ToU32(color));

    /// <summary>The currency icon centred on a point, or the drawn disc / diamond while there is no icon.</summary>
    private void PvMark(ImDrawListPtr drawList, Vector2 center, float size, bool divine, Color fallback)
    {
        var icon = divine ? _divineIcon : _chaosIcon;
        var half = size / 2f;
        center = new Vector2(MathF.Round(center.X), MathF.Round(center.Y));
        if (icon.Ready)
        {
            drawList.AddImage(icon.TextureId, center - new Vector2(half), center + new Vector2(half));
        }
        else if (divine)
        {
            MenuDiamond(drawList, center, size + 1, fallback);
        }
        else
        {
            drawList.AddCircleFilled(center, half, ToU32(fallback), 12);
        }
    }

    private static float PvSegmentsWidth(List<PriceSegment> segments, float scale, float mark, bool marks, float markGap, float partGap)
    {
        var width = 0f;
        for (var i = 0; i < segments.Count; i++)
        {
            if (i > 0) width += partGap;
            if (marks && segments[i].Divine != null) width += mark + markGap;
            width += PvMeasure(segments[i].Text, scale).X;
        }

        return width;
    }

    private void PvSegments(ImDrawListPtr drawList, List<PriceSegment> segments, float x, float centerY, float scale, float mark, bool marks,
        float markGap, float partGap, Color color, Color separatorColor, bool skipMarks = false)
    {
        var textHeight = PvMeasure("0", scale).Y;
        for (var i = 0; i < segments.Count; i++)
        {
            if (i > 0) x += partGap;
            var segment = segments[i];
            if (marks && segment.Divine is { } divine)
            {
                if (!skipMarks) PvMark(drawList, new Vector2(x + mark / 2f, centerY), mark, divine, color);
                x += mark + markGap;
            }

            PvText(drawList, new Vector2(x, centerY - textHeight / 2f), segment.Text, segment.Divine == null ? separatorColor : color, scale);
            x += PvMeasure(segment.Text, scale).X;
        }
    }

    /// <summary>The arrow towards a drop, pointing up and to the right in the preview.</summary>
    private static void PvArrow(ImDrawListPtr drawList, Vector2 center, float scale, Color color)
    {
        var direction = Vector2.Normalize(new Vector2(0.8f, -0.6f));
        var side = new Vector2(-direction.Y, direction.X);
        var tip = center + direction * 7f * scale;
        var notch = center - direction * 2.5f * scale;
        var left = center - direction * 5f * scale + side * 5.5f * scale;
        var right = center - direction * 5f * scale - side * 5.5f * scale;
        // two triangles: the arrow head is not convex
        drawList.AddTriangleFilled(tip, left, notch, ToU32(color));
        drawList.AddTriangleFilled(tip, notch, right, ToU32(color));
    }

    /// <summary>Golden frames that breathe around the most valuable alert.</summary>
    private void PvGlow(ImDrawListPtr drawList, Vector2 min, Vector2 max, int rings, float strength, float scale)
    {
        var gold = Settings.StyleSettings.GoldAccentColor.Value;
        var pulse = Pulse(0.9f);
        for (var k = 1; k <= rings; k++)
        {
            var grow = new Vector2(MathF.Round(k * 2f * scale));
            PvFrame(drawList, min - grow, max + grow, Alpha(gold, (strength - k * 0.15f) * (0.5f + 0.5f * pulse)));
        }
    }

    #endregion

    #region Alert

    private void DrawAlertPreview(float width)
    {
        var alerts = Settings.DropAlertSettings;
        var st = Settings.StyleSettings;
        var price = 139 * PreviewDivine;
        var name = ToLocalName("Mageblood");
        var segments = PriceSegments(price, price, true, letters: false);
        var tier = GetPriceTier(price);
        var gold = st.GoldAccentColor.Value;
        var look = new PvAlertLook(
            name, segments, tier,
            tier == 1 ? st.SemiValuableTextColor.Value : TierTextColor(tier),
            tier switch
            {
                4 => gold,
                3 => Mix(gold, Color.Black, 0.1f),
                2 => Alpha(st.SemiValuableTextColor, 0.55f),
                _ => st.PanelBorderColor.Value,
            });

        // the size setting as it is, shrunk only when the alert would not fit the pane
        var scale = Math.Clamp(alerts.Scale.Value, 0.5f, 3f);
        var size = PvAlert(default, Vector2.Zero, alerts.Style.Value, scale, look, false);
        if (size.X > width - 16)
        {
            scale *= (width - 16) / size.X;
            size = PvAlert(default, Vector2.Zero, alerts.Style.Value, scale, look, false);
        }

        var origin = ImGui.GetCursorScreenPos();
        var boxHeight = MathF.Max(size.Y + 20, 60);
        var at = new Vector2(MathF.Round(origin.X + (width - size.X) / 2f), MathF.Round(origin.Y + (boxHeight - size.Y) / 2f));
        var drawList = ImGui.GetWindowDrawList();
        if (!alerts.Enabled)
        {
            drawList.PushClipRect(origin, origin + new Vector2(width, boxHeight), true);
            PvAlert(drawList, at, alerts.Style.Value, scale, look, true);
            // switched off: shown dimmed
            drawList.AddRectFilled(origin, origin + new Vector2(width, boxHeight), MenuTheme.U32(MenuTheme.Alpha(MenuTheme.PreviewBg, 0.7f)));
            drawList.PopClipRect();
        }
        else
        {
            PvAlert(drawList, at, alerts.Style.Value, scale, look, true);
        }

        ImGui.Dummy(new Vector2(width, boxHeight));
    }

    private sealed record PvAlertLook(string Name, List<PriceSegment> Segments, int Tier, Color TierColor, Color Border);

    /// <summary>One alert in a style; returns its size, and draws it when <paramref name="draw"/>. The same sizes as the real ones.</summary>
    private Vector2 PvAlert(ImDrawListPtr drawList, Vector2 at, string style, float s, PvAlertLook look, bool draw) => style switch
    {
        DropAlertSettings.StyleCard => PvAlertCard(drawList, at, s, look, draw),
        DropAlertSettings.StyleCompact => PvAlertCompact(drawList, at, s, look, draw),
        DropAlertSettings.StyleMinimal => PvAlertMinimal(drawList, at, s, look, draw),
        _ => PvAlertBanner(drawList, at, s, look, draw),
    };

    private Vector2 PvAlertBanner(ImDrawListPtr drawList, Vector2 at, float s, PvAlertLook look, bool draw)
    {
        var st = Settings.StyleSettings;
        var scale = 1.12f * s;
        float padX = 12 * s, arrowArea = 16 * s, nameGap = 26 * s, markGap = 5 * s, partGap = 6 * s, arrowGap = 8 * s;
        var nameSize = PvMeasure(look.Name, scale);
        var mark = Math.Min(MarkSizeFor(nameSize.Y), nameSize.Y + 6 * s);
        var priceWidth = PvSegmentsWidth(look.Segments, scale, mark, true, markGap, partGap);
        var height = MathF.Round(nameSize.Y + 12 * s);
        var width = MathF.Round(Math.Max(280 * s, padX * 2 + arrowArea + arrowGap + nameSize.X + nameGap + priceWidth));
        if (!draw) return new Vector2(width, height);

        var min = at;
        var max = at + new Vector2(width, height);
        if (look.Tier >= 3) PvGlow(drawList, min, max, 3, 0.55f, s);
        if (look.Tier == 4) PvFillVertical(drawList, min, max, st.PlateTopColor, st.PlateBottomColor);
        else drawList.AddRectFilled(min, max, ToU32(st.PanelBackgroundColor));
        PvFrame(drawList, min, max, look.Border);
        PvFrame(drawList, min + new Vector2(PanelInset), max - new Vector2(PanelInset), Alpha(look.Border, 0.3f));
        drawList.AddRectFilled(min + Vector2.One, new Vector2(min.X + 1 + MathF.Max(2, MathF.Round(2 * s)), max.Y - 1), ToU32(Alpha(look.TierColor, 0.9f)));

        var centerY = (min.Y + max.Y) / 2f;
        PvArrow(drawList, new Vector2(min.X + padX + arrowArea / 2f, centerY), s, look.TierColor);
        PvText(drawList, new Vector2(min.X + padX + arrowArea + arrowGap, centerY - nameSize.Y / 2f), look.Name,
            Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.75f), scale);
        PvSegments(drawList, look.Segments, max.X - padX - priceWidth, centerY, scale, mark, true, markGap, partGap, look.TierColor, st.NormalTextColor);
        return new Vector2(width, height);
    }

    private Vector2 PvAlertCard(ImDrawListPtr drawList, Vector2 at, float s, PvAlertLook look, bool draw)
    {
        var st = Settings.StyleSettings;
        float nameScale = s, priceScale = 1.5f * s;
        float padX = 16 * s, padY = 9 * s, arrowArea = 14 * s, arrowGap = 8 * s, lineGap = 3 * s, markGap = 6 * s, partGap = 8 * s;
        var nameSize = PvMeasure(look.Name, nameScale);
        var priceHeight = PvMeasure("0", priceScale).Y;
        var mark = Math.Min(MarkSizeFor(priceHeight), priceHeight + 4 * s);
        var priceWidth = PvSegmentsWidth(look.Segments, priceScale, mark, true, markGap, partGap);
        var width = MathF.Round(Math.Max(300 * s, padX * 2 + Math.Max(arrowArea + arrowGap + nameSize.X, priceWidth)));
        var height = MathF.Round(padY * 2 + nameSize.Y + lineGap + Math.Max(priceHeight, mark));
        if (!draw) return new Vector2(width, height);

        var min = at;
        var max = at + new Vector2(width, height);
        if (look.Tier >= 3) PvGlow(drawList, min, max, 3, 0.6f, s);
        if (look.Tier == 4) PvFillVertical(drawList, min, max, st.PlateTopColor, st.PlateBottomColor);
        else PvFillVertical(drawList, min, max, Mix(st.PanelBackgroundColor, look.Border, 0.08f), st.PanelBackgroundColor);
        PvFrame(drawList, min, max, look.Border);
        PvFrame(drawList, min + new Vector2(PanelInset), max - new Vector2(PanelInset), Alpha(look.Border, 0.3f));
        PvFadingLine(drawList, min.X + 2, max.X - 2, min.Y + 1, look.TierColor);
        PvFadingLine(drawList, min.X + 12 * s, max.X - 12 * s, min.Y + 2, Alpha(look.TierColor, 0.5f));
        if (look.Tier >= 3)
        {
            var stud = Mix(st.GoldAccentColor, Color.Black, 0.1f);
            var studSize = MathF.Max(5, 7 * s);
            MenuDiamond(drawList, min, studSize, stud);
            MenuDiamond(drawList, new Vector2(max.X, min.Y), studSize, stud);
            MenuDiamond(drawList, new Vector2(min.X, max.Y), studSize, stud);
            MenuDiamond(drawList, max, studSize, stud);
        }

        var centerX = (min.X + max.X) / 2f;
        var nameTop = min.Y + padY;
        var nameLeft = centerX - (arrowArea + arrowGap + nameSize.X) / 2f;
        PvArrow(drawList, new Vector2(nameLeft + arrowArea / 2f, nameTop + nameSize.Y / 2f), s, look.TierColor);
        PvText(drawList, new Vector2(nameLeft + arrowArea + arrowGap, nameTop), look.Name, Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.6f), nameScale);
        var priceCenterY = nameTop + nameSize.Y + lineGap + Math.Max(priceHeight, mark) / 2f;
        PvSegments(drawList, look.Segments, centerX - priceWidth / 2f, priceCenterY, priceScale, mark, true, markGap, partGap, look.TierColor, st.NormalTextColor);
        return new Vector2(width, height);
    }

    private Vector2 PvAlertCompact(ImDrawListPtr drawList, Vector2 at, float s, PvAlertLook look, bool draw)
    {
        var st = Settings.StyleSettings;
        var scale = 0.95f * s;
        float padX = 8 * s, markGap = 4 * s, partGap = 5 * s, nameGap = 9 * s, arrowGap = 6 * s, arrowArea = 12 * s;
        var nameSize = PvMeasure(look.Name, scale);
        var mark = Math.Min(MarkSizeFor(nameSize.Y), nameSize.Y + 2 * s);
        var priceWidth = PvSegmentsWidth(look.Segments, scale, mark, true, markGap, partGap);
        var height = MathF.Round(nameSize.Y + 6 * s);
        var width = MathF.Round(padX * 2 + priceWidth + nameGap + nameSize.X + arrowGap + arrowArea);
        if (!draw) return new Vector2(width, height);

        var min = at;
        var max = at + new Vector2(width, height);
        var centerY = (min.Y + max.Y) / 2f;
        if (look.Tier >= 3) PvGlow(drawList, min, max, 2, 0.5f, s);
        drawList.AddRectFilled(min, max, ToU32(Alpha(look.Tier == 4 ? st.PlateBottomColor.Value : st.PanelBackgroundColor.Value, 0.85f)));
        PvFrame(drawList, min, max, Alpha(look.Border, 0.85f));
        drawList.AddRectFilled(min + Vector2.One, new Vector2(min.X + 1 + MathF.Max(2, MathF.Round(2 * s)), max.Y - 1), ToU32(look.TierColor));

        var x = min.X + padX;
        PvSegments(drawList, look.Segments, x, centerY, scale, mark, true, markGap, partGap, look.TierColor, st.NormalTextColor);
        x += priceWidth + nameGap;
        PvText(drawList, new Vector2(x, centerY - nameSize.Y / 2f), look.Name, Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.5f), scale);
        x += nameSize.X + arrowGap;
        PvArrow(drawList, new Vector2(x + arrowArea / 2f, centerY), s, Alpha(look.TierColor, 0.9f));
        return new Vector2(width, height);
    }

    private Vector2 PvAlertMinimal(ImDrawListPtr drawList, Vector2 at, float s, PvAlertLook look, bool draw)
    {
        var st = Settings.StyleSettings;
        var scale = 1.15f * s;
        float markGap = 5 * s, partGap = 6 * s, gap = 10 * s, arrowArea = 14 * s, shadowReach = 40 * s;
        var nameSize = PvMeasure(look.Name, scale);
        var mark = Math.Min(MarkSizeFor(nameSize.Y), nameSize.Y + 2 * s);
        var priceWidth = PvSegmentsWidth(look.Segments, scale, mark, true, markGap, partGap);
        var width = MathF.Round(arrowArea + gap + nameSize.X + gap + priceWidth);
        var height = MathF.Round(nameSize.Y + 4 * s);
        if (!draw) return new Vector2(width, height);

        var min = at;
        var max = at + new Vector2(width, height);
        var centerY = (min.Y + max.Y) / 2f;
        var outline = Alpha(Color.Black, 0.85f);
        var stroke = MathF.Max(1, MathF.Round(s));

        // a shadow that fades out to both sides
        var shadowLeft = min.X - shadowReach;
        var shadowRight = max.X + shadowReach;
        var shadowMid = (shadowLeft + shadowRight) / 2f;
        PvFillHorizontal(drawList, new Vector2(shadowLeft, min.Y), new Vector2(shadowMid, max.Y), Alpha(Color.Black, 0), Alpha(Color.Black, 0.45f));
        PvFillHorizontal(drawList, new Vector2(shadowMid, min.Y), new Vector2(shadowRight, max.Y), Alpha(Color.Black, 0.45f), Alpha(Color.Black, 0));

        var x = min.X;
        PvArrow(drawList, new Vector2(x + arrowArea / 2f, centerY), s, look.TierColor);
        x += arrowArea + gap;
        var nameY = centerY - nameSize.Y / 2f;
        foreach (var shift in new[] { new Vector2(-stroke, 0), new Vector2(stroke, 0), new Vector2(0, -stroke), new Vector2(0, stroke) })
        {
            PvText(drawList, new Vector2(x, nameY) + shift, look.Name, outline, scale);
        }

        PvText(drawList, new Vector2(x, nameY), look.Name, Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.8f), scale);
        x += nameSize.X + gap;
        PvSegments(drawList, look.Segments, x + stroke, centerY + stroke, scale, mark, true, markGap, partGap, outline, outline, skipMarks: true);
        PvSegments(drawList, look.Segments, x, centerY, scale, mark, true, markGap, partGap, look.TierColor, st.NormalTextColor);
        return new Vector2(width, height);
    }

    #endregion

    #region Items

    /// <summary>A cheap, a valuable and an extra valuable item, picked by the value levels, with their price strips.</summary>
    private void DrawCellsPreview(float width)
    {
        var v = Settings.VisualPriceSettings;
        double semi = v.SemiValuableColorThreshold.Value, valuable = v.ValuableColorThreshold.Value, extra = v.ExtraValuableColorThreshold.Value;
        var cheap = Math.Max(1, Math.Floor(semi * 0.4));
        var middle = valuable * 2.5 < extra ? Math.Round(valuable * 2.5) : Math.Round((valuable + extra) / 2);
        var top = Math.Max(extra * 2.5, PreviewDivine * 3.4);
        var cells = new (double Chaos, Color Art)[] { (cheap, new Color(180, 111, 214)), (Math.Max(middle, 1), new Color(63, 183, 168)), (top, new Color(224, 178, 87)) };

        const float cell = 62f, gap = 14f;
        var origin = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();
        var x = MathF.Round(origin.X + (width - (cell * 3 + gap * 2)) / 2f);
        var y = origin.Y + 4;
        foreach (var (chaos, art) in cells)
        {
            PvCell(drawList, new Vector2(x, y), cell, chaos, art);
            x += cell + gap;
        }

        ImGui.Dummy(new Vector2(width, cell + 10));
    }

    private void PvCell(ImDrawListPtr drawList, Vector2 at, float size, double chaos, Color art)
    {
        var st = Settings.StyleSettings;
        var min = at;
        var max = at + new Vector2(size);
        drawList.AddRectFilled(min, max, ToU32(new Color(12, 11, 9)));
        PvFrame(drawList, min, max, new Color(42, 37, 30));
        var artCenter = new Vector2(min.X + size / 2f, min.Y + size * 0.4f);
        drawList.AddCircleFilled(artCenter, size * 0.24f, ToU32(Alpha(art, 0.85f)), 24);
        drawList.AddCircleFilled(artCenter - new Vector2(size * 0.06f), size * 0.08f, ToU32(Alpha(Color.White, 0.35f)), 12);

        if (!Settings.PriceOverlaySettings.Show) return;

        var tier = GetPriceTier(chaos);
        var gold = st.GoldAccentColor.Value;
        var stripHeight = MathF.Max(Math.Abs(Settings.PriceOverlaySettings.BoxHeight.Value), MathF.Round(ImGui.GetTextLineHeight()) + 2);
        var stripMin = new Vector2(min.X, max.Y - stripHeight);
        var stripMax = max;

        // inside the cell at the bottom, as most stash tabs have it: the edge facing the art is the top one
        if (tier == 4)
        {
            PvFillVertical(drawList, stripMin, stripMax, st.PlateTopColor, st.PlateBottomColor);
            drawList.AddRectFilled(stripMin, new Vector2(stripMax.X, stripMin.Y + 1), ToU32(gold));
            if (st.FrameExtraValuableItems)
            {
                PvFrame(drawList, min, max, Mix(gold, Color.Black, 0.25f));
                PvFrame(drawList, min + Vector2.One, max - Vector2.One, Alpha(st.ExtraValuableTextColor, 0.2f));
            }
        }
        else
        {
            var dark = st.StripBackgroundColor.Value;
            var fade = MathF.Round(stripHeight * 0.45f);
            PvFillVertical(drawList, stripMin, new Vector2(stripMax.X, stripMin.Y + fade), Alpha(dark, 0), dark);
            drawList.AddRectFilled(new Vector2(stripMin.X, stripMin.Y + fade), stripMax, ToU32(dark));
            if (tier >= 2) PvFadingLine(drawList, stripMin.X, stripMax.X, stripMin.Y, Alpha(TierTextColor(tier), tier == 3 ? 0.9f : 0.4f));
            if (st.OutlineAllPrices && tier < 2) PvFadingLine(drawList, stripMin.X, stripMax.X, stripMin.Y, Alpha(st.NormalTextColor, 0.3f));
        }

        var textColor = TierTextColor(tier);
        var (text, inDivines) = FormatPrice(chaos);
        text += CurrencyLetter(inDivines);
        var textSize = ImGui.CalcTextSize(text);
        var glyph = Math.Min(MarkSizeFor(textSize.Y), stripHeight - 2);
        const float gap = 3f;
        var contentWidth = glyph + gap + textSize.X;
        var showGlyph = ShowCurrencySymbol && contentWidth <= size - 2;
        if (!showGlyph) contentWidth = textSize.X;
        var centerY = (stripMin.Y + stripMax.Y) / 2f;
        var x = min.X + (size - contentWidth) / 2f;
        if (showGlyph)
        {
            PvMark(drawList, new Vector2(x + glyph / 2f, centerY), glyph, inDivines, textColor);
            x += glyph + gap;
        }

        if (tier == 4 && (size - contentWidth) / 2f >= 13)
        {
            MenuDiamond(drawList, new Vector2(min.X + 7, centerY), 5, gold);
            MenuDiamond(drawList, new Vector2(max.X - 7, centerY), 5, gold);
        }

        PvText(drawList, new Vector2(x, centerY - textSize.Y / 2f), text, textColor, 1f);
    }

    #endregion

    #region Ground

    /// <summary>An unidentified unique on the ground: its label, the price range plaque docked to it and the glow of the best drop.</summary>
    private void DrawGroundPreview(float width)
    {
        var st = Settings.StyleSettings;
        var ground = Settings.GroundItemSettings;
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();

        var name = ToLocalName("Jagged Maul");
        var nameSize = ImGui.CalcTextSize(name);
        var labelHeight = MathF.Round(nameSize.Y + 8);
        var labelWidth = MathF.Round(nameSize.X + 18);

        // the price, sized as next to a real label: never taller than the label
        double minChaos = 1, maxChaos = 8 * PreviewDivine;
        var priced = ground.PriceItemsOnGround && maxChaos >= Threshold(ground.ShowFrom);
        var tier = GetPriceTier(maxChaos);
        var marks = ShowCurrencySymbol;
        var segments = PriceSegments(minChaos, maxChaos, true, ShowCurrencyLetter);
        var baseHeight = Math.Max(1f, nameSize.Y);
        var scale = Math.Clamp(Math.Min(ground.GroundPriceTextScale.Value, (labelHeight - 4f) / baseHeight), 0.5f, 3f);
        const float padX = 7f, markGap = 4f, partGap = 5f;
        var textHeight = PvMeasure("0", scale).Y;
        var mark = marks ? Math.Min(MarkSizeFor(textHeight), labelHeight - 4) : 0f;
        var plaqueWidth = priced ? MathF.Round(padX * 2 + PvSegmentsWidth(segments, scale, mark, marks, markGap, partGap)) : 0f;

        var total = labelWidth + (priced ? plaqueWidth - 1 : 0);
        var labelMin = new Vector2(MathF.Round(origin.X + (width - total) / 2f), origin.Y + 18);
        var labelMax = labelMin + new Vector2(labelWidth, labelHeight);

        // the glow and the marker of the most valuable drop
        if (ground.HighlightBestDrop && maxChaos >= Threshold(ground.HighlightFrom))
        {
            var gold = st.GoldAccentColor.Value;
            var pulse = Pulse(1.1f);
            for (var k = 1; k <= 4; k++)
            {
                var grow = new Vector2(1f + k * 2f);
                drawList.AddRect(labelMin - grow, labelMax + grow, ToU32(Alpha(gold, (0.95f - k * 0.2f) * (0.45f + 0.55f * pulse))), 0, ImDrawFlags.None, k == 1 ? 2 : 1);
            }

            var tip = new Vector2(MathF.Round((labelMin.X + labelMax.X) / 2f), MathF.Round(labelMin.Y - 6 - 3 * pulse));
            drawList.AddTriangleFilled(tip, tip + new Vector2(-6, -8), tip + new Vector2(6, -8), ToU32(gold));
        }

        // the game's own label of a unique
        var unique = new Color(175, 96, 37);
        drawList.AddRectFilled(labelMin, labelMax, ToU32(new Color(0, 0, 0, 220)));
        PvFrame(drawList, labelMin, labelMax, unique);
        PvText(drawList, new Vector2(labelMin.X + 9, labelMin.Y + 4), name, unique, 1f);

        if (priced)
        {
            var plaqueMin = new Vector2(labelMax.X - 1, labelMin.Y);
            var plaqueMax = plaqueMin + new Vector2(plaqueWidth, labelHeight);
            var gold = st.GoldAccentColor.Value;
            if (tier == 4) PvFillVertical(drawList, plaqueMin, plaqueMax, st.PlateTopColor, st.PlateBottomColor);
            else drawList.AddRectFilled(plaqueMin, plaqueMax, ToU32(tier == 3 ? Mix(st.PanelBackgroundColor, st.ValuableTextColor, 0.06f) : st.PanelBackgroundColor.Value));
            PvFrame(drawList, plaqueMin, plaqueMax, tier switch
            {
                4 => gold,
                3 => Mix(gold, Color.Black, 0.1f),
                2 => Alpha(st.SemiValuableTextColor, 0.5f),
                _ => st.PanelBorderColor.Value,
            });
            if (tier == 4 && st.FrameExtraValuableItems)
            {
                PvFrame(drawList, labelMin - new Vector2(3), plaqueMax + new Vector2(3), gold);
            }

            PvSegments(drawList, segments, plaqueMin.X + padX, (plaqueMin.Y + plaqueMax.Y) / 2f, scale, mark, marks, markGap, partGap, TierTextColor(tier),
                st.NormalTextColor);
        }

        ImGui.Dummy(new Vector2(width, labelHeight + 30));
    }

    #endregion

    #region Levels

    /// <summary>The value scale: four colour bands with the chaos value each level starts at.</summary>
    private void DrawLevelsPreview(float width)
    {
        var st = Settings.StyleSettings;
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        const float barHeight = 8f;
        var left = origin.X + 6;
        var right = origin.X + width - 6;
        var y = origin.Y + 6;
        var span = right - left;

        // fixed proportions: the numbers are far apart (30, 50, 500), a true scale would hide the first bands
        float[] cuts = [0.22f, 0.42f, 0.66f];
        var x0 = left;
        var x1 = left + span * cuts[0];
        var x2 = left + span * cuts[1];
        var x3 = left + span * cuts[2];
        drawList.AddRectFilled(new Vector2(x0, y), new Vector2(x1, y + barHeight), ToU32(Alpha(st.NormalTextColor, 0.35f)));
        drawList.AddRectFilled(new Vector2(x1, y), new Vector2(x2, y + barHeight), ToU32(Alpha(st.SemiValuableTextColor, 0.6f)));
        drawList.AddRectFilled(new Vector2(x2, y), new Vector2(x3, y + barHeight), ToU32(st.ValuableTextColor));
        PvFillHorizontal(drawList, new Vector2(x3, y), new Vector2(right, y + barHeight), st.PlateTopColor, st.PlateBottomColor);
        PvFrame(drawList, new Vector2(x3, y), new Vector2(right, y + barHeight), Alpha(st.GoldAccentColor, 0.7f));

        var levels = new[]
        {
            (X: x1, Level: 1, Color: st.SemiValuableTextColor.Value),
            (X: x2, Level: 2, Color: st.ValuableTextColor.Value),
            (X: x3, Level: 3, Color: st.ExtraValuableTextColor.Value),
        };
        foreach (var (x, level, color) in levels)
        {
            MenuDiamond(drawList, new Vector2(x, y + barHeight / 2f), 10, st.GoldAccentColor);
            var text = FormatCompact(LevelFloor(level), 0);
            var size = ImGui.CalcTextSize(text);
            PvText(drawList, new Vector2(x - size.X / 2f, y + barHeight + 6), text, color, 1f);
        }

        ImGui.Dummy(new Vector2(width, barHeight + ImGui.GetTextLineHeight() + 16));
    }

    #endregion
}
