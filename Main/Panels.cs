using ExileCore.PoEMemory;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using ExileCore.Shared.Helpers;
using Hexa.NET.ImGui;
using i16xaNe.Ninja.Enums;
using i16xaNe.Ninja.Settings;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Color = SharpDX.Color;
using RectangleF = SharpDX.RectangleF;

namespace i16xaNe.Ninja;

/// <summary>
/// One panel component for every summary the plugin draws: the stash tab value, the trade window, league and vendor windows
/// and the Ultimatum. A panel is a list of rows; the component measures them, places the panel and draws it.
/// Prices in panels carry the currency icon, never a letter.
/// </summary>
public partial class Main
{
    private enum PanelRowKind
    {
        Title,
        Subtitle,
        Rule,
        Heading,
        Price,
        Dual,
        Item,
    }

    /// <summary>How a price row is written: switching to divines when expensive, or always in one currency.</summary>
    private enum PriceMode
    {
        Auto,
        Chaos,
        Divine,
    }

    private enum PanelPlacement
    {
        /// <summary>The anchor is the top left corner.</summary>
        TopLeft,

        /// <summary>The anchor is the middle of the left edge.</summary>
        LeftCenter,

        /// <summary>Next to a window: right of it, or left of it when there is no room on the right.</summary>
        Beside,
    }

    private readonly record struct PanelRow(
        PanelRowKind Kind,
        string Text = null,
        double Value = 0,
        PriceMode Mode = PriceMode.Auto,
        Color? Color = null,
        bool Big = false,
        bool Signed = false,
        bool AllowDivines = true)
    {
        public static PanelRow Header(string text) => new(PanelRowKind.Title, text);
        public static PanelRow Sub(string text) => new(PanelRowKind.Subtitle, text);
        public static PanelRow Line() => new(PanelRowKind.Rule);
        public static PanelRow Heading(string text) => new(PanelRowKind.Heading, text);

        public static PanelRow Price(string caption, double chaos, PriceMode mode = PriceMode.Auto, Color? color = null, bool big = false) =>
            new(PanelRowKind.Price, caption, chaos, mode, color, big);

        /// <summary>A caption with the value in chaos and in divines, in two aligned columns.</summary>
        public static PanelRow Both(string caption, double chaos, Color? color = null, bool big = false, bool signed = false) =>
            new(PanelRowKind.Dual, caption, chaos, PriceMode.Auto, color, big, signed);

        public static PanelRow ItemRow(string name, double chaos, bool allowDivines = true) =>
            new(PanelRowKind.Item, name, chaos, PriceMode.Auto, null, false, false, allowDivines);
    }

    private const float PanelBigScale = 1.35f;

    /// <summary>The number of a price and whether it is in divines; null when divines are asked for but their price is unknown.</summary>
    private (string Text, bool Divine)? PanelValue(double chaos, PriceMode mode, bool allowDivines, bool signed)
    {
        var sign = chaos < 0 ? "-" : signed && chaos > 0 ? "+" : "";
        var abs = Math.Abs(chaos);
        switch (mode)
        {
            case PriceMode.Chaos:
                return (sign + FormatChaos(abs), false);
            case PriceMode.Divine:
                if (_divineValue <= 0) return null;
                var divines = abs / _divineValue;
                return (sign + FormatCompact(divines, divines >= 10 ? 1 : 2), true);
            default:
                var (text, inDivines) = FormatPrice(abs, allowDivines);
                return (sign + text, inDivines);
        }
    }

    /// <summary>Adds the most valuable items, as a heading and one row per item.</summary>
    private void AddTopItems(List<PanelRow> rows, IReadOnlyCollection<CustomItem> items)
    {
        if (items.Count == 0) return;
        rows.Add(PanelRow.Line());
        rows.Add(PanelRow.Heading(_labels.MostValuable));
        foreach (var item in items)
        {
            var name = item.ToString() + (item.CurrencyInfo.StackSize > 1 ? $" x{item.CurrencyInfo.StackSize}" : null);
            rows.Add(PanelRow.ItemRow(name, item.PriceData.MinChaosValue, !IsDivineOrb(item)));
        }
    }

