using Hexa.NET.ImGui;
using i16xaNe.Ninja.Settings;
using System;
using System.Collections.Generic;
using System.Numerics;
using Color = SharpDX.Color;
using RectangleF = SharpDX.RectangleF;

namespace i16xaNe.Ninja;

/// <summary>
/// The preview next to the settings: a drop alert, three item prices and a ground plaque, drawn from the current settings
/// so every change shows at once. The overlay itself draws behind the settings window, so these are ImGui copies of the
/// real pieces, built from the same sizes, colours, levels and price formatting.
/// </summary>
public partial class Main
{
    private int _pricePreviewContext;

    private static bool HasMenuPreview(string pageId) => pageId is "prices" or "ground" or "alerts" or "look" or "windows";

    private void DrawMenuPreview(string pageId, bool showTitle = true)
    {
        var width = ImGui.GetContentRegionAvail().X;
        if (width <= 36) return;

        if (showTitle) MenuColoredText(MenuTheme.Accent, T("Live preview", "Предпросмотр"));

        if (pageId is "prices" or "look" or "windows")
        {
            if (pageId == "windows")
            {
                PreviewCaption(T("Ritual", "Ритуал"));
                DrawCellsPreview(width, 2);
            }
            else
            {
                var selected = MenuTheme.Segmented("##pricePreviewContext",
                    [T("Backpack", "Рюкзак"), "Quad", T("Ritual", "Ритуал"), T("Stash", "Тайник")], _pricePreviewContext, width);
                if (selected >= 0) _pricePreviewContext = selected;
                DrawCellsPreview(width, _pricePreviewContext);
                PreviewCaption(T("Price colour by value, chaos", "Цвет цены по стоимости, хаос"));
                DrawLevelsPreview(width);
            }
        }

        if (pageId is "ground" or "look")
        {
            PreviewCaption(T("Ground label", "Подпись предмета на земле"));
            DrawGroundPreview(width);
        }

        if (pageId is "alerts" or "look")
        {
            PreviewCaption(T("Drop alert", "Уведомление о дропе"));
            DrawAlertPreview(width);
        }
    }

    private static void PreviewCaption(string text)
    {
        ImGui.Dummy(new Vector2(1, 4));
        MenuColoredText(MenuTheme.TextDim, text);
    }

    private double PreviewDivine
    {
        get
        {
            var divine = DivinePrice;
            return divine > 0 ? divine : 200;
        }
    }

    #region Drawing

