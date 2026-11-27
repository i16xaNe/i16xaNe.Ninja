using ExileCore.PoEMemory;
using ExileCore.PoEMemory.Elements;
using ExileCore.PoEMemory.Elements.InventoryElements;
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
        PanelOffset offset = null;
        if (moveId != null) st.PanelOffsets.TryGetValue(moveId, out offset);

        // the drag ends with the button, whether the panel is drawn or not
        if (_draggingPanel != null && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) _draggingPanel = null;
        var dragged = moveId != null && _draggingPanel == moveId;
        if (dragged)
        {
            // the place the panel is measured from stays where it was when the grip was taken: a panel beside a window
            // would otherwise jump to the other side of it, or follow the window's own jitter, under the hand
            if (_dragBase is { } frozen) (x, y) = (frozen.X, frozen.Y);
            else _dragBase = new Vector2(x, y);
        }

        var (baseX, baseY) = (x, y);
        if (dragged)
        {
            // the panel goes where the mouse is in this very frame: the grabbed point stays under the cursor, nothing lags a
            // frame behind and nothing is lost to a drag threshold. A few pixels of hand shake (a double click) move nothing
            var delta = ImGui.GetIO().MousePos - _dragStartMouse;
            if (!_dragMoved && delta.LengthSquared() >= 9f) _dragMoved = true;
            if (_dragMoved)
            {
                if (offset == null) st.PanelOffsets[moveId] = offset = new PanelOffset();
                offset.X = _dragStartOffset.X + delta.X;
                offset.Y = _dragStartOffset.Y + delta.Y;
            }
        }

        if (offset != null)
        {
            x += offset.X;
            y += offset.Y;
        }

        x = Math.Clamp(x, 0, Math.Max(0, display.X - width));
        y = Math.Clamp(y, 0, Math.Max(0, display.Y - height));
        // while dragged, the screen edge stops the panel and the kept distance is what is saved. Otherwise the saved place
        // is left alone: a panel pushed in by the edge for a moment (a taller tooltip, a smaller window) returns to where
        // the player put it
        if (dragged && offset != null)
        {
            offset.X = x - baseX;
            offset.Y = y - baseY;
        }

        var outer = new RectangleF(MathF.Round(x), MathF.Round(y), width, height);
        var grip = new RectangleF(outer.Right - PanelInset - 5 - 14, outer.Top + PanelInset + 4, 14, 16);
        // a panel steps aside for the tooltip of a hovered item, but never while its grip is pointed at or held:
        // a hidden panel has no grip, the mouse would fall through to the game, and the panel could never be taken
        if (hideIfOverlaps is { } avoid && avoid.Intersects(outer) && !(moveId != null && (_draggingPanel == moveId || MouseNear(grip, 6))))
            return outer;

        // ---- draw ----
        if (background) DrawPanelChrome(outer);
        if (moveId != null) DrawPanelGrip(moveId, grip);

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

    /// <summary>Where the mouse was pressed on the grip, and how far the panel was moved then.</summary>
    private Vector2 _dragStartMouse, _dragStartOffset;

    /// <summary>The mouse went further than a hand shakes during a double click: from then on the panel follows it.</summary>
    private bool _dragMoved;

    /// <summary>The place of the dragged panel before its offset, frozen for the length of the drag.</summary>
    private Vector2? _dragBase;

    /// <summary>The mouse is inside the rectangle grown by <paramref name="margin"/> on every side.</summary>
    private static bool MouseNear(RectangleF rect, float margin)
    {
        var mouse = ImGui.GetIO().MousePos;
        return mouse.X >= rect.Left - margin && mouse.X <= rect.Right + margin && mouse.Y >= rect.Top - margin && mouse.Y <= rect.Bottom + margin;
    }

    /// <summary>
    /// The drag handle in the top right corner of a panel: six dots. It is a tiny ImGui window, so the mouse is taken
    /// only over these few pixels and the game gets every other click. Drag to move, double click to put the panel back.
    /// </summary>
    private void DrawPanelGrip(string moveId, RectangleF grip)
    {
        var st = Settings.StyleSettings;
        var hovered = false;
        var dragging = _draggingPanel == moveId;

        // while dragged, the invisible window covers the whole screen: however fast the mouse goes, it stays over an ImGui
        // window, so the HUD keeps the mouse (the game gets no click, the release is seen) and the drag never breaks off
        var display = ImGui.GetIO().DisplaySize;
        var area = dragging ? new RectangleF(0, 0, display.X, display.Y) : grip;
        ImGui.SetNextWindowPos(new Vector2(area.X, area.Y));
        ImGui.SetNextWindowSize(new Vector2(area.Width, area.Height));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.Begin($"##ninjaPriceGrip_{moveId}",
            ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse);
        try
        {
            ImGui.InvisibleButton("##grip", new Vector2(area.Width, area.Height));
            hovered = ImGui.IsItemHovered();
            if (!dragging && hovered)
            {
                if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                {
                    st.PanelOffsets.Remove(moveId);
                }
                else if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    // the drag is kept by the plugin itself, from the press to the release: it does not depend on ImGui
                    // keeping the tiny button active from one frame to the next
                    _draggingPanel = moveId;
                    _dragStartMouse = ImGui.GetIO().MousePos;
                    _dragStartOffset = st.PanelOffsets.TryGetValue(moveId, out var start) ? new Vector2(start.X, start.Y) : Vector2.Zero;
                    _dragMoved = false;
                    _dragBase = null;
                    dragging = true;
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

        var (top, bottom, edge) = PricePlateColors(tier, st.PanelBackgroundColor);
        FillPricePlate(rect, top, bottom);
        Graphics.DrawFrame(rect, edge, 1);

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

    /// <summary>The open league or vendor window as last found, and when the windows were last looked through.</summary>
    private (long At, Element Window, string Key) _openLeagueWindow;

    /// <summary>
    /// The active league or vendor window and its name. Check the selected window every frame and throttle the search when none is open.
    /// </summary>
    private (Element Window, string Title, string Key)? GetOpenLeagueWindow()
    {
        var now = Environment.TickCount64;
        if (_openLeagueWindow.Window is { } window)
        {
            var key = _openLeagueWindow.Key;
            if (LeagueWindowWanted(key) && ReadOrDefault(() => window.IsVisible)) return (window, LeagueWindowTitle(key), key);
            _windowItemCache.Remove(key);
            _openLeagueWindow = default;
        }
        else if (now - _openLeagueWindow.At < 150)
        {
            return null;
        }

        var found = FindOpenLeagueWindow();
        _openLeagueWindow = (now, found?.Window, found?.Key);
        return found is { } open ? (open.Window, LeagueWindowTitle(open.Key), open.Key) : null;
    }

    private bool LeagueWindowWanted(string key)
    {
        var league = Settings.LeagueSpecificSettings;
        return key switch
        {
            "trapped" => league.ShowTrappedStashPrices,
            "ritual" => league.ShowRitualWindowPrices,
            "kingsmarch" => league.ShowVillageRewardWindowPrices,
            "mercenary" => league.ShowMercenaryInventoryPrices,
            "voyage" => league.ShowVoyageWindowPrices,
            "vendor" => league.ShowPurchaseWindowPrices,
            _ => false,
        };
    }

    private string LeagueWindowTitle(string key) => key switch
    {
        "trapped" => _labels.TrappedStash,
        "ritual" => _labels.Ritual,
        "kingsmarch" => _labels.Kingsmarch,
        "mercenary" => _labels.Mercenary,
        "voyage" => _labels == StyleLabels.Russian ? "НАГРАДЫ ЭКСПЕДИЦИИ В МОРЕ" : "VOYAGE REWARDS",
        _ => _labels.Vendor,
    };

    /// <summary>Looks through the windows; a window that cannot be read (ExileApi after a game patch) does not hide the others.</summary>
    private (Element Window, string Key)? FindOpenLeagueWindow()
    {
        var ui = GameController.IngameState.IngameUi;
        (Element, string)? Check(string key, Func<Element> window) =>
            LeagueWindowWanted(key) && ReadOrDefault(window) is { Address: not 0 } found && ReadOrDefault(() => found.IsVisible) ? (found, key) : null;

        return Check("trapped", () => ui.TrappedStashWindow) ??
               Check("ritual", () => ui.RitualWindow) ??
               Check("kingsmarch", () => ui.VillageRewardWindow) ??
               Check("mercenary", () => ui.MercenaryEncounterWindow) ??
               Check("voyage", () => ui.VoyageRewardWindow) ??
               Check("vendor", () => ui.PurchaseWindow is { TabContainer.VisibleStash.Address: not 0 } purchase ? purchase : null) ??
               Check("vendor", () => _offlineMerchant);
    }

    private void DrawLeagueWindowPrices()
    {
        if (!Settings.LeagueSpecificSettings.ShowWindowTotals && !Settings.PriceOverlaySettings.Show)
        {
            if (_openLeagueWindow.Key is { } last) _windowItemCache.Remove(last);
            _openLeagueWindow = default;
            return;
        }

        if (GetOpenLeagueWindow() is not { } open) return;
        var (window, title, key) = open;
        StashTabContainer tabs = window switch
        {
            VillageRewardWindow village => village.TabContainer,
            PurchaseWindow vendor => vendor.TabContainer,
            VoyageRewardWindow voyage => voyage.ItemContainer,
            StashElement merchant => merchant.StashTabContainer,
            _ => null,
        };
        var stash = window is StashElement offlineMerchant ? offlineMerchant.VisibleStash : tabs?.VisibleStash;
        var inventory = window is RitualWindow ritual ? ritual.InventoryElement : stash;
        var view = new WindowView(window.Address, inventory?.Address ?? 0, tabs?.VisibleStashIndex ?? 0,
            ReadOrDefault(() => stash?.NestedVisibleInventoryIndex) ?? -1);
        IEnumerable<NormalInventoryItem> Cells() => window switch
        {
            TrappedStashWindow trapped => trapped.Items,
            RitualWindow ritualWindow => ritualWindow.Items,
            MercenaryEncounterWindow mercenary => mercenary.Inventories?.SelectMany(inv =>
                ReadOrDefault(() => inv?.VisibleInventoryItems) ?? []),
            _ => stash?.VisibleInventoryItems,
        };

        var items = CachedVisibleItems(key, view, Cells);
        DrawLeagueWindowPanel(window, title, key, items);
        if (!StripsAllowed) return;
        var bounds = ReadOrDefault(() => inventory?.GetClientRectCache ?? window.GetClientRectCache);
        var area = IsWindowSized(bounds) ? bounds : (RectangleF?)null;
        // The game's tribute cost sits at the bottom of the Ritual reward.
        DrawWindowItemPrices(items, area, key == "ritual" ? TopInsideLayout : BottomInsideLayout);
    }

    private (List<CustomItem> Source, double Total, List<CustomItem> Top, RectangleF Grid) _leaguePanel;

    /// <summary>The summary panel of a league or vendor window: its name, what the offered items are worth, the most valuable of them.</summary>
    private void DrawLeagueWindowPanel(Element window, string title, string key, List<CustomItem> items)
    {
        if (!Settings.LeagueSpecificSettings.ShowWindowTotals) return;

        if (!ReferenceEquals(_leaguePanel.Source, items))
        {
            // the grid that holds the items, for a window that is no window sized rectangle itself: worked out with the
            // items, not every frame from the parents of every item
            var grid = default(RectangleF);
            foreach (var item in items)
            {
                var parentRect = ReadOrDefault(() => item.Element.Parent?.GetClientRectCache ?? item.Element.GetClientRectCache);
                if (parentRect.Width <= 0 || parentRect.Height <= 0) continue;
                grid = grid.Width > 0 ? RectangleF.Union(grid, parentRect) : parentRect;
            }

            _leaguePanel = (items, items.Where(x => x.PriceData.MinChaosValue > 0 && double.IsFinite(x.PriceData.MinChaosValue))
                .Sum(x => x.PriceData.MinChaosValue), GetTopValueItems(items).Take(3).ToList(), grid);
        }

        var (_, total, top, gridRect) = _leaguePanel;
        if (total <= 0) return;

        var windowRect = window?.GetClientRectCache ?? default;
        if (!IsWindowSized(windowRect)) windowRect = gridRect;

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
        public List<CustomItem> EarnedItems = [];
        public List<CustomItem> EarnedTop = [];
        public List<CustomItem> NextItems = [];
        public List<CustomItem> LastItems = [];
        public double NextReward;
        public double LastReward;
        public (CollectiveApiData Data, bool[] Rules) PriceSource;

        /// <summary>Priced reward items in the window's cells, for the price strips.</summary>
        public List<CustomItem> Shown = [];

        /// <summary>The window the panel stands next to, read with the rest: asked every frame it cost reads and could jump.</summary>
        public RectangleF Anchor;

        /// <summary>Something is known: the panel is shown. The window is open only between waves, so anything counts.</summary>
        public bool HasAnything => WavesDone > 0 || Earned > 0 || NextReward > 0 || LastReward > 0;

        /// <summary>The modifier choice is on screen (between waves): only then does the window change quickly.</summary>
        public bool ChoicesShown;
    }

    private readonly Stopwatch _ultimatumTimer = Stopwatch.StartNew();
    private UltimatumState _ultimatumState;

    /// <summary>When the Ultimatum window stopped being visible, 0 while it is.</summary>
    private long _ultimatumHiddenSince;

    /// <summary>When the Ultimatum window was last looked for while no encounter was going on.</summary>
    private long _ultimatumCheckedAt;

    /// <summary>
    /// The game rebuilds the Ultimatum window now and then, and it reads as closed for a frame or two: for so long the last
    /// read is kept, instead of the panel blinking out and being read anew from nothing.
    /// </summary>
    private const int UltimatumHideGraceMs = 400;

    /// <summary>
    /// The Ultimatum: price strips on the rewards shown in its window and, between the waves,
    /// a panel with what is earned, what the next wave adds and what is at stake.
    /// </summary>
    private void ProcessUltimatumPanel()
    {
        if (!Settings.LeagueSpecificSettings.ShowUltimatumOverlay)
        {
            _ultimatumState = null;
            return;
        }

        // no encounter going on (nearly always): the window is looked for a few times a second, not every frame
        var now = Environment.TickCount64;
        if (_ultimatumState == null && now - _ultimatumCheckedAt < 150) return;
        _ultimatumCheckedAt = now;

        var panel = ReadOrDefault(() => GameController.IngameState.IngameUi.UltimatumPanel);
        var visible = panel is { Address: not 0 } && ReadOrDefault(() => panel.IsVisible);
        if (!visible)
        {
            if (_ultimatumState == null) return;
            if (_ultimatumHiddenSince == 0) _ultimatumHiddenSince = now;
            if (now - _ultimatumHiddenSince > UltimatumHideGraceMs)
            {
                // closed for good: the next encounter starts from nothing
                _ultimatumState = null;
                _ultimatumRoundText = null;
                _ultimatumRoundMisses = 0;
                _ultimatumRoundSearchAt = 0;
                _ultimatumEarnedInventory = default;
                _ultimatumServerEarned = default;
                _ultimatumPartBlockedUntil.Clear();
                return;
            }
        }
        else
        {
            var reopened = _ultimatumHiddenSince != 0;
            _ultimatumHiddenSince = 0;
            // the window is read twice a second while the modifier choice is shown, every two seconds during a wave (nothing
            // in it changes then); the strips are drawn every frame from that read
            var interval = _ultimatumState is { ChoicesShown: false } ? 2000 : 500;
            if (reopened || _ultimatumState == null || _ultimatumState.PriceSource != PriceSource || _ultimatumTimer.ElapsedMilliseconds > interval)
            {
                _ultimatumState = ReadUltimatumState(panel, _ultimatumState);
                _ultimatumTimer.Restart();
            }
        }

        var state = _ultimatumState;
        // the cells of a window that reads as closed may be gone: no strips then, only the panel
        if (visible && StripsAllowed)
        {
            foreach (var item in state.Shown)
            {
                // the reward cells keep still: their rectangles are read with the window, twice a second
                DrawItemPriceInline(item, keptRect: true);
            }
        }

        if (!state.HasAnything) return;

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

        DrawPanel(default, PanelPlacement.Beside, rows, besideRect: state.Anchor, hideIfOverlaps: HoveredItemTooltipRect, moveId: "ultimatum");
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

    /// <summary>Parts of the Ultimatum window that failed to read: until when they are left alone, and how often in a row they failed.</summary>
    private readonly Dictionary<string, (long Until, int Failures)> _ultimatumPartBlockedUntil = new();

    /// <summary>
    /// Reads one part of the Ultimatum window; false when it could not be read, so the caller keeps what it knew. ExileApi
    /// writes a log line (with its stack) for every failed lookup, which is slow: a part that throws is left alone for a
    /// second, then two, four, up to eight while it keeps failing (a part this version of the window does not have), and
    /// asked at once again after it reads. A part that failed once while the window was being built is back within a second.
    /// </summary>
    private bool TryReadUltimatumPart<T>(string part, Func<T> read, out T value)
    {
        value = default;
        var now = Environment.TickCount64;
        _ultimatumPartBlockedUntil.TryGetValue(part, out var blocked);
        if (now < blocked.Until) return false;
        try
        {
            value = read();
            if (blocked.Failures > 0) _ultimatumPartBlockedUntil.Remove(part);
            return true;
        }
        catch
        {
            var failures = Math.Min(blocked.Failures + 1, 4);
            _ultimatumPartBlockedUntil[part] = (now + 1000L * (1 << (failures - 1)), failures);
            return false;
        }
    }

    /// <summary>
    /// The priced items of one inventory of the Ultimatum window and whether it is on screen; null when it cannot be read
    /// (an inventory that is there but empty is an empty list).
    /// </summary>
    private (List<CustomItem> Items, bool Visible)? PricedItemsOf(string part, Func<VendorInventory> inventory,
        Func<NormalInventoryItem> fallback = null)
    {
        if (TryReadUltimatumPart(part, () =>
            {
                var found = inventory();
                if (found is not { Address: not 0 }) return (Cells: null, Visible: false);
                return (Cells: found.VisibleInventoryItems?.Where(x => x != null).ToList(), Visible: found.IsVisible);
            }, out var read) && read.Cells is { Count: > 0 })
        {
            return (GetValue(FormatItems(read.Cells)), read.Visible);
        }

        if (fallback != null && ReadOrDefault(fallback) is { Address: not 0 } cell &&
            GetValue(FormatItems([cell])) is { Count: > 0 } items)
        {
            return (items, ReadOrDefault(() => cell.IsVisible));
        }

        return read.Cells != null ? ([], read.Visible) : null;
    }

    /// <summary>The "3/10" round text of the window, found once and kept while it still reads as a round.</summary>
    private Element _ultimatumRoundText;
    private long _ultimatumRoundSearchAt;

    /// <summary>How often in a row the round text was looked for and not found: the next search waits longer each time.</summary>
    private int _ultimatumRoundMisses;

    private static readonly System.Text.RegularExpressions.Regex UltimatumRoundRegex =
        new(@"(\d{1,2})\s*/\s*(\d{1,2})\s*$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The round the window offers modifiers for, from its "Round 3/10" text in any client language; 0 when not found.</summary>
    private int ReadUltimatumRound(Element window)
    {
        var round = RoundOf(_ultimatumRoundText);
        if (round > 0) return round;

        // the text is looked for in the whole window, a walk of hundreds of elements in one frame: once a second at first,
        // then every 2, 4, up to 8 seconds while it is not there (a window without it stuttered every second)
        var now = Environment.TickCount64;
        if (now - _ultimatumRoundSearchAt < 1000L * (1 << Math.Min(_ultimatumRoundMisses, 3))) return 0;
        _ultimatumRoundSearchAt = now;
        var budget = 800;
        _ultimatumRoundText = FindRoundText(window, 0, ref budget);
        round = RoundOf(_ultimatumRoundText);
        _ultimatumRoundMisses = round > 0 ? 0 : _ultimatumRoundMisses + 1;
        return round;

        static int RoundOf(Element element)
        {
            try
            {
                if (element is not { Address: not 0 }) return 0;
                var text = element.TextNoTags;
                if (string.IsNullOrEmpty(text) || text.Length > 40) return 0;
                var match = UltimatumRoundRegex.Match(text);
                if (!match.Success) return 0;
                var current = int.Parse(match.Groups[1].ValueSpan);
                var total = int.Parse(match.Groups[2].ValueSpan);
                return current >= 1 && current <= total && total <= 20 ? current : 0;
            }
            catch
            {
                return 0;
            }
        }

        static Element FindRoundText(Element element, int depth, ref int left)
        {
            if (element is not { Address: not 0 } || depth > 12 || --left < 0) return null;
            if (RoundOf(element) > 0) return element;
            IList<Element> children;
            try
            {
                var count = element.ChildCount;
                if (count <= 0 || count > 256) return null;
                children = element.Children;
            }
            catch
            {
                return null;
            }

            foreach (var child in children)
            {
                if (FindRoundText(child, depth + 1, ref left) is { } found) return found;
            }

            return null;
        }
    }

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

    /// <summary>The earned rewards kept by the server, by item entity: an item is read once, not on every refresh.</summary>
    private readonly Dictionary<long, CustomItem> _ultimatumEarnedCache = new();

    /// <summary>The server inventory of the earned rewards, and when it was last looked for.</summary>
    private (long FoundAt, ServerInventory Inventory) _ultimatumEarnedInventory;

    /// <summary>The earned rewards read from it, priced, and when.</summary>
    private (long At, List<CustomItem> Items) _ultimatumServerEarned;

    /// <summary>
    /// The earned rewards as priced items. Reading an item from the game is the costly part (a dozen components, every mod),
    /// and twice a second for the whole list made the overlay stutter: an item is read again only when its stack changes.
    /// </summary>
    private List<CustomItem> EarnedFromServer(IEnumerable<Entity> entities)
    {
        var result = new List<CustomItem>();
        var seen = new HashSet<long>();
        foreach (var entity in entities)
        {
            if (entity is not { IsValid: true }) continue;
            seen.Add(entity.Address);
            var stack = entity.TryGetComponent<ExileCore.PoEMemory.Components.Stack>(out var s) ? s.Size : 1;
            if (!_ultimatumEarnedCache.TryGetValue(entity.Address, out var item) || item.CurrencyInfo.StackSize != stack)
            {
                item = new CustomItem(entity, null);
                if (item.ReadFailed)
                {
                    _ultimatumEarnedCache.Remove(entity.Address);
                    result.Add(item);
                    continue;
                }

                _ultimatumEarnedCache[entity.Address] = item;
            }

            result.Add(item);
        }

        // rewards that are gone (a new encounter) leave the cache
        foreach (var gone in _ultimatumEarnedCache.Keys.Where(x => !seen.Contains(x)).ToList())
        {
            _ultimatumEarnedCache.Remove(gone);
        }

        return result;
    }

    /// <summary>
    /// Reads the Ultimatum window. Its parts are found by fixed child indices and fail now and then (the window is being
    /// built, rebuilt, a view switched): a part that could not be read keeps what the previous read knew, instead of
    /// dropping to nothing and taking the panel down with it.
    /// </summary>
    private UltimatumState ReadUltimatumState(ExileCore.PoEMemory.Elements.UltimatumPanel panel, UltimatumState previous)
    {
        var state = new UltimatumState { Anchor = UltimatumAnchor(panel), PriceSource = PriceSource };
        if (!IsWindowSized(state.Anchor) && previous != null) state.Anchor = previous.Anchor;
        // a choice that cannot be read counts as shown: the window is then read as often as before
        state.ChoicesShown = !TryReadUltimatumPart("choices", () => panel.ChoicesPanel is { IsVisible: true }, out var choicesShown) || choicesShown;

        // waves: the window offers the modifier of round N, so N - 1 are beaten. ExileApi 330 no longer gives the active
        // modifiers reliably; their count is used only when no round text is found
        var round = ReadOrDefault(() => ReadUltimatumRound(panel));
        if (round > 0)
        {
            state.WavesDone = round - 1;
        }
        else if (TryReadUltimatumPart("modifiers", () => panel.Modifiers?.Count ?? 0, out var modifiers) && modifiers > 0)
        {
            state.WavesDone = modifiers;
        }
        else
        {
            state.WavesDone = previous?.WavesDone ?? 0;
        }

        // the next and the final reward
        var nextView = PricedItemsOf("next", () => panel.NextRewardInventory, () => panel.NextRewardItem);
        var lastView = PricedItemsOf("last", () => panel.LastRewardInventory, () => panel.LastRewardItem);
        state.NextItems = nextView?.Items ?? previous?.NextItems ?? [];
        state.LastItems = lastView?.Items ?? previous?.LastItems ?? [];

        // the earned rewards: from the server first, it knows them whether their window is open or not. Its inventory is
        // found among all the NPC inventories (each asked for its type) once, looked for again every few seconds, and its
        // items are read every second and a half: they change only when a wave is won
        var earnedView = PricedItemsOf("earned", () => panel.EarnedRewardsInventory);
        List<CustomItem> earned = null;
        var now = Environment.TickCount64;
        if (now - _ultimatumEarnedInventory.FoundAt > (_ultimatumEarnedInventory.Inventory == null ? 2000 : 5000) &&
            TryReadUltimatumPart("server rewards", () => GameController.IngameState.ServerData.NPCInventories
                .FirstOrDefault(x => x?.Inventory?.InventType == InventoryTypeE.UltimatumEarnedRewards)?.Inventory, out var foundInventory))
        {
            if (!ReferenceEquals(foundInventory, _ultimatumEarnedInventory.Inventory)) _ultimatumServerEarned = default;
            _ultimatumEarnedInventory = (now, foundInventory);
        }

        if (_ultimatumEarnedInventory.Inventory is { } serverInventory &&
            (_ultimatumServerEarned.Items == null || now - _ultimatumServerEarned.At > 1500) &&
            TryReadUltimatumPart("server reward items", () => EarnedFromServer(serverInventory.Items), out var fromServer) &&
            fromServer != null)
        {
            _ultimatumServerEarned = (now, GetValue(fromServer));
        }

        if (_ultimatumEarnedInventory.Inventory != null && _ultimatumServerEarned.Items != null)
        {
            earned = _ultimatumServerEarned.Items;
            state.EarnedFromServer = true;
        }
        else if (earnedView is { Items.Count: > 0 } view)
        {
            // what the earned rewards window shows (or showed the last time it was open)
            earned = view.Items;
        }
        else if (previous != null)
        {
            earned = previous.EarnedItems;
            state.EarnedFromServer = previous.EarnedFromServer;
        }

        state.EarnedItems = earned ?? [];

        // the reward cells on screen: the earned rewards when that view is open, the next and the final reward otherwise
        var shown = earnedView is { Visible: true } open
            ? open.Items
            : (nextView is { Visible: true } next ? next.Items : []).Concat(lastView is { Visible: true } last ? last.Items : []);
        state.Shown = shown.Where(x => x.PriceData.MinChaosValue > 0).ToList();
        foreach (var item in state.Shown)
        {
            item.CellRect = item.Element == null ? default : ReadOrDefault(() => item.Element.GetClientRect());
        }

        if (earnedView is not { Visible: true } &&
            nextView is { Visible: true, Items: [{ Element: { } nextCell }] } &&
            lastView is { Visible: true, Items: [var currentReward] } && currentReward.PriceData.MinChaosValue > 0)
        {
            // The current reward can expose only its icon. Use the neighboring card's width and bottom edge.
            var nextCard = ReadOrDefault(() => nextCell.GetClientRect());
            currentReward.CellRect = AlignUltimatumRewardCard(currentReward.CellRect, nextCard);
        }

        if (previous?.PriceSource != state.PriceSource)
        {
            GetValue(state.EarnedItems);
            GetValue(state.NextItems);
            GetValue(state.LastItems);
        }
        state.Earned = state.EarnedItems.Sum(x => x.PriceData.MinChaosValue);
        state.EarnedTop = GetTopValueItems(state.EarnedItems).Take(3).ToList();
        state.NextReward = state.NextItems.Sum(x => x.PriceData.MinChaosValue);
        state.LastReward = state.LastItems.Sum(x => x.PriceData.MinChaosValue);
        return state;
    }

    private static RectangleF AlignUltimatumRewardCard(RectangleF reward, RectangleF nextCard)
    {
        if (!IsDrawableRect(reward) || !IsDrawableRect(nextCard) || nextCard.Height <= nextCard.Width ||
            reward.Width > nextCard.Width || reward.Top < nextCard.Top || reward.Bottom > nextCard.Bottom)
            return reward;

        return new RectangleF(reward.Center.X - nextCard.Width / 2, nextCard.Top, nextCard.Width, nextCard.Height);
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