    /// <summary>
    /// Measures, places and draws a panel. Returns where it is (or would be). Nothing is drawn when it would cover <paramref name="hideIfOverlaps"/>.
    /// </summary>
    /// <param name="moveId">Gives the panel a drag handle; the dragged distance is kept in the settings under this id</param>
    private RectangleF DrawPanel(Vector2 anchor, PanelPlacement placement, IReadOnlyList<PanelRow> rows, bool background = true,
        RectangleF? besideRect = null, RectangleF? hideIfOverlaps = null, string moveId = null)
    {
        var st = Settings.StyleSettings;
        const float padX = 14f, padY = 11f, ruleHeight = 15f, rowGap = 5f, captionGap = 24f, markGap = 5f, columnGap = 18f,
            minInnerWidth = 190f, maxNameWidth = 240f, smallScale = 0.9f;

        var lineHeight = Graphics.MeasureText("0").Y;
        float bigHeight;
        using (Graphics.SetTextScale(PanelBigScale)) bigHeight = Graphics.MeasureText("0").Y;
        float smallHeight;
        using (Graphics.SetTextScale(smallScale)) smallHeight = Graphics.MeasureText("0").Y;

        float Width(string text, float scale)
        {
            if (scale == 1f) return Graphics.MeasureText(text).X;
            using (Graphics.SetTextScale(scale)) return Graphics.MeasureText(text).X;
        }

        float MarkSize(bool big) => MarkSizeFor(big ? bigHeight : lineHeight);
        float CellWidth((string Text, bool Divine)? cell, bool big) => cell == null ? 0 : MarkSize(big) + markGap + Width(cell.Value.Text, big ? PanelBigScale : 1f);

        // ---- measure ----
        var count = rows.Count;
        var texts = new string[count];
        var first = new (string Text, bool Divine)?[count];
        var second = new (string Text, bool Divine)?[count];
        var heights = new float[count];
        float dualChaosWidth = 0, dualDivineWidth = 0, innerWidth = minInnerWidth;
        for (var i = 0; i < count; i++)
        {
            var row = rows[i];
            texts[i] = row.Text ?? "";
            switch (row.Kind)
            {
                case PanelRowKind.Title:
                case PanelRowKind.Heading:
                    heights[i] = lineHeight;
                    innerWidth = Math.Max(innerWidth, Width(texts[i], 1f));
                    break;
                case PanelRowKind.Subtitle:
                    heights[i] = smallHeight;
                    innerWidth = Math.Max(innerWidth, Width(texts[i], smallScale));
                    break;
                case PanelRowKind.Rule:
                    heights[i] = ruleHeight;
                    break;
                case PanelRowKind.Price:
                    first[i] = PanelValue(row.Value, row.Mode, row.AllowDivines, row.Signed);
                    heights[i] = row.Big ? bigHeight : lineHeight;
                    innerWidth = Math.Max(innerWidth, Width(texts[i], 1f) + captionGap + CellWidth(first[i], row.Big));
                    break;
                case PanelRowKind.Dual:
                    first[i] = PanelValue(row.Value, PriceMode.Chaos, true, row.Signed);
                    second[i] = PanelValue(row.Value, PriceMode.Divine, true, row.Signed);
                    heights[i] = row.Big ? bigHeight : lineHeight;
                    dualChaosWidth = Math.Max(dualChaosWidth, CellWidth(first[i], row.Big));
                    dualDivineWidth = Math.Max(dualDivineWidth, CellWidth(second[i], row.Big));
                    break;
                case PanelRowKind.Item:
                    first[i] = PanelValue(row.Value, PriceMode.Auto, row.AllowDivines, false);
                    texts[i] = FitText(texts[i], maxNameWidth);
                    heights[i] = lineHeight;
                    innerWidth = Math.Max(innerWidth, Width(texts[i], 1f) + captionGap + CellWidth(first[i], false));
                    break;
            }
        }

        var dualWidth = dualChaosWidth + (dualDivineWidth > 0 ? columnGap + dualDivineWidth : 0);
        for (var i = 0; i < count; i++)
        {
            if (rows[i].Kind == PanelRowKind.Dual) innerWidth = Math.Max(innerWidth, Width(texts[i], 1f) + captionGap + dualWidth);
        }

        innerWidth = MathF.Round(innerWidth);
        var height = padY * 2;
        for (var i = 0; i < count; i++)
        {
            height += heights[i];
            if (i < count - 1 && rows[i].Kind != PanelRowKind.Rule && rows[i + 1].Kind != PanelRowKind.Rule) height += rowGap;
        }

        // ---- place ----
        var edge = PanelInset + 1;
        var width = innerWidth + (padX + edge) * 2;
        height = MathF.Round(height + edge * 2);
        var display = ImGui.GetIO().DisplaySize;
        var (x, y) = placement switch
        {
            PanelPlacement.LeftCenter => (anchor.X, anchor.Y - height / 2f),
            PanelPlacement.Beside when besideRect is { } target =>
                (target.Right + 10 + width <= display.X ? target.Right + 10 : target.Left - 10 - width, target.Top),
            _ => (anchor.X, anchor.Y),
        };
        var (baseX, baseY) = (x, y);
        PanelOffset offset = null;
        if (moveId != null && st.PanelOffsets.TryGetValue(moveId, out offset))
        {
            x += offset.X;
            y += offset.Y;
        }

        x = Math.Clamp(x, 0, Math.Max(0, display.X - width));
        y = Math.Clamp(y, 0, Math.Max(0, display.Y - height));
        // while dragged, the screen edge stops the panel and the kept distance is what is really used, so dragging back
        // works at once. Otherwise the saved place is left alone: a panel pushed in by the edge for a moment (a taller
        // tooltip, a smaller window) returns to where the player put it
        if (_draggingPanel != null && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) _draggingPanel = null;
        if (offset != null && _draggingPanel == moveId)
        {
            offset.X = x - baseX;
            offset.Y = y - baseY;
        }

        var outer = new RectangleF(MathF.Round(x), MathF.Round(y), width, height);
        if (hideIfOverlaps is { } avoid && avoid.Intersects(outer)) return outer;

        // ---- draw ----
        if (background) DrawPanelChrome(outer);
        if (moveId != null) DrawPanelGrip(moveId, new RectangleF(outer.Right - PanelInset - 5 - 14, outer.Top + PanelInset + 4, 14, 16));

        var left = outer.Left + edge + padX;
        var right = left + innerWidth;
        var centerX = (left + right) / 2f;
        var titleColor = Mix(st.SemiValuableTextColor, st.ValuableTextColor, 0.45f);
        var mutedColor = Mix(st.NormalTextColor, Color.Black, 0.18f);
        var nameColor = Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.6f);