    private static void PvText(ImDrawListPtr drawList, Vector2 position, string text, Color color, float scale) =>
        MenuTheme.AddText(drawList, ImGui.GetFontSize() * scale, new Vector2(MathF.Round(position.X), MathF.Round(position.Y)), ToU32(color), text);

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
        if (icon.Ready)
        {
            var min = Snap(center.X - half, center.Y - half);
            drawList.AddImage(icon.Texture, min, min + new Vector2(size));
        }
        else if (divine)
        {
            MenuDiamond(drawList, center, size, fallback);
        }
        else
        {
            drawList.AddCircleFilled(center, half, ToU32(fallback), 12);
        }
    }

    private static float PvSegmentsWidth(List<PriceSegment> segments, float scale, float mark, float markGap, float partGap)
    {
        var width = 0f;
        for (var i = 0; i < segments.Count; i++)
        {
            if (i > 0) width += partGap;
            if (segments[i].Divine != null) width += mark + markGap;
            width += MenuTheme.Measure(segments[i].Text, scale).X;
        }

        return width;
    }

    private void PvSegments(ImDrawListPtr drawList, List<PriceSegment> segments, float x, float centerY, float scale, float mark,
        float markGap, float partGap, Color color, Color separatorColor, bool skipMarks = false)
    {
        var textHeight = MenuTheme.Measure("0", scale).Y;
        for (var i = 0; i < segments.Count; i++)
        {
            if (i > 0) x += partGap;
            var segment = segments[i];
            if (segment.Divine is { } divine)
            {
                if (!skipMarks) PvMark(drawList, new Vector2(x + mark / 2f, centerY), mark, divine, color);
                x += mark + markGap;
            }

            PvText(drawList, new Vector2(x, centerY - textHeight / 2f), segment.Text, segment.Divine == null ? separatorColor : color, scale);
            x += MenuTheme.Measure(segment.Text, scale).X;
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
        var divine = PreviewDivine;
        var price = 139 * divine;
        var name = ToLocalName("Mageblood");
        // the colours by value are the real alert's
        var (tier, tierColor, border, _) = AlertLook(new DropAlert { MaxChaos = price });
        var look = new PvAlertLook(name, PriceSegments(price, price, true, sampleDivine: divine), tier, tierColor, border);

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
        var nameSize = MenuTheme.Measure(look.Name, scale);
        var mark = Math.Min(MarkSizeFor(nameSize.Y), nameSize.Y + 6 * s);
        var priceWidth = PvSegmentsWidth(look.Segments, scale, mark, markGap, partGap);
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
        PvSegments(drawList, look.Segments, max.X - padX - priceWidth, centerY, scale, mark, markGap, partGap, look.TierColor, st.NormalTextColor);
        return new Vector2(width, height);
    }

    private Vector2 PvAlertCard(ImDrawListPtr drawList, Vector2 at, float s, PvAlertLook look, bool draw)
    {
        var st = Settings.StyleSettings;
        float nameScale = s, priceScale = 1.5f * s;
        float padX = 16 * s, padY = 9 * s, arrowArea = 14 * s, arrowGap = 8 * s, lineGap = 3 * s, markGap = 6 * s, partGap = 8 * s;
        var nameSize = MenuTheme.Measure(look.Name, nameScale);
        var priceHeight = MenuTheme.Measure("0", priceScale).Y;
        var mark = Math.Min(MarkSizeFor(priceHeight), priceHeight + 4 * s);
        var priceWidth = PvSegmentsWidth(look.Segments, priceScale, mark, markGap, partGap);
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
        PvSegments(drawList, look.Segments, centerX - priceWidth / 2f, priceCenterY, priceScale, mark, markGap, partGap, look.TierColor, st.NormalTextColor);
        return new Vector2(width, height);
    }

    private Vector2 PvAlertCompact(ImDrawListPtr drawList, Vector2 at, float s, PvAlertLook look, bool draw)
    {
        var st = Settings.StyleSettings;
        var scale = 0.95f * s;
        float padX = 8 * s, markGap = 4 * s, partGap = 5 * s, nameGap = 9 * s, arrowGap = 6 * s, arrowArea = 12 * s;
        var nameSize = MenuTheme.Measure(look.Name, scale);
        var mark = Math.Min(MarkSizeFor(nameSize.Y), nameSize.Y + 2 * s);
        var priceWidth = PvSegmentsWidth(look.Segments, scale, mark, markGap, partGap);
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
        PvSegments(drawList, look.Segments, x, centerY, scale, mark, markGap, partGap, look.TierColor, st.NormalTextColor);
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
        var nameSize = MenuTheme.Measure(look.Name, scale);
        var mark = Math.Min(MarkSizeFor(nameSize.Y), nameSize.Y + 2 * s);
        var priceWidth = PvSegmentsWidth(look.Segments, scale, mark, markGap, partGap);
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
        PvSegments(drawList, look.Segments, x + stroke, centerY + stroke, scale, mark, markGap, partGap, outline, outline, skipMarks: true);
        PvSegments(drawList, look.Segments, x, centerY, scale, mark, markGap, partGap, look.TierColor, st.NormalTextColor);
        return new Vector2(width, height);
    }

    #endregion

    #region Items

    private (double Ordinary, double Valuable, double Extra) PreviewPriceExamples()
    {
        var v = Settings.VisualPriceSettings;
        double semi = v.SemiValuableColorThreshold.Value, valuable = v.ValuableColorThreshold.Value, extra = v.ExtraValuableColorThreshold.Value;
        var cheap = Math.Max(1, Math.Floor(semi * 0.4));
        var middle = Math.Max(1, valuable + Math.Floor(Math.Max(0, extra - valuable) * 0.08));
        return (cheap, middle, Math.Max(extra, PreviewDivine * 8));
    }

    /// <summary>A cheap, a valuable and an extra valuable item, picked by the value levels, with their price strips.</summary>
    private void DrawCellsPreview(float width, int context)
    {
        var quad = context == 1;
        var ritual = context == 2;
        var stash = Settings.StashValueSettings;
        var layout = context switch
        {
            1 => stash.GetPriceOverlayLayout(ExileCore.Shared.Enums.InventoryType.QuadStash),
            2 => TopInsideLayout,
            3 => stash.GetPriceOverlayLayout(_stashTabType),
            _ => BottomInsideLayout,
        };
        var show = layout.Enabled && (context != 0 || Settings.InventoryValueSettings.ShowItemPrices.Value) &&
                   (!ritual || Settings.LeagueSpecificSettings.ShowRitualWindowPrices.Value);
        var (ordinary, valuable, extra) = PreviewPriceExamples();
        if (quad) ordinary = Math.Min(ordinary, 9.7);
        var cells = new (double Chaos, Color Art)[]
        {
            (ordinary, new Color(180, 111, 214)), (valuable, new Color(63, 183, 168)), (extra, new Color(224, 178, 87)),
        };

        var gap = quad ? 1f : MathF.Min(14, width * 0.06f);
        var cell = MathF.Min(quad ? 35 : 62, (width - gap * 2) / 3);
        var stripHeight = PriceStripHeight(ImGui.GetTextLineHeight());
        if (quad) stripHeight = MathF.Min(QuadStripHeight(cell), stripHeight);
        var outside = show && Settings.PriceOverlaySettings.Show && layout.Edge == PriceOverlayEdge.Outside ? stripHeight + 3 : 0;
        var origin = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();
        var x = MathF.Round(origin.X + (width - (cell * 3 + gap * 2)) / 2f);
        var y = origin.Y + 4 + (layout.Vertical == PriceOverlayVertical.Top ? outside : 0);
        foreach (var (chaos, art) in cells)
        {
            PvCell(drawList, new Vector2(x, y), cell, chaos, art, layout, stripHeight, show, quad, ritual);
            x += cell + gap;
        }

        ImGui.Dummy(new Vector2(width, cell + 10 + outside));
    }

    private void PvCell(ImDrawListPtr drawList, Vector2 at, float size, double chaos, Color art,
        StashPriceOverlayLayout layout, float stripHeight, bool show, bool quad, bool ritual)
    {
        var st = Settings.StyleSettings;
        var min = at;
        var max = at + new Vector2(size);
        drawList.AddRectFilled(min, max, ToU32(new Color(12, 11, 9)));
        PvFrame(drawList, min, max, new Color(42, 37, 30));
        var artCenter = new Vector2(min.X + size / 2f, min.Y + size * (ritual ? 0.54f : 0.4f));
        drawList.AddCircleFilled(artCenter, size * 0.24f, ToU32(Alpha(art, 0.85f)), 24);
        drawList.AddCircleFilled(artCenter - new Vector2(size * 0.06f), size * 0.08f, ToU32(Alpha(Color.White, 0.35f)), 12);
        if (ritual)
            PvText(drawList, new Vector2(min.X + 4, max.Y - ImGui.GetTextLineHeight() * 0.8f), "1 250", new Color(190, 158, 217), 0.7f);

        // no strip where the overlay draws none: switched off, or a cheap item while cheap ones are hidden
        var overlay = Settings.PriceOverlaySettings;
        if (!show || !overlay.Show || !ShouldDrawItemPrice(chaos)) return;

        var tier = GetPriceTier(chaos);
        var strip = ItemStripBounds(new RectangleF(min.X, min.Y, size, size), size, stripHeight, layout, quad);
        if (strip.Height <= 2) return;
        var stripMin = new Vector2(strip.Left, strip.Top);
        var stripMax = new Vector2(strip.Right, strip.Bottom);

        var (top, bottom, edge) = PricePlateColors(tier, st.StripBackgroundColor);
        PvFillVertical(drawList, stripMin, stripMax, top, bottom);
        if (tier >= 3 || st.OutlineAllPrices)
        {
            if (layout.Edge == PriceOverlayEdge.Outside) PvFrame(drawList, stripMin, stripMax, edge);
            else
            {
                var edgeY = layout.Vertical == PriceOverlayVertical.Bottom ? strip.Top : strip.Bottom - 1;
                drawList.AddRectFilled(new Vector2(strip.Left, edgeY), new Vector2(strip.Right, edgeY + 1), ToU32(edge));
            }
        }
        if (tier == 4 && st.FrameExtraValuableItems) PvFrame(drawList, min, max, edge);

        var textColor = TierTextColor(tier);
        var divine = PreviewDivine;
        var (text, inDivines) = FormatStripPrice(chaos, allowDivines: true, russian: _menuRussian, sampleDivine: divine, quad: quad);
        var textSize = ImGui.CalcTextSize(text);
        var padding = quad ? MathF.Min(1, StripSidePadding(size)) : StripSidePadding(size);
        var available = size - padding * 2;
        var (icon, textScale) = quad
            ? FitQuadStripPrice(available, strip.Height, ImGui.CalcTextSize("888"), textSize.X)
            : FitStripPrice(available, strip.Height, textSize);
        var centerY = (stripMin.Y + stripMax.Y) / 2f;
        var x = min.X + padding;
        PvMark(drawList, new Vector2(x + icon / 2f, centerY), icon, inDivines, textColor);

        PvText(drawList, Snap(strip.Right - padding - textSize.X * textScale, centerY - textSize.Y * textScale / 2f), text, textColor, textScale);
    }

    #endregion

    #region Ground

    private void DrawGroundPreview(float width)
    {
        var (ordinary, valuable, extra) = PreviewPriceExamples();
        PvGroundLabel(width, T("Ring", "Кольцо"), ordinary, ordinary);
        PvGroundLabel(width, T("Scroll", "Свиток"), valuable, valuable);
        PvGroundLabel(width, T("Maul", "Булава"), 1, extra, unique: true);
    }

    private void PvGroundLabel(float width, string name, double minChaos, double maxChaos, bool unique = false)
    {
        var st = Settings.StyleSettings;
        var ground = Settings.GroundItemSettings;
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var nameSize = ImGui.CalcTextSize(name);
        var labelHeight = MathF.Round(nameSize.Y + 8);
        var labelWidth = MathF.Round(nameSize.X + 18);

        var priced = ground.PriceItemsOnGround && maxChaos >= Threshold(ground.ShowFrom) && (!ground.OnlyPriceUniquesOnGround || unique);
        var tier = GetPriceTier(maxChaos);
        var segments = priced ? PriceSegments(minChaos, maxChaos, true, sampleDivine: PreviewDivine) : null;
        var baseHeight = Math.Max(1f, nameSize.Y);
        var scale = Math.Clamp(Math.Min(ground.GroundPriceTextScale.Value, (labelHeight - 4f) / baseHeight), 0.5f, 3f);
        const float padX = 7f, markGap = 4f, partGap = 5f;
        var textHeight = MenuTheme.Measure("0", scale).Y;
        var mark = Math.Min(MarkSizeFor(textHeight), labelHeight - 4);
        var plaqueWidth = priced ? MathF.Ceiling(padX * 2 + PvSegmentsWidth(segments, scale, mark, markGap, partGap)) : 0f;

        var total = labelWidth + (priced ? plaqueWidth + 1 : 0);
        var fit = MathF.Min(1, (width - 20) / total);
        var highlight = unique && ground.HighlightBestDrop && maxChaos >= Threshold(ground.HighlightFrom);
        var topPad = highlight ? 13 : 3;
        var labelMin = new Vector2(MathF.Round(origin.X + (width - total * fit) / 2f), origin.Y + topPad);
        var labelMax = labelMin + new Vector2(labelWidth, labelHeight) * fit;
        var gold = st.GoldAccentColor.Value;

        var labelColor = unique ? new Color(175, 96, 37) : new Color(193, 189, 182);
        drawList.AddRectFilled(labelMin, labelMax, ToU32(new Color(0, 0, 0, 220)));
        PvFrame(drawList, labelMin, labelMax, Alpha(labelColor, 0.65f));
        PvText(drawList, labelMin + new Vector2(9, 4) * fit, name, labelColor, fit);

        if (priced)
        {
            var plaqueMin = new Vector2(labelMax.X + fit, labelMin.Y);
            var plaqueMax = plaqueMin + new Vector2(plaqueWidth, labelHeight) * fit;
            var centerY = (plaqueMin.Y + plaqueMax.Y) / 2f;
            var (top, bottom, edge) = PricePlateColors(tier, st.PanelBackgroundColor);
            PvFillVertical(drawList, plaqueMin, plaqueMax, top, bottom);
            PvFrame(drawList, plaqueMin, plaqueMax, tier == 4 && !st.FrameExtraValuableItems ? st.PanelBorderColor.Value : edge);
            PvSegments(drawList, segments, plaqueMin.X + padX * fit, centerY, scale * fit, mark * fit,
                markGap * fit, partGap * fit, TierTextColor(tier), st.NormalTextColor);
        }

        if (highlight)
        {
            var pulse = Pulse(1.1f);
            var right = labelMin.X + total * fit;
            drawList.AddRect(labelMin - new Vector2(3), new Vector2(right + 3, labelMax.Y + 3), ToU32(Alpha(gold, 0.32f + 0.35f * pulse)));
            var tip = new Vector2(MathF.Round((labelMin.X + right) / 2f), MathF.Round(labelMin.Y - 5 - 2 * pulse));
            drawList.AddTriangleFilled(tip, tip + new Vector2(-4, -5), tip + new Vector2(4, -5), ToU32(gold));
        }

        ImGui.Dummy(new Vector2(width, labelHeight * fit + topPad + 4));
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