        void DrawCell(float cellRight, float rowTop, float rowHeight, (string Text, bool Divine) cell, Color color, bool big)
        {
            var scale = big ? PanelBigScale : 1f;
            var textWidth = Width(cell.Text, scale);
            var mark = MarkSize(big);
            var textX = cellRight - textWidth;
            DrawCurrencyMark(Snap(textX - markGap - mark / 2f, rowTop + rowHeight / 2f), mark, cell.Divine, color);
            using (Graphics.SetTextScale(scale))
            {
                Graphics.DrawText(cell.Text, Snap(textX, rowTop + (rowHeight - (big ? bigHeight : lineHeight)) / 2f), color);
            }
        }

        void DrawCaption(string text, float rowTop, float rowHeight, Color color) =>
            Graphics.DrawText(text, Snap(left, rowTop + (rowHeight - lineHeight) / 2f), color);

        var top = outer.Top + edge + padY;
        for (var i = 0; i < count; i++)
        {
            var row = rows[i];
            var h = heights[i];
            switch (row.Kind)
            {
                case PanelRowKind.Title:
                    Graphics.DrawText(texts[i], Snap(centerX, top), row.Color ?? titleColor, FontAlign.Center);
                    break;
                case PanelRowKind.Heading:
                    Graphics.DrawText(texts[i], Snap(centerX, top), row.Color ?? mutedColor, FontAlign.Center);
                    break;
                case PanelRowKind.Subtitle:
                    using (Graphics.SetTextScale(smallScale))
                        Graphics.DrawText(texts[i], Snap(centerX, top), row.Color ?? mutedColor, FontAlign.Center);
                    break;
                case PanelRowKind.Rule:
                    DrawPanelRule(left, right, top + ruleHeight / 2f);
                    break;
                case PanelRowKind.Price when first[i] is { } cell:
                    DrawCaption(texts[i], top, h, st.NormalTextColor);
                    DrawCell(right, top, h, cell, row.Color ?? DefaultValueColor(row.Mode, row.Value), row.Big);
                    break;
                case PanelRowKind.Dual:
                    DrawCaption(texts[i], top, h, st.NormalTextColor);
                    if (second[i] is { } divineCell)
                    {
                        DrawCell(right, top, h, divineCell, row.Color ?? st.ValuableTextColor.Value, row.Big);
                    }

                    if (first[i] is { } chaosCell)
                    {
                        var chaosRight = dualDivineWidth > 0 ? right - dualDivineWidth - columnGap : right;
                        DrawCell(chaosRight, top, h, chaosCell, row.Color ?? st.SemiValuableTextColor.Value, row.Big);
                    }

                    break;
                case PanelRowKind.Item when first[i] is { } itemCell:
                    DrawCaption(texts[i], top, h, nameColor);
                    DrawCell(right, top, h, itemCell, TierTextColor(GetPriceTier(row.Value)), false);
                    break;
            }

            top += h;
            if (i < count - 1 && row.Kind != PanelRowKind.Rule && rows[i + 1].Kind != PanelRowKind.Rule) top += rowGap;
        }

        return outer;
    }

    /// <summary>The panel whose grip is held right now; forgotten as soon as the mouse button is up, drawn or not.</summary>
    private string _draggingPanel;

    /// <summary>
    /// The drag handle in the top right corner of a panel: six dots. It is a tiny ImGui window, so the mouse is taken
    /// only over these few pixels and the game gets every other click. Drag to move, double click to put the panel back.
    /// </summary>
    private void DrawPanelGrip(string moveId, RectangleF grip)
    {
        var st = Settings.StyleSettings;
        var hovered = false;
        var dragging = false;

        ImGui.SetNextWindowPos(new Vector2(grip.X, grip.Y));
        ImGui.SetNextWindowSize(new Vector2(grip.Width, grip.Height));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.Begin($"##ninjaPriceGrip_{moveId}",
            ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse);
        try
        {
            ImGui.InvisibleButton("##grip", new Vector2(grip.Width, grip.Height));
            hovered = ImGui.IsItemHovered();
            dragging = ImGui.IsItemActive();
            if (dragging) _draggingPanel = moveId;
            else if (_draggingPanel == moveId) _draggingPanel = null;
            if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                st.PanelOffsets.Remove(moveId);
            }
            else if (dragging && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 2f))
            {
                // a real drag only: the hand shaking during a double click must not move the panel a pixel away again
                var delta = ImGui.GetIO().MouseDelta;
                if (delta != Vector2.Zero)
                {
                    if (!st.PanelOffsets.TryGetValue(moveId, out var offset)) st.PanelOffsets[moveId] = offset = new PanelOffset();
                    offset.X += delta.X;
                    offset.Y += delta.Y;
                }
            }
            if (hovered || dragging)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
                if (!dragging)
                {
                    ImGui.SetTooltip(_labels.MoveHint);
                }
            }
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleVar(3);
        }

        var color = hovered || dragging ? st.GoldAccentColor.Value : Alpha(st.PanelBorderColor, 0.9f);
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 2; column++)
            {
                Graphics.DrawBox(new RectangleF(grip.X + 4 + column * 5, grip.Y + 3 + row * 5, 2, 2), color);
            }
        }
    }

    private Color DefaultValueColor(PriceMode mode, double chaos)
    {
        var st = Settings.StyleSettings;
        return mode switch
        {
            PriceMode.Chaos => st.SemiValuableTextColor,
            PriceMode.Divine => st.ValuableTextColor,
            _ => GetPriceTier(chaos) == 1 ? st.SemiValuableTextColor : TierTextColor(GetPriceTier(chaos)),
        };
    }

    #region Price chip

    /// <summary>
    /// A small one line plaque: [caption] icon price. Used where a full panel does not fit: the currency exchange list, Expedition artifacts.
    /// </summary>
    private RectangleF DrawPriceChip(Vector2 anchor, bool alignRight, bool alignBottom, string caption, double chaos, Func<RectangleF, bool> hideIf = null,
        bool allowDivines = true)
    {
        var st = Settings.StyleSettings;
        const float padX = 6f, gap = 4f;
        var value = PanelValue(chaos, PriceMode.Auto, allowDivines, false);
        if (value is not { } cell) return default;

        var tier = GetPriceTier(chaos);
        var textColor = TierTextColor(tier);
        var textSize = Graphics.MeasureText(cell.Text);
        var height = MathF.Round(textSize.Y + 6);
        var mark = Math.Min(MarkSizeFor(textSize.Y), height - 4);
        var hasCaption = !string.IsNullOrEmpty(caption);
        var captionWidth = hasCaption ? Graphics.MeasureText(caption).X + gap + 1 : 0;
        var width = MathF.Round(padX * 2 + captionWidth + mark + gap + textSize.X);
        var rect = new RectangleF(MathF.Round(alignRight ? anchor.X - width : anchor.X), MathF.Round(alignBottom ? anchor.Y - height : anchor.Y), width, height);
        if (hideIf?.Invoke(rect) == true) return rect;

        if (tier == 4)
        {
            FillVertical(rect, st.PlateTopColor, st.PlateBottomColor);
        }
        else
        {
            Graphics.DrawBox(rect, st.PanelBackgroundColor);
        }

        Graphics.DrawFrame(rect, tier switch
        {
            4 => st.GoldAccentColor.Value,
            3 => Mix(st.GoldAccentColor, Color.Black, 0.1f),
            2 => Alpha(st.SemiValuableTextColor, 0.5f),
            _ => st.PanelBorderColor.Value,
        }, 1);

        var x = rect.Left + padX;
        var textY = rect.Center.Y - textSize.Y / 2f;
        if (hasCaption)
        {
            Graphics.DrawText(caption, Snap(x, textY), st.NormalTextColor);
            x += captionWidth;
        }

        DrawCurrencyMark(Snap(x + mark / 2f, rect.Center.Y), mark, cell.Divine, textColor);
        x += mark + gap;
        Graphics.DrawText(cell.Text, Snap(x, textY), textColor);
        return rect;
    }

    #endregion

    #region League and vendor windows

    /// <summary>
    /// A rectangle a panel can stand next to: not empty and not a screen-wide container (some game windows are children of one).
    /// </summary>
    private static bool IsWindowSized(RectangleF rect)
    {
        var display = ImGui.GetIO().DisplaySize;
        return rect is { Width: > 0, Height: > 0 } && rect.Width < display.X * 0.6f;
    }

    /// <summary>The league or vendor window whose items are priced, and its name. Null when none is open.</summary>
    private (Element Window, string Title, string Key)? GetOpenLeagueWindow()
    {
        // asked every frame while the stash is closed: plain checks, nothing allocated
        var ui = GameController.IngameState.IngameUi;
        var league = Settings.LeagueSpecificSettings;
        if (league.ShowTrappedStashPrices && ui.TrappedStashWindow is { IsVisible: true } trapped) return (trapped, _labels.TrappedStash, "trapped");
        if (league.ShowRitualWindowPrices && ui.RitualWindow is { IsVisible: true } ritual) return (ritual, _labels.Ritual, "ritual");
        if (league.ShowVillageRewardWindowPrices && ui.VillageRewardWindow is { IsVisible: true } village) return (village, _labels.Kingsmarch, "kingsmarch");
        if (league.ShowMercenaryInventoryPrices && ui.MercenaryEncounterWindow is { IsVisible: true } mercenary) return (mercenary, _labels.Mercenary, "mercenary");
        if (league.ShowPurchaseWindowPrices && ui.PurchaseWindow is { IsVisible: true } vendor) return (vendor, _labels.Vendor, "vendor");
        return null;
    }

    private (List<CustomItem> Source, int Count, List<CustomItem> Priced, double Total, List<CustomItem> Top) _leaguePanel;

    /// <summary>The summary panel of a league or vendor window: its name, what the offered items are worth, the most valuable of them.</summary>
    private void DrawLeagueWindowPanel(Element window, string title, string key, List<CustomItem> items)
    {
        if (!Settings.LeagueSpecificSettings.ShowWindowTotals) return;

        // the items are read anew every refresh (a new FormattedItemList); until then, and while as many of them are on
        // screen, the sums and the top are kept
        if (!ReferenceEquals(_leaguePanel.Source, FormattedItemList) || _leaguePanel.Count != items.Count)
        {
            var fresh = items.Where(x => x.ItemType != ItemTypes.None && x.Element != null).ToList();
            _leaguePanel = (FormattedItemList, items.Count, fresh, fresh.Sum(x => x.PriceData.MinChaosValue), GetTopValueItems(fresh).Take(3).ToList());
        }

        var (_, _, priced, total, top) = _leaguePanel;
        if (total <= 0) return;

        var windowRect = window?.GetClientRectCache ?? default;
        if (!IsWindowSized(windowRect))
        {
            // the grid that holds the items
            windowRect = default;
            foreach (var item in priced)
            {
                var parentRect = item.Element.Parent?.GetClientRectCache ?? item.Element.GetClientRectCache;
                windowRect = windowRect.Width > 0 ? RectangleF.Union(windowRect, parentRect) : parentRect;
            }
        }

        var rows = new List<PanelRow>
        {
            PanelRow.Header(title),
            PanelRow.Line(),
            PanelRow.Both(_labels.OnOfferCaption, total, big: true),
        };
        AddTopItems(rows, top);
        DrawPanel(default, PanelPlacement.Beside, rows, besideRect: windowRect, hideIfOverlaps: HoveredItemTooltipRect, moveId: $"league:{key}");
    }

    #endregion

    #region Ultimatum

    private sealed class UltimatumState
    {
        public int WavesDone;
        public double Earned;
        public bool EarnedFromServer;
        public List<CustomItem> EarnedTop = [];
        public double NextReward;
        public double LastReward;

        /// <summary>Priced reward items in the window's cells, for the price strips.</summary>
        public List<CustomItem> Shown = [];
    }

    private readonly Stopwatch _ultimatumTimer = Stopwatch.StartNew();
    private UltimatumState _ultimatumState;

    /// <summary>
    /// The Ultimatum: price strips on the rewards shown in its window and, from the first beaten wave on,
    /// a panel with what is earned, what the next wave adds and what is at stake.
    /// </summary>
    private void ProcessUltimatumPanel()
    {
        var panel = GameController.IngameState.IngameUi.UltimatumPanel;
        if (!Settings.LeagueSpecificSettings.ShowUltimatumOverlay || panel is not { IsVisible: true })
        {
            _ultimatumState = null;
            return;
        }

        // the window is read twice a second, the strips are drawn every frame from that read
        if (_ultimatumState == null || _ultimatumTimer.ElapsedMilliseconds > 500)
        {
            _ultimatumState = ReadUltimatumState(panel);
            _ultimatumTimer.Restart();
        }

        var state = _ultimatumState;
        if (Settings.PriceOverlaySettings.Show)
        {
            foreach (var item in state.Shown)
            {
                DrawItemPriceInline(item);
            }
        }

        // before the first wave there is nothing earned and nothing at stake
        if (state.WavesDone < 1 && state.Earned <= 0) return;

        var st = Settings.StyleSettings;
        var rows = new List<PanelRow> { PanelRow.Header(_labels.Ultimatum) };
        if (state.WavesDone > 0) rows.Add(PanelRow.Sub($"{_labels.WavesDone}: {state.WavesDone}"));
        rows.Add(PanelRow.Line());
        rows.Add(PanelRow.Both(state.EarnedFromServer ? _labels.Earned : $"{_labels.Earned} ({_labels.Cached})", state.Earned, big: true));

        if (state.NextReward > 0 || state.LastReward > 0)
        {
            rows.Add(PanelRow.Line());
            if (state.NextReward > 0) rows.Add(PanelRow.Price(_labels.NextWave, state.NextReward));
            if (state.LastReward > 0) rows.Add(PanelRow.Price(_labels.LastRound, state.LastReward));
            if (state.NextReward > 0) rows.Add(PanelRow.Price(_labels.IfYouPass, state.Earned + state.NextReward, color: st.ProfitColor.Value));
        }

        AddTopItems(rows, state.EarnedTop);

        DrawPanel(default, PanelPlacement.Beside, rows, besideRect: UltimatumAnchor(panel), hideIfOverlaps: HoveredItemTooltipRect, moveId: "ultimatum");
    }

    /// <summary>
    /// ExileApi finds the parts of the Ultimatum window by fixed child indices. While the window is still being built
    /// (the start of an encounter) those children are missing and its getters throw, so every read goes through here.
    /// </summary>
    private static T ReadOrDefault<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch
        {
            return default;
        }
    }

    /// <summary>Parts of the Ultimatum window that failed to read, and until when they are left alone.</summary>
    private readonly Dictionary<string, long> _ultimatumPartBlockedUntil = new();

    /// <summary>
    /// Reads one part of the Ultimatum window. A part that throws is not asked again for 3 seconds:
    /// ExileApi writes a log line for every failed lookup, asking every frame would flood the log.
    /// </summary>
    private T ReadUltimatumPart<T>(string part, Func<T> read)
    {
        var now = Environment.TickCount64;
        if (_ultimatumPartBlockedUntil.TryGetValue(part, out var until) && now < until) return default;
        try
        {
            return read();
        }
        catch
        {
            _ultimatumPartBlockedUntil[part] = now + 3000;
            return default;
        }
    }

    /// <summary>The items of one inventory of the Ultimatum window, empty when it cannot be read.</summary>
    private List<ExileCore.PoEMemory.Elements.InventoryElements.NormalInventoryItem> ItemsOf(
        string part, Func<VendorInventory> inventory, bool visibleOnly = false) =>
        ReadUltimatumPart(part, () =>
        {
            var found = inventory();
            if (found == null || visibleOnly && !found.IsVisible) return null;
            return found.VisibleInventoryItems?.Where(x => x != null).ToList();
        }) ?? [];

    /// <summary>The Ultimatum window, or the part of it with the modifier choices when the window element spans the screen.</summary>
    private static RectangleF UltimatumAnchor(ExileCore.PoEMemory.Elements.UltimatumPanel panel)
    {
        var rect = ReadOrDefault(() => panel.GetClientRectCache);
        if (IsWindowSized(rect)) return rect;
        try
        {
            var choices = panel.ChoicesPanel?.GetClientRectCache ?? default;
            if (IsWindowSized(choices)) return choices;
        }
        catch
        {
            // ignored: the panel is used as it is
        }

        return rect;
    }

    private UltimatumState ReadUltimatumState(ExileCore.PoEMemory.Elements.UltimatumPanel panel)
    {
        var state = new UltimatumState
        {
            // one modifier is chosen for every wave, so the active ones count the waves started and beaten
            WavesDone = ReadUltimatumPart("modifiers", () => panel.Modifiers?.Count ?? 0),
        };

        // the reward cells on screen: the earned rewards when that view is open, the next and the final reward otherwise
        var earnedOnScreen = ItemsOf("earned", () => panel.EarnedRewardsInventory, visibleOnly: true);
        var nextItems = GetValue(FormatItems(ItemsOf("next", () => panel.NextRewardInventory)));
        var lastItems = GetValue(FormatItems(ItemsOf("last", () => panel.LastRewardInventory)));
        var earnedShown = earnedOnScreen.Count > 0 ? GetValue(FormatItems(earnedOnScreen)) : null;
        var shown = earnedShown ?? nextItems.Concat(lastItems).ToList();
        state.Shown = shown.Where(x => x.PriceData.MinChaosValue > 0).ToList();

        List<CustomItem> earned = null;
        var serverInventory = ReadOrDefault(() => GameController.IngameState.ServerData.NPCInventories
            .FirstOrDefault(x => x?.Inventory?.InventType == InventoryTypeE.UltimatumEarnedRewards)?.Inventory);
        if (serverInventory != null)
        {
            earned = ReadOrDefault(() => serverInventory.Items.Where(x => x is { IsValid: true }).Select(x => new CustomItem(x, null)).ToList());
            if (earned != null)
            {
                GetValue(earned);
                state.EarnedFromServer = true;
            }
        }

        // otherwise what the earned rewards window showed the last time it was open
        earned ??= earnedShown ?? GetValue(FormatItems(ItemsOf("earned", () => panel.EarnedRewardsInventory)));

        state.Earned = earned.Sum(x => x.PriceData.MinChaosValue);
        state.EarnedTop = GetTopValueItems(earned).Take(3).ToList();
        state.NextReward = nextItems.Sum(x => x.PriceData.MinChaosValue);
        state.LastReward = lastItems.Sum(x => x.PriceData.MinChaosValue);
        return state;
    }

    #endregion

    #region ImGui windows

    private const int WindowStyleColors = 17;
    private const int WindowStyleVars = 6;

    /// <summary>The panel look for an ImGui window of the plugin: dark parchment, gold border and headers.</summary>
    private void PushWindowStyle()
    {
        var st = Settings.StyleSettings;
        var background = st.PanelBackgroundColor.Value;
        var border = st.PanelBorderColor.Value;
        var gold = st.GoldAccentColor.Value;
        var text = Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.6f);
        var frame = Mix(background, border, 0.25f);

        ImGui.PushStyleColor(ImGuiCol.WindowBg, background.ToImgui());
        ImGui.PushStyleColor(ImGuiCol.Border, border.ToImgui());
        ImGui.PushStyleColor(ImGuiCol.Text, text.ToImgui());
        ImGui.PushStyleColor(ImGuiCol.TitleBg, Mix(background, border, 0.35f).ToImgui());
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, Mix(background, border, 0.6f).ToImgui());
        ImGui.PushStyleColor(ImGuiCol.TitleBgCollapsed, background.ToImgui());
        ImGui.PushStyleColor(ImGuiCol.FrameBg, frame.ToImgui());
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Mix(frame, gold, 0.15f).ToImgui());
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Mix(frame, gold, 0.25f).ToImgui());
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, Mix(gold, Color.Black, 0.2f).ToImgui());
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, gold.ToImgui());
        ImGui.PushStyleColor(ImGuiCol.Header, Alpha(gold, 0.18f).ToImgui());
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, Alpha(gold, 0.3f).ToImgui());
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, Alpha(gold, 0.42f).ToImgui());
        ImGui.PushStyleColor(ImGuiCol.TableHeaderBg, Mix(background, border, 0.45f).ToImgui());
        ImGui.PushStyleColor(ImGuiCol.TableBorderStrong, border.ToImgui());
        ImGui.PushStyleColor(ImGuiCol.TableBorderLight, Alpha(border, 0.5f).ToImgui());
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 10));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(8, 4));
    }

    private static void PopWindowStyle()
    {
        ImGui.PopStyleVar(WindowStyleVars);
        ImGui.PopStyleColor(WindowStyleColors);
    }

    #endregion
}
