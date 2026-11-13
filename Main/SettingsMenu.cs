using ExileCore.Shared.Enums;
using ExileCore.Shared.Nodes;
using ImGuiNET;
using i16xaNe.Ninja.Enums;
using i16xaNe.Ninja.Settings;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Color = SharpDX.Color;

namespace i16xaNe.Ninja;

/// <summary>
/// The settings menu, in the look of i16xaNe.UltimatumHelper: a sidebar with the sections and the language at the bottom,
/// the settings of a section as rows (label left, control right) with the rest behind "All settings of the section",
/// and a live preview on the right. Colours from the ExileApi theme or the built-in dark gold (<see cref="MenuTheme"/>).
/// </summary>
public partial class Main
{
    private const float MenuItemWidth = 230f;
    private const float SidebarWidth = 230f;
    private const float PreviewWidth = 340f;
    private static readonly string[] VerticalLabelsEn = ["Top", "Bottom"];
    private static readonly string[] VerticalLabelsRu = ["Сверху", "Снизу"];
    private static readonly string[] EdgeLabelsEn = ["Outside the cell", "Inside the cell"];
    private static readonly string[] EdgeLabelsRu = ["Снаружи ячейки", "Внутри ячейки"];

    // always in English: it is shown when Russian letters cannot be drawn
    private const string CyrillicFontHint =
        "The ExileApi font has no Cyrillic letters, so Russian text would be shown as ????. To fix: ExileApi settings > Core > Fonts > glyph range > Cyrillic, then Apply.";

    private bool _menuRussian;
    private int _menuPage;
    private bool _menuShowAll;

    private sealed record MenuPage(string Id, string English, string Russian, string HintEnglish, string HintRussian, Action Simple, Action Details);

    private MenuPage[] _menuPages;

    private MenuPage[] MenuPages => _menuPages ??=
    [
        new("prices", "Prices", "Цены",
            "The price strip on items in the stash, the inventory and in league and vendor windows, and the colour of a price by its value.",
            "Полоса с ценой на предметах в стеше, инвентаре и окнах лигмеханик, и цвет цены по её величине.",
            DrawPricesPage, DrawPricesDetails),
        new("ground", "Ground", "Земля",
            "Prices next to ground labels and a glow around the most valuable drop.",
            "Цены рядом с лейблами и свечение самого дорогого.",
            DrawGroundPage, DrawGroundDetails),
        new("alerts", "Alerts", "Уведомления",
            "A banner at the top of the screen until a valuable item is picked up, with an arrow to it.",
            "Плашка вверху экрана, пока ценный предмет не подобран, со стрелкой к нему.",
            DrawAlertsPage, DrawAlertsDetails),
        new("sound", "Sound", "Звук",
            "A sound when something valuable drops.",
            "Звук, когда падает ценное.",
            DrawSoundPage, DrawSoundDetails),
        new("panels", "Panels", "Панели",
            "Totals and summaries next to windows. Drag a panel by the dots in its corner, double click them to put it back.",
            "Суммы и сводки рядом с окнами. Панель двигается за точки в углу, двойной щелчок по ним - вернуть на место.",
            DrawPanelsPage, DrawPanelsDetails),
        new("look", "Look", "Вид",
            "Colours of the menu and of the overlay, finishing touches.",
            "Цвета меню и оверлея, мелочи оформления.",
            DrawLookPage, DrawLookDetails),
        new("league", "League", "Лига",
            "Where the prices come from and when they are reloaded.",
            "Откуда берутся цены и когда они обновляются.",
            DrawLeaguePage, DrawLeagueDetails),
        new("other", "Other", "Прочее",
            "Which item types are priced, and debugging.",
            "Какие типы предметов оценивать, и отладка.",
            DrawOtherPage, null),
    ];

    public override void DrawSettings()
    {
        _menuRussian = UseRussianCaptions();
        var pages = MenuPages;
        _menuPage = Math.Clamp(_menuPage, 0, pages.Length - 1);

        var available = ImGui.GetContentRegionAvail();
        var width = MathF.Max(640f, available.X);
        var height = MathF.Max(640f, available.Y - 4);
        var origin = ImGui.GetCursorScreenPos();
        // a narrow window puts the preview under the settings instead of next to them
        var showPreview = width >= SidebarWidth + 400 + PreviewWidth;
        var pageWidth = width - SidebarWidth - (showPreview ? PreviewWidth : 0);

        MenuTheme.PushTheme(Settings.StyleSettings.MenuFromTheme.Value);
        try
        {
            var dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(origin, origin + new Vector2(width, height), MenuTheme.U32(MenuTheme.Bg));
            dl.AddRectFilled(origin, origin + new Vector2(SidebarWidth, height), MenuTheme.U32(MenuTheme.SidebarBg));
            if (showPreview)
                dl.AddRectFilled(origin + new Vector2(width - PreviewWidth, 0), origin + new Vector2(width, height), MenuTheme.U32(MenuTheme.PreviewBg));
            dl.AddLine(origin + new Vector2(SidebarWidth, 0), origin + new Vector2(SidebarWidth, height), MenuTheme.U32(MenuTheme.Frame));
            if (showPreview)
                dl.AddLine(origin + new Vector2(width - PreviewWidth, 0), origin + new Vector2(width - PreviewWidth, height), MenuTheme.U32(MenuTheme.Frame));
            dl.AddRect(origin, origin + new Vector2(width, height), MenuTheme.U32(MenuTheme.Frame), 0, ImDrawFlags.None, 1.5f);

            ImGui.SetCursorScreenPos(origin);
            MenuChild("##ninjaSidebar", new Vector2(SidebarWidth, height), ImGuiChildFlags.None,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground, () => DrawMenuNav(height));

            ImGui.SetCursorScreenPos(origin + new Vector2(SidebarWidth, 0));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(30, 26));
            try
            {
                MenuChild("##ninjaPage", new Vector2(pageWidth, height), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoBackground, () =>
                {
                    DrawMenuPage(pages[_menuPage]);
                    if (showPreview) return;
                    ImGui.Dummy(new Vector2(1, 24));
                    DrawMenuPreview();
                });

                if (showPreview)
                {
                    ImGui.SetCursorScreenPos(origin + new Vector2(width - PreviewWidth, 0));
                    MenuChild("##ninjaPreview", new Vector2(PreviewWidth, height), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoBackground,
                        DrawMenuPreview);
                }
            }
            finally
            {
                ImGui.PopStyleVar();
            }
        }
        finally
        {
            MenuTheme.PopTheme();
        }

        ImGui.SetCursorScreenPos(origin + new Vector2(0, height + 4));
        ImGui.Dummy(new Vector2(width, 1));
    }

    /// <summary>A child window; always closed, and a failing page is reported instead of breaking the whole menu.</summary>
    private void MenuChild(string id, Vector2 size, ImGuiChildFlags childFlags, ImGuiWindowFlags windowFlags, Action draw)
    {
        var visible = ImGui.BeginChild(id, size, childFlags, windowFlags);
        try
        {
            if (visible) draw();
        }
        catch (Exception ex)
        {
            MenuColoredText(Settings.StyleSettings.LossColor, ex.Message);
            if (_menuErrorLogged != ex.Message)
            {
                _menuErrorLogged = ex.Message;
                LogError($"i16xaNe.Ninja settings menu: {ex}");
            }
        }
        finally
        {
            ImGui.EndChild();
        }
    }

    private string _menuErrorLogged;

    /// <summary>A colour as ImGui packs it.</summary>
    private static uint ToU32(Color c) => ((uint)c.A << 24) | ((uint)c.B << 16) | ((uint)c.G << 8) | c.R;

    #region Sidebar

    private void DrawMenuNav(float height)
    {
        var dl = ImGui.GetWindowDrawList();
        var o = ImGui.GetWindowPos();

        MenuTheme.SmallCaps(dl, "i16xaNe.Ninja", o + new Vector2(28, 30), 1.3f, MenuTheme.Gold);
        dl.AddLine(o + new Vector2(0, 86), o + new Vector2(SidebarWidth, 86), MenuTheme.U32(MenuTheme.Separator));

        var pages = MenuPages;
        var y = 100f;
        for (var i = 0; i < pages.Length; i++)
        {
            var label = T(pages[i].English, pages[i].Russian);
            var min = o + new Vector2(14, y);
            var size = new Vector2(SidebarWidth - 28, 42);
            ImGui.SetCursorScreenPos(min);
            if (ImGui.InvisibleButton($"##sec_{pages[i].Id}", size) && _menuPage != i)
            {
                _menuPage = i;
                _menuShowAll = false;
            }

            var hovered = ImGui.IsItemHovered();
            var on = _menuPage == i;
            if (on)
            {
                dl.AddRectFilled(min, min + size, MenuTheme.U32(MenuTheme.ActiveBg));
                dl.AddRectFilled(min, min + new Vector2(3, size.Y), MenuTheme.U32(MenuTheme.Gold));
            }

            var cy = min.Y + size.Y / 2;
            MenuTheme.Diamond(dl, new Vector2(min.X + 18, cy), on ? 6f : 5f, on ? MenuTheme.Gold : hovered ? MenuTheme.GoldDim : MenuTheme.Mark);
            var ts = MenuTheme.Measure(label, 1.1f);
            MenuTheme.Text2(dl, label, new Vector2(min.X + 36, cy - ts.Y / 2), 1.1f, on ? MenuTheme.Gold : hovered ? MenuTheme.Text : MenuTheme.TextSoft);
            if (hovered && !on) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            y += 48;
        }

        // bottom: the language and where the prices stand
        var bottom = o.Y + height;
        dl.AddLine(new Vector2(o.X, bottom - 118), new Vector2(o.X + SidebarWidth, bottom - 118), MenuTheme.U32(MenuTheme.Separator));
        ImGui.SetCursorScreenPos(new Vector2(o.X + 26, bottom - 104));
        DrawLanguageSwitch();

        dl.PushClipRect(new Vector2(o.X, bottom - 70), new Vector2(o.X + SidebarWidth - 14, bottom), true);
        dl.AddText(new Vector2(o.X + 28, bottom - 62), MenuTheme.U32(MenuTheme.TextDim), Settings.DataSourceSettings.EffectiveLeague ?? "");
        var statusPos = new Vector2(o.X + 28, bottom - 40);
        if (_updating == 0 && CollectedData != null && _divineValue > 0) DrawDivineRate(dl, statusPos);
        else dl.AddText(statusPos, MenuTheme.U32(MenuTheme.TextDim), PriceStatus());
        dl.PopClipRect();
        ImGui.SetCursorScreenPos(new Vector2(o.X, bottom - 2));
        ImGui.Dummy(new Vector2(1, 1));
    }

    /// <summary>
    /// The price of a divine with the currency icons in front of the numbers, as in the panels: "[divine] 1 = [chaos] 854".
    /// Hovering it gives the words.
    /// </summary>
    private void DrawDivineRate(ImDrawListPtr dl, Vector2 pos)
    {
        var st = Settings.StyleSettings;
        var color = MenuTheme.U32(MenuTheme.TextDim);
        var lineHeight = ImGui.GetTextLineHeight();
        var mark = MathF.Round(Math.Min(MarkSizeFor(lineHeight), lineHeight + 4));
        var centerY = pos.Y + lineHeight / 2f;
        var x = pos.X;

        void Icon(bool divine)
        {
            PvMark(dl, new Vector2(x + mark / 2f, centerY), mark, divine, divine ? st.ValuableTextColor.Value : st.SemiValuableTextColor.Value);
            x += mark + 5;
        }

        void Text(string text)
        {
            dl.AddText(new Vector2(MathF.Round(x), pos.Y), color, text);
            x += ImGui.CalcTextSize(text).X;
        }

        Icon(true);
        Text("1");
        Text("  =  ");
        Icon(false);
        Text(FormatCompact(_divineValue, 1));

        if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(pos - new Vector2(0, 3), new Vector2(x, pos.Y + lineHeight + 3)))
        {
            MenuTheme.Tip(PriceStatus());
        }
    }

    private string PriceStatus()
    {
        if (_updating != 0) return T("prices are loading...", "цены загружаются...");
        if (CollectedData == null) return T("no prices loaded", "цены не загружены");
        return _divineValue > 0
            ? $"{T("1 divine =", "1 бошечка =")} {FormatCompact(_divineValue, 1)} {T("chaos", "хаоса")}"
            : T("prices loaded", "цены загружены");
    }

    /// <summary>RU and EN with their flags. The menu, the panels and the captions switch at once.</summary>
    private void DrawLanguageSwitch()
    {
        var size = new Vector2(64, 28);
        if (LanguageButton("RU", false, _menuRussian, size)) SetLanguage(StyleSettings.LanguageRussian);
        ImGui.SameLine(0, 8);
        if (LanguageButton("EN", true, !_menuRussian, size)) SetLanguage(StyleSettings.LanguageEnglish);
        if (ImGui.IsItemHovered() || ImGui.IsMouseHoveringRect(ImGui.GetItemRectMin() - new Vector2(size.X + 8, 0), ImGui.GetItemRectMax()))
        {
            if (RussianWanted() && !FontHasCyrillic())
            {
                // always in English: this is the case when Russian letters cannot be drawn
                MenuTheme.Tip(CyrillicFontHint);
            }
        }

        _menuRussian = UseRussianCaptions();
    }

    private void SetLanguage(string language)
    {
        Settings.StyleSettings.Language.Value = language;
        // the captions of the overlay panels are picked on a timer: now, not in two seconds
        _styleStateReady = false;
    }

    /// <summary>Flag + language code in the framed button style; returns true when a not selected language is clicked.</summary>
    private static bool LanguageButton(string code, bool english, bool selected, Vector2 size)
    {
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##lang.{code}", size);
        var hovered = ImGui.IsItemHovered();
        var max = min + size;
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(min, max, MenuTheme.U32(selected ? MenuTheme.SegmentOnBg : MenuTheme.SegmentBg), 2f);
        dl.AddRect(min, max, MenuTheme.U32(selected ? MenuTheme.Gold : hovered ? MenuTheme.GoldDim : MenuTheme.SegmentBorder), 2f, ImDrawFlags.None, selected ? 1.5f : 1f);

        const float flagHeight = 12f;
        var flagMin = new Vector2(min.X + 9, min.Y + (size.Y - flagHeight) / 2);
        DrawFlag(english, flagMin, flagHeight);
        var ts = ImGui.CalcTextSize(code);
        dl.AddText(new Vector2(flagMin.X + flagHeight * 1.5f + 7, min.Y + (size.Y - ts.Y) / 2), MenuTheme.U32(selected ? MenuTheme.Gold : MenuTheme.Text), code);
        if (hovered && !selected) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        return clicked && !selected;
    }

    /// <summary>Small flag drawn with shapes: the Russian tricolour or the Union Jack.</summary>
    private static void DrawFlag(bool english, Vector2 min, float h)
    {
        var dl = ImGui.GetWindowDrawList();
        var max = min + new Vector2(h * 1.5f, h);
        uint C(float r, float g, float b) => ImGui.GetColorU32(new Vector4(r, g, b, 1f));

        dl.PushClipRect(min, max, true);
        if (!english)
        {
            var third = h / 3;
            dl.AddRectFilled(min, new Vector2(max.X, min.Y + third), C(1f, 1f, 1f));
            dl.AddRectFilled(new Vector2(min.X, min.Y + third), new Vector2(max.X, min.Y + third * 2), C(0f, 0.22f, 0.65f));
            dl.AddRectFilled(new Vector2(min.X, min.Y + third * 2), max, C(0.84f, 0.17f, 0.12f));
        }
        else
        {
            var white = C(1f, 1f, 1f);
            var red = C(0.78f, 0.06f, 0.18f);
            var center = (min + max) / 2;
            dl.AddRectFilled(min, max, C(0.004f, 0.13f, 0.41f));
            dl.AddLine(min, max, white, h * 0.22f);
            dl.AddLine(new Vector2(min.X, max.Y), new Vector2(max.X, min.Y), white, h * 0.22f);
            dl.AddLine(min, max, red, h * 0.08f);
            dl.AddLine(new Vector2(min.X, max.Y), new Vector2(max.X, min.Y), red, h * 0.08f);
            dl.AddRectFilled(new Vector2(center.X - h * 0.17f, min.Y), new Vector2(center.X + h * 0.17f, max.Y), white);
            dl.AddRectFilled(new Vector2(min.X, center.Y - h * 0.17f), new Vector2(max.X, center.Y + h * 0.17f), white);
            dl.AddRectFilled(new Vector2(center.X - h * 0.1f, min.Y), new Vector2(center.X + h * 0.1f, max.Y), red);
            dl.AddRectFilled(new Vector2(min.X, center.Y - h * 0.1f), new Vector2(max.X, center.Y + h * 0.1f), red);
        }

        dl.PopClipRect();
        dl.AddRect(min, max, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.6f)));
    }

    #endregion

    #region Page

    private void DrawMenuPage(MenuPage page)
    {
        PageHeader(T(page.English, page.Russian), T(page.HintEnglish, page.HintRussian));
        page.Simple();
        if (page.Details == null) return;

        if (_menuShowAll)
        {
            ImGui.Dummy(new Vector2(1, 12));
            page.Details();
        }

        MoreLink();
    }

    private static void PageHeader(string title, string subtitle)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        MenuTheme.SmallCaps(dl, title, pos, 1.45f, MenuTheme.Gold);
        var titleHeight = MenuTheme.Measure("A", 1.45f).Y;
        var line = ImGui.GetTextLineHeightWithSpacing();
        var lines = MenuTheme.Wrap(subtitle, width);
        for (var i = 0; i < lines.Length; i++)
        {
            dl.AddText(pos + new Vector2(0, titleHeight + 12 + i * line), MenuTheme.U32(MenuTheme.TextDim), lines[i]);
        }

        ImGui.SetCursorScreenPos(pos + new Vector2(0, titleHeight + 12 + lines.Length * line + 18));
        ImGui.Dummy(new Vector2(1, 1));
        var y = ImGui.GetCursorScreenPos().Y;
        dl.AddLine(new Vector2(pos.X, y), new Vector2(pos.X + width, y), MenuTheme.U32(MenuTheme.Separator));
    }

    /// <summary>"All settings of the section" with a drawn triangle (the font has no arrow glyphs), at the bottom of the page.</summary>
    private void MoreLink()
    {
        var label = _menuShowAll ? T("Fewer settings", "Меньше настроек") : T("All settings of the section", "Все настройки раздела");
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - 56;
        var pos = ImGui.GetCursorScreenPos();
        if (pos.Y + 20 < bottom) pos.Y = bottom;
        else pos.Y += 18;
        ImGui.SetCursorScreenPos(pos);
        var ts = MenuTheme.Measure(label, 1.08f);
        if (ImGui.InvisibleButton("##more", ts + new Vector2(22, 6))) _menuShowAll = !_menuShowAll;
        var hovered = ImGui.IsItemHovered();
        var color = hovered ? MenuTheme.GoldHover : MenuTheme.Gold;
        var dl = ImGui.GetWindowDrawList();
        MenuTheme.Text2(dl, label, pos, 1.08f, color);
        MenuTheme.Arrow(dl, new Vector2(pos.X + ts.X + 13, pos.Y + ts.Y / 2), ts.Y * 0.5f, color, _menuShowAll);
        if (hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
    }

    #endregion

    #region Widgets

    private string T(string english, string russian) => _menuRussian ? russian : english;

    private static void MenuDiamond(ImDrawListPtr drawList, Vector2 center, float size, Color color)
    {
        var r = size / 2f;
        drawList.AddQuadFilled(center with { Y = center.Y - r }, center with { X = center.X + r }, center with { Y = center.Y + r }, center with { X = center.X - r },
            ToU32(color));
    }

    private void PlayPreview(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        // the built-in files are written by the sound list reload
        if (!File.Exists(path)) ReloadSoundList();
        if (File.Exists(path)) PlaySoundFile(path);
    }

    /// <summary>The name of a sound for the menu: built-in ones translated, the player's own as their file name.</summary>
    private string SoundDisplayName(string name) => name switch
    {
        ClassicSoundName => T("Classic (default.wav)", "Классический (default.wav)"),
        "Chime" => T("Chime", "Колокольчики"),
        "Arpeggio" => T("Arpeggio", "Арпеджио"),
        "Bell" => T("Bell", "Колокол"),
        "Crystal" => T("Crystal", "Хрусталь"),
        "Harp" => T("Harp", "Арфа"),
        "Marimba" => T("Marimba", "Маримба"),
        "Coins" => T("Coins", "Монеты"),
        "Fanfare" => T("Fanfare", "Фанфары"),
        "Magic" => T("Magic", "Магия"),
        "Pluck" => T("Pluck", "Щипок"),
        "Gong" => T("Gong", "Гонг"),
        "MusicBox" => T("Music box", "Музыкальная шкатулка"),
        _ => $"{name} {T("(yours)", "(свой)")}",
    };

    /// <summary>A small triangle button that plays a sound.</summary>
    private void ListenButton(string id, string soundName)
    {
        if (ImGui.ArrowButton($"##listen_{id}", ImGuiDir.Right)) PlayPreview(SoundPath(soundName));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(T("Listen", "Прослушать"));
    }

    private void MenuSection(string english, string russian)
    {
        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, MenuTheme.Gold);
        ImGui.SeparatorText(T(english, russian));
        ImGui.PopStyleColor();
    }

    private void MenuNote(string english, string russian)
    {
        ImGui.PushTextWrapPos(0);
        ImGui.TextDisabled(T(english, russian));
        ImGui.PopTextWrapPos();
    }

    private void MenuHelp(string english, string russian)
    {
        if (english == null) return;
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered()) MenuTheme.Tip(T(english, russian ?? english));
    }

    private static void MenuColoredText(Color color, string text) => MenuColoredText(MenuTheme.FromColor(color), text);

    private static void MenuColoredText(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    private void MenuToggle(string id, ToggleNode node, string english, string russian, string helpEnglish = null, string helpRussian = null)
    {
        var value = node.Value;
        if (ImGui.Checkbox($"{T(english, russian)}##{id}", ref value)) node.Value = value;
        MenuHelp(helpEnglish, helpRussian);
    }

    /// <summary>A slider for a short range, a typed number for a long one.</summary>
    private void MenuInt(string id, RangeNode<int> node, string english, string russian, string helpEnglish = null, string helpRussian = null)
    {
        var value = node.Value;
        var label = $"{T(english, russian)}##{id}";
        ImGui.SetNextItemWidth(MenuItemWidth);
        var changed = node.Max - node.Min > 400
            ? ImGui.InputInt(label, ref value, 0, 0)
            : ImGui.SliderInt(label, ref value, node.Min, node.Max);
        if (changed) node.Value = Math.Clamp(value, node.Min, node.Max);
        MenuHelp(helpEnglish, helpRussian);
    }

    private void MenuFloat(string id, RangeNode<float> node, string english, string russian, string helpEnglish = null, string helpRussian = null)
    {
        var value = node.Value;
        var label = $"{T(english, russian)}##{id}";
        ImGui.SetNextItemWidth(MenuItemWidth);
        if (ImGui.SliderFloat(label, ref value, node.Min, node.Max, "%.2f")) node.Value = Math.Clamp(value, node.Min, node.Max);
        MenuHelp(helpEnglish, helpRussian);
    }

    private void MenuColor(string id, ColorNode node, string english, string russian, string helpEnglish = null, string helpRussian = null)
    {
        var color = node.Value;
        var value = new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);
        if (ImGui.ColorEdit4($"{T(english, russian)}##{id}", ref value,
                ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf))
        {
            node.Value = new Color(ToByte(value.X), ToByte(value.Y), ToByte(value.Z), ToByte(value.W));
        }

        MenuHelp(helpEnglish, helpRussian);
        return;

        static byte ToByte(float channel) => (byte)Math.Clamp((int)MathF.Round(channel * 255f), 0, 255);
    }

    /// <summary>Returns true when another value was picked.</summary>
    private static bool ComboBox(string label, ListNode node, Func<string, string> display = null)
    {
        var current = node.Value ?? "";
        var changed = false;
        ImGui.SetNextItemWidth(MenuItemWidth);
        if (!ImGui.BeginCombo(label, display?.Invoke(current) ?? current)) return false;
        // a copy: the league list can be replaced from another thread
        foreach (var value in node.Values.ToList())
        {
            if (ImGui.Selectable($"{display?.Invoke(value) ?? value}##{value}", value == current) && value != current)
            {
                node.Value = value;
                changed = true;
            }
        }

        ImGui.EndCombo();
        return changed;
    }

    private void MenuText(string id, TextNode node, string english, string russian)
    {
        var value = node.Value ?? "";
        ImGui.SetNextItemWidth(MenuItemWidth);
        if (ImGui.InputText($"{T(english, russian)}##{id}", ref value, 200)) node.Value = value;
    }

    #endregion

    #region Rows

    /// <summary>Something drawn after the main control of a row: a number field, a slider. Its width keeps the row aligned.</summary>
    private readonly record struct RowAddon(float Width, Action Draw);

    private const float AddonInputWidth = 84f;
    private const float AddonGap = 14f;

    /// <summary>A setting row: the caption left (hover the circle for the help), the control right.</summary>
    private void MenuRow(string english, string russian, string helpEnglish, string helpRussian, float controlWidth, Action control, bool enabled = true,
        Vector4? labelColor = null) =>
        MenuTheme.Row(T(english, russian), helpEnglish == null ? null : T(helpEnglish, helpRussian ?? helpEnglish),
            new Vector2(controlWidth, MenuTheme.ControlHeight), control, enabled, labelColor);

    /// <summary>Puts the cursor where a native widget of frame height sits centred in a row.</summary>
    private static void CenterFrame(Vector2 start) =>
        ImGui.SetCursorScreenPos(start + new Vector2(0, MathF.Round((MenuTheme.ControlHeight - ImGui.GetFrameHeight()) / 2)));

    /// <param name="extra">A number in the same row, before the switch: the value the switch is about</param>
    private void RowSwitch(string id, ToggleNode node, string english, string russian, string helpEnglish = null, string helpRussian = null, RowAddon? extra = null)
    {
        var width = MenuTheme.ToggleSize.X + (extra is { } addon ? addon.Width + AddonGap : 0);
        MenuRow(english, russian, helpEnglish, helpRussian, width, () =>
        {
            var start = ImGui.GetCursorScreenPos();
            var x = start.X;
            if (extra is { } a)
            {
                a.Draw();
                x += a.Width + AddonGap;
            }

            // the switch stays at the right edge whether the number is shown or not
            ImGui.SetCursorScreenPos(new Vector2(x, start.Y + (MenuTheme.ControlHeight - MenuTheme.ToggleSize.Y) / 2));
            MenuTheme.Toggle($"##switch_{id}", node);
        });
    }

    /// <summary>A row of answers to pick one from.</summary>
    /// <param name="extra">More after the answers: the number of a custom answer</param>
    private void RowChoice(string id, string english, string russian, IReadOnlyList<string> options, int selected, Action<int> pick,
        string helpEnglish = null, string helpRussian = null, RowAddon? extra = null)
    {
        var segments = MenuTheme.SegmentedWidth(options);
        var width = segments + (extra is { } addon ? addon.Width + AddonGap : 0);
        MenuRow(english, russian, helpEnglish, helpRussian, width, () =>
        {
            var start = ImGui.GetCursorScreenPos();
            var clicked = MenuTheme.Segmented($"##{id}", options, selected);
            if (extra is { } a)
            {
                ImGui.SetCursorScreenPos(start + new Vector2(segments + AddonGap, 0));
                a.Draw();
            }

            if (clicked >= 0 && clicked != selected) pick(clicked);
        });
    }

    /// <summary>A whole number with what it counts after it.</summary>
    private RowAddon IntAddon(string id, RangeNode<int> node, string suffixEnglish, string suffixRussian)
    {
        var suffix = T(suffixEnglish, suffixRussian);
        return new RowAddon(AddonInputWidth + 8 + ImGui.CalcTextSize(suffix).X, () =>
        {
            var start = ImGui.GetCursorScreenPos();
            CenterFrame(start);
            var value = node.Value;
            ImGui.SetNextItemWidth(AddonInputWidth);
            if (ImGui.InputInt($"##{id}", ref value, 0, 0)) node.Value = Math.Clamp(value, node.Min, node.Max);
            InputHint();
            AddonSuffix(start, suffix);
        });
    }

    /// <summary>A fractional number with what it counts after it.</summary>
    private RowAddon FloatAddon(string id, RangeNode<float> node, string format, string suffixEnglish, string suffixRussian)
    {
        var suffix = T(suffixEnglish, suffixRussian);
        return new RowAddon(AddonInputWidth + 8 + ImGui.CalcTextSize(suffix).X, () =>
        {
            var start = ImGui.GetCursorScreenPos();
            CenterFrame(start);
            var value = node.Value;
            ImGui.SetNextItemWidth(AddonInputWidth);
            if (ImGui.InputFloat($"##{id}", ref value, 0, 0, format)) node.Value = Math.Clamp(value, node.Min, node.Max);
            InputHint();
            AddonSuffix(start, suffix);
        });
    }

    /// <summary>A number of chaos typed by the player.</summary>
    private RowAddon ChaosAddon(string id, RangeNode<int> node) => IntAddon(id, node, "chaos and more", "хаоса и дороже");

    private static void AddonSuffix(Vector2 start, string suffix)
    {
        var ts = ImGui.CalcTextSize(suffix);
        ImGui.GetWindowDrawList().AddText(start + new Vector2(AddonInputWidth + 8, (MenuTheme.ControlHeight - ts.Y) / 2), MenuTheme.U32(MenuTheme.TextDim), suffix);
    }

    private void InputHint()
    {
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(T("Click and type a number", "Щёлкните и введите число"));
    }

    /// <summary>The value levels as answers, each with the chaos value it starts at: "Valuable 50+".</summary>
    private List<string> LevelOptions(int from)
    {
        var names = new[]
        {
            T("Everything", "Всё"),
            T("Notable", "Заметное"),
            T("Valuable", "Ценное"),
            T("Extra valuable", "Очень ценное"),
        };
        return Enumerable.Range(from, 4 - from)
            .Select(level => level == 0 ? names[0] : $"{names[level]} {FormatCompact(PresetFloor(level), 0)}+")
            .ToList();
    }

    /// <summary>
    /// A choice of a value level, from <paramref name="from"/> (0 everything, 1 notable) up to extra valuable, or "Custom" with a
    /// chaos value of the player's own typed right in the row. The typed value is kept while another answer is chosen.
    /// </summary>
    private void RowLevel(string id, LevelChoice choice, int from, string english, string russian, string helpEnglish = null, string helpRussian = null)
    {
        var options = LevelOptions(from);
        var customIndex = options.Count;
        options.Add(T("Custom", "Своё"));
        var selected = choice.IsCustom ? customIndex : Math.Clamp(choice.Level.Value, from, 3) - from;
        RowChoice(id, english, russian, options, selected, i => choice.Level.Value = i == customIndex ? LevelChoice.Custom : i + from,
            helpEnglish, helpRussian, choice.IsCustom ? ChaosAddon($"{id}_chaos", choice.Chaos) : null);
    }

    /// <summary>Steps of a number whose "Custom" shows a slider, opened by hand or because the number lies between the steps.</summary>
    private readonly HashSet<string> _customStepsOpen = [];

    /// <summary>A few named steps of a number, and "Custom" for any value in between, set with a slider in the row.</summary>
    private void RowSteps(string id, RangeNode<float> node, string english, string russian, IReadOnlyList<(float Value, string English, string Russian)> steps,
        string helpEnglish = null, string helpRussian = null)
    {
        var matched = -1;
        for (var i = 0; i < steps.Count; i++)
        {
            if (MathF.Abs(node.Value - steps[i].Value) < 0.01f) matched = i;
        }

        var customIndex = steps.Count;
        var custom = matched < 0 || _customStepsOpen.Contains(id);
        var options = steps.Select(x => T(x.English, x.Russian)).Append(T("Custom", "Своё")).ToList();
        const float sliderWidth = 140f;
        RowAddon? slider = custom
            ? new RowAddon(sliderWidth, () =>
            {
                CenterFrame(ImGui.GetCursorScreenPos());
                var value = node.Value;
                ImGui.SetNextItemWidth(sliderWidth);
                if (ImGui.SliderFloat($"##{id}_custom", ref value, node.Min, node.Max, "%.2f")) node.Value = Math.Clamp(value, node.Min, node.Max);
            })
            : null;
        RowChoice(id, english, russian, options, custom ? customIndex : matched, i =>
            {
                if (i == customIndex)
                {
                    _customStepsOpen.Add(id);
                    return;
                }

                _customStepsOpen.Remove(id);
                node.Value = steps[i].Value;
            },
            helpEnglish, helpRussian, slider);
    }

    /// <summary>A row with the list of sounds and a button that plays the chosen one.</summary>
    private void RowSound(string id, ListNode node, string english, string russian, string helpEnglish, string helpRussian)
    {
        MenuRow(english, russian, helpEnglish, helpRussian, MenuItemWidth + 8 + ImGui.GetFrameHeight(), () =>
        {
            CenterFrame(ImGui.GetCursorScreenPos());
            ComboBox($"##sound_{id}", node, SoundDisplayName);
            ImGui.SameLine(0, 8);
            ListenButton(id, node.Value);
        });
    }

    /// <summary>A row with one framed button; returns true when it is clicked.</summary>
    private bool RowButton(string id, string english, string russian, string buttonEnglish, string buttonRussian, string helpEnglish = null,
        string helpRussian = null, bool enabled = true)
    {
        var clicked = false;
        string[] button = [T(buttonEnglish, buttonRussian)];
        MenuRow(english, russian, helpEnglish, helpRussian, MenuTheme.SegmentedWidth(button),
            () => clicked = MenuTheme.Segmented($"##{id}", button, -1) == 0, enabled);
        return clicked && enabled;
    }

    #endregion

    #region Prices

    private void DrawPricesPage()
    {
        var overlay = Settings.PriceOverlaySettings;
        var style = Settings.StyleSettings;

        RowSwitch("overlayShow", overlay.Show, "Prices on items", "Цены на предметах");
        string[] marks = [StyleSettings.MarkSymbol, StyleSettings.MarkLetter, StyleSettings.MarkBoth];
        RowChoice("currencyMark", "Currency", "Валюта",
            [T("Icons", "Иконки"), T("Letters D / C", "Буквы D / C"), T("Both", "Оба")],
            Array.IndexOf(marks, style.CurrencyMark.Value), i => style.CurrencyMark.Value = marks[i],
            "For prices on items and on the ground. Panels, alerts and the tooltip always show the icons.",
            "Для цен на предметах и на земле. В панелях, уведомлениях и подсказке всегда иконки.");
        RowSwitch("showInDivines", style.ShowExpensiveInDivines, "Expensive prices in divines", "Дорогое в бошечках", extra: style.ShowExpensiveInDivines
            ? FloatAddon("divineSwitch", style.DivineSwitchThreshold, "%.2f", "divine and more", "бошечки и дороже")
            : null);
        RowSwitch("overlayMinOnly", overlay.ShowAboveMinValueOnly, "Hide cheap items", "Скрывать дешёвое", extra: overlay.ShowAboveMinValueOnly
            ? FloatAddon("overlayMin", overlay.MinValueForDisplay, "%.1f", "chaos and cheaper", "хаоса и дешевле")
            : null);
        DrawValueLevels();
    }

    /// <summary>
    /// The three levels of the price colour, each a row in its own colour. They always stay in order: raising one pushes the
    /// next up, once the number is typed in.
    /// </summary>
    private void DrawValueLevels()
    {
        var v = Settings.VisualPriceSettings;
        var st = Settings.StyleSettings;
        var levels = new[]
        {
            (Node: v.SemiValuableColorThreshold, English: "Colour: notable from", Russian: "Цвет: заметное от", Color: st.SemiValuableTextColor.Value),
            (Node: v.ValuableColorThreshold, English: "Colour: valuable from", Russian: "Цвет: ценное от", Color: st.ValuableTextColor.Value),
            (Node: v.ExtraValuableColorThreshold, English: "Colour: extra valuable from", Russian: "Цвет: очень ценное от", Color: st.ExtraValuableTextColor.Value),
        };

        var suffix = T("chaos", "хаоса");
        for (var i = 0; i < levels.Length; i++)
        {
            var level = i;
            var (node, english, russian, color) = levels[i];
            MenuRow(english, russian,
                i == 0
                    ? "The colour of a price and the golden frame of extra valuable items; the extra valuable level also picks the second drop sound. The ground, the glow, the alerts and the sound have their own choice on their pages."
                    : null,
                "Цвет цены и золотая рамка у очень ценного; уровень «очень ценное» также выбирает второй звук дропа. Земля, свечение, уведомления и звук настраиваются на своих страницах.",
                AddonInputWidth + 8 + ImGui.CalcTextSize(suffix).X, () =>
                {
                    var start = ImGui.GetCursorScreenPos();
                    CenterFrame(start);
                    var value = node.Value;
                    ImGui.SetNextItemWidth(AddonInputWidth);
                    if (ImGui.InputInt($"##valueLevel{level}", ref value, 0, 0)) node.Value = Math.Clamp(value, 0, 100000);
                    // the order is put right once the number is typed in, not at every key: typing 500 passes through 5
                    if (ImGui.IsItemDeactivatedAfterEdit()) SetValueLevel(level, node.Value);
                    InputHint();
                    AddonSuffix(start, suffix);
                },
                labelColor: MenuTheme.FromColor(color));
        }

        var defaults = new VisualPriceSettings();
        var reset = $"{defaults.SemiValuableColorThreshold.Value} / {defaults.ValuableColorThreshold.Value} / {defaults.ExtraValuableColorThreshold.Value}";
        if (RowButton("valueLevelsReset", "Default colour levels", "Цвет по умолчанию", $"Back to {reset}", $"Вернуть {reset}"))
        {
            v.SemiValuableColorThreshold.Value = defaults.SemiValuableColorThreshold.Value;
            v.ValuableColorThreshold.Value = defaults.ValuableColorThreshold.Value;
            v.ExtraValuableColorThreshold.Value = defaults.ExtraValuableColorThreshold.Value;
        }
    }

    private void SetValueLevel(int level, int value)
    {
        var v = Settings.VisualPriceSettings;
        int semi = v.SemiValuableColorThreshold.Value, valuable = v.ValuableColorThreshold.Value, extra = v.ExtraValuableColorThreshold.Value;
        switch (level)
        {
            case 0:
                semi = value;
                valuable = Math.Max(valuable, semi);
                extra = Math.Max(extra, valuable);
                break;
            case 1:
                valuable = value;
                semi = Math.Min(semi, valuable);
                extra = Math.Max(extra, valuable);
                break;
            default:
                extra = value;
                valuable = Math.Min(valuable, extra);
                semi = Math.Min(semi, valuable);
                break;
        }

        v.SemiValuableColorThreshold.Value = semi;
        v.ValuableColorThreshold.Value = valuable;
        v.ExtraValuableColorThreshold.Value = extra;
    }

    private void DrawPricesDetails()
    {
        var overlay = Settings.PriceOverlaySettings;
        var data = Settings.DataSourceSettings;

        MenuToggle("overlayHover", overlay.DoNotDrawWhileAnItemIsHovered, "Hide them while an item is hovered", "Скрывать, пока курсор наведён на предмет");
        MenuInt("overlayHeight", overlay.BoxHeight, "Strip height, px", "Высота полосы, пикс.",
            "The strip is never thinner than a line of text.", "Полоса не бывает тоньше строки текста.");
        MenuToggle("overlayUnit", overlay.ShowUnitValue, "Show the price of one item instead of the whole stack", "Показывать цену за штуку, а не за стопку");
        if (overlay.ShowUnitValue)
        {
            MenuFloat("overlayUnitHint", overlay.UnitValueHintThreshold, "Red text below, chaos per item", "Красный текст ниже, хаос за штуку");
        }

        MenuInt("digits", Settings.VisualPriceSettings.SignificantDigits, "Decimal places for small prices", "Знаков после запятой у малых цен");
        MenuFloat("fraction", Settings.VisualPriceSettings.MaximalValueForFractionalDisplay, "Write prices below this as 1/N", "Цены ниже этой писать как 1/N",
            "A price of 0.05 chaos reads as 1/20. Set to 0 to turn off.", "Цена 0.05 хаоса читается как 1/20. Ноль - выключить.");
        MenuInt("updatePeriod", data.ItemUpdatePeriodMs, "Refresh item prices every, ms", "Пересчитывать цены предметов каждые, мс",
            "How often the stash and the inventory are read again. Lower is snappier, higher is lighter on the CPU.",
            "Как часто заново читаются стеш и инвентарь. Меньше - отзывчивее, больше - легче для процессора.");

        MenuSection("Where the price sits on an item", "Где цена стоит на предмете");
        MenuNote(
            "Set per stash tab type. Tabs with fixed slots (currency, fragments) read better with the price above the cell.",
            "Настраивается для каждого типа вкладки. Во вкладках с фиксированными ячейками (валюта, фрагменты) цена лучше читается над ячейкой.");
        DrawStashLayoutTable();
    }

    private void DrawStashLayoutTable()
    {
        var stash = Settings.StashValueSettings;
        if (!ImGui.BeginTable("##stashTabTypes", 4, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH)) return;
        try
        {
            ImGui.TableSetupColumn(T("Tab type", "Тип вкладки"));
            ImGui.TableSetupColumn(T("Prices", "Цены"));
            ImGui.TableSetupColumn(T("Vertically", "По вертикали"));
            ImGui.TableSetupColumn(T("Edge", "Край"));
            ImGui.TableHeadersRow();
            var verticalLabels = _menuRussian ? VerticalLabelsRu : VerticalLabelsEn;
            var edgeLabels = _menuRussian ? EdgeLabelsRu : EdgeLabelsEn;
            foreach (var type in Enum.GetValues<InventoryType>())
            {
                var typeName = type.ToString();
                var layout = stash.GetPriceOverlayLayout(type);
                var enabled = layout.Enabled;
                var vertical = (int)layout.Vertical;
                var edge = (int)layout.Edge;

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(typeName);

                ImGui.TableNextColumn();
                var changed = ImGui.Checkbox($"##stashEnabled{typeName}", ref enabled);

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(110);
                changed |= ImGui.Combo($"##stashVertical{typeName}", ref vertical, verticalLabels, verticalLabels.Length);

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(170);
                changed |= ImGui.Combo($"##stashEdge{typeName}", ref edge, edgeLabels, edgeLabels.Length);

                // a new layout each time: the one read above may be the default shared by other tab types
                if (changed)
                {
                    stash.SetPriceOverlayLayout(type,
                        new StashPriceOverlayLayout { Enabled = enabled, Vertical = (PriceOverlayVertical)vertical, Edge = (PriceOverlayEdge)edge });
                }
            }
        }
        finally
        {
            ImGui.EndTable();
        }
    }

    #endregion

    #region Ground

    private void DrawGroundPage()
    {
        var ground = Settings.GroundItemSettings;
        var unique = Settings.UniqueIdentificationSettings;

        RowSwitch("groundShow", ground.PriceItemsOnGround, "Prices on the ground", "Цены на земле");
        RowLevel("groundFrom", ground.ShowFrom, 0, "Show for", "Показывать для",
            "An unidentified unique is judged by the most expensive item it can be.",
            "Неопознанный уник оценивается по самому дорогому из возможных вариантов.");
        RowSwitch("groundBest", ground.HighlightBestDrop, "Glow around the most valuable", "Свечение самого дорогого",
            "A pulsing golden glow around its label and a marker above it.", "Пульсирующее золотое свечение вокруг лейбла и метка над ним.");
        if (ground.HighlightBestDrop)
        {
            RowLevel("groundBestFrom", ground.HighlightFrom, 0, "Glow from", "Светится от");
        }

        RowSwitch("uniqueShow", unique.ShowRealUniqueNameOnGround, "Names of unidentified uniques", "Имена неопознанных уников",
            "The label is replaced with the names of the uniques that share this base and art.",
            "Лейбл заменяется названиями уников с такой же базой и картинкой.");
    }

    private void DrawGroundDetails()
    {
        var ground = Settings.GroundItemSettings;
        var unique = Settings.UniqueIdentificationSettings;

        MenuToggle("groundUniques", ground.OnlyPriceUniquesOnGround, "Unique items only", "Только уникальные предметы");
        MenuFloat("groundScale", ground.GroundPriceTextScale, "Text scale", "Размер текста",
            "The text never grows taller than the label.", "Текст не становится выше самого лейбла.");
        MenuToggle("groundHeist", ground.PriceHeistRewards, "Price Heist reward displays", "Оценивать награды на витринах Кражи");

        MenuSection("Unidentified uniques", "Неопознанные уники");
        MenuToggle("uniqueValuable", unique.OnlyShowRealUniqueNameForValuableUniques, "Only when it can be valuable", "Только если он может быть ценным");
        MenuToggle("uniqueWarning", unique.ShowWarningTextForUnknownUniques, "Mark uniques that could not be recognised with ???", "Помечать нераспознанные уники знаком ???");
        MenuFloat("uniqueSize", unique.UniqueLabelSize, "Name width, share of the label", "Ширина названия, доля лейбла");
        MenuColor("uniqueText", unique.UniqueItemNameTextColor, "Text", "Текст");
        ImGui.SameLine();
        MenuColor("uniqueBack", unique.UniqueItemNameBackgroundColor, "Background", "Фон");
        ImGui.SameLine();
        MenuColor("uniqueValuableText", unique.ValuableUniqueItemNameTextColor, "Valuable: text", "Ценный: текст");
        ImGui.SameLine();
        MenuColor("uniqueValuableBack", unique.ValuableUniqueItemNameBackgroundColor, "Valuable: background", "Ценный: фон");

        MenuSection("Uniques to leave out of the guesses", "Уники, которые не предлагать в вариантах");
        MenuNote(
            "Names in English or in the language of the client. Applied after the next area change.",
            "Названия на английском или на языке клиента. Применяется после смены локации.");
        var excluded = unique.ExcludedUniques.Content;
        for (var i = 0; i < excluded.Count; i++)
        {
            var name = excluded[i].Value ?? "";
            ImGui.SetNextItemWidth(MenuItemWidth + 60);
            if (ImGui.InputText($"##excludedUnique{i}", ref name, 120)) excluded[i].Value = name;
            ImGui.SameLine();
            if (ImGui.SmallButton($"{T("Remove", "Убрать")}##excludedRemove{i}"))
            {
                excluded.RemoveAt(i);
                i--;
            }
        }

        if (ImGui.Button($"{T("Add a unique", "Добавить уник")}##excludedAdd")) excluded.Add(new TextNode(""));

        MenuSection("Art to name mapping", "Соответствие картинок и названий");
        MenuToggle("uniqueIgnoreGame", unique.IgnoreGameUniqueArtMapping, "Ignore the game files, use the saved file only", "Не читать файлы игры, использовать только сохранённый файл");
        if (ImGui.Button($"{T("Save the mapping from the game files", "Сохранить соответствие из файлов игры")}##rebuildMapping"))
        {
            RebuildUniqueArtMappingBackup();
        }

        MenuHelp(
            "Writes uniqueArtMapping.json next to the plugin. It is used when the game files cannot be read.",
            "Записывает uniqueArtMapping.json рядом с плагином. Он используется, когда файлы игры прочитать не удаётся.");
    }

    #endregion

    #region Alerts

    private static readonly string[] AlertStyles =
        [DropAlertSettings.StyleBanner, DropAlertSettings.StyleCard, DropAlertSettings.StyleCompact, DropAlertSettings.StyleMinimal];

    private void DrawAlertsPage()
    {
        var alerts = Settings.DropAlertSettings;

        RowSwitch("alertsOn", alerts.Enabled, "Show alerts", "Показывать уведомления",
            "Stays until the item is picked up. An arrow shows where it lies. When you walk away from it the banner dims and waits.",
            "Висит, пока предмет не подобран. Стрелка показывает, где он лежит. Если отойти далеко, плашка тускнеет и ждёт.");
        RowChoice("alertsStyle", "Style", "Вид",
            [T("Banner", "Баннер"), T("Card", "Карточка"), T("Compact", "Компакт"), T("Minimal", "Минимум")],
            Array.IndexOf(AlertStyles, alerts.Style.Value), i => alerts.Style.Value = AlertStyles[i]);
        RowSteps("alertsSize", alerts.Scale, "Size", "Размер",
            [(0.8f, "Small", "Мелко"), (1f, "Normal", "Обычно"), (1.3f, "Large", "Крупно")],
            "1 is the usual size. Text, icons, the arrow and the spacing grow together.",
            "1 - обычный размер. Текст, иконки, стрелка и отступы меняются вместе.");
        RowLevel("alertsFrom", alerts.From, 1, "Show from", "Показывать от");

        if (RowButton("alertsPreview", "On the screen", "На экране", "Show an example for 8 seconds", "Показать пример на 8 секунд")) StartAlertPreview();
    }

    private void DrawAlertsDetails()
    {
        var alerts = Settings.DropAlertSettings;

        MenuInt("alertsMax", alerts.MaxShown, "Banners at most", "Баннеров не больше");
        MenuInt("alertsY", alerts.OffsetY, "Distance from the top, px", "Отступ сверху, пикс.");
        alerts.ClearHotkey.DrawPickerButton($"{T("Key to clear the banners", "Клавиша очистки баннеров")}##alertsKey");
        ImGui.SameLine();
        if (ImGui.Button($"{T("Clear now", "Очистить сейчас")}##alertsClear")) ClearDropAlerts();
        MenuNote("Banners are also cleared when you change area.", "Баннеры также очищаются при смене локации.");
    }

    #endregion

    #region Sound

    private void DrawSoundPage()
    {
        var sound = Settings.SoundNotificationSettings;
        if (SoundLibrary.Count == 0) ReloadSoundListSoon();

        RowSwitch("soundOn", sound.Enabled, "Drop sound", "Звук дропа");
        RowLevel("soundFrom", sound.From, 1, "Play from", "Звучать от");

        RowSound("valuable", sound.ValuableSound, "Valuable drop", "Ценный дроп", null, null);

        RowSound("extra", sound.ExtraValuableSound, "Extra valuable drop", "Очень ценный дроп",
            $"From {FormatCompact(LevelFloor(3), 0)} chaos, the extra valuable level on the Prices page.",
            $"От {FormatCompact(LevelFloor(3), 0)} хаоса - уровень «очень ценное» в разделе «Цены».");

        RowSteps("soundVolume", sound.Volume, "Volume", "Громкость",
            [(0.5f, "Quiet", "Тихо"), (1f, "Medium", "Средне"), (1.6f, "Loud", "Громко")]);
    }

    private void DrawSoundDetails()
    {
        var sound = Settings.SoundNotificationSettings;

        MenuSection("All sounds", "Все звуки");
        if (ImGui.BeginTable("##soundLibrary", 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn("##listen");
            ImGui.TableSetupColumn(T("Sound", "Звук"), ImGuiTableColumnFlags.WidthFixed, 230);
            ImGui.TableSetupColumn(T("Use for", "Поставить на"));
            ImGui.TableHeadersRow();
            foreach (var name in SoundLibrary)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ListenButton($"lib_{name}", name);
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                var inUse = name == sound.ValuableSound.Value || name == sound.ExtraValuableSound.Value;
                if (inUse) MenuColoredText(MenuTheme.Gold, SoundDisplayName(name));
                else ImGui.TextUnformatted(SoundDisplayName(name));
                ImGui.TableNextColumn();
                ImGui.BeginDisabled(name == sound.ValuableSound.Value);
                if (ImGui.SmallButton($"{T("valuable", "ценное")}##useV_{name}")) sound.ValuableSound.Value = name;
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.BeginDisabled(name == sound.ExtraValuableSound.Value);
                if (ImGui.SmallButton($"{T("extra valuable", "очень ценное")}##useE_{name}")) sound.ExtraValuableSound.Value = name;
                ImGui.EndDisabled();
            }

            ImGui.EndTable();
        }

        MenuSection("Your own sounds", "Свои звуки");
        MenuNote(
            $"Put sound files into the sounds folder and press Reload: they appear in the lists above. Any common format works: WAV, MP3, OGG, Opus, FLAC, M4A / AAC, WMA and others Windows can play; they are converted to WAV once. A file longer than {MaxSoundSeconds:0} seconds is cut with a fade. A short sound with no silence at the start works best. A built-in sound edited in that folder keeps your version.",
            $"Положите звуки в папку звуков и нажмите «Перечитать» - они появятся в списках выше. Подходит любой популярный формат: WAV, MP3, OGG, Opus, FLAC, M4A / AAC, WMA и другие, которые умеет Windows; они один раз переводятся в WAV. Файл длиннее {MaxSoundSeconds:0} секунд обрезается с затуханием. Лучше короткий звук без тишины в начале. Если изменить встроенный звук в этой папке, останется ваша версия.");
        if (ImGui.Button($"{T("Open the sounds folder", "Открыть папку звуков")}##soundLibraryFolder"))
        {
            Directory.CreateDirectory(SoundDirectory);
            Process.Start("explorer.exe", SoundDirectory);
        }

        ImGui.SameLine();
        if (ImGui.Button($"{T("Reload", "Перечитать")}##soundReload"))
        {
            ReloadSoundList();
        }

        var converting = SoundConversionsPending;
        if (converting > 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled($"{T("converting", "переводятся в WAV")}: {converting}...");
        }

        if (RejectedSoundFiles.Count > 0)
        {
            ImGui.PushTextWrapPos(0);
            MenuColoredText(Settings.StyleSettings.LossColor,
                $"{T("Cannot be used, skipped", "Не удалось прочитать, пропущены")}: {string.Join(", ", RejectedSoundFiles.Take(6))}{(RejectedSoundFiles.Count > 6 ? " ..." : "")}");
            ImGui.PopTextWrapPos();
        }

        MenuSection("Sounds of single uniques", "Звуки отдельных уников");
        MenuNote(
            "To give a unique its own sound, put a file named after it next to the settings, for example Mageblood.wav or Mageblood.mp3 (the English name). It plays instead of the drop sound.",
            "Чтобы дать унику свой звук, положите рядом с настройками файл с его названием, например Mageblood.wav или Mageblood.mp3 (название английское). Он играет вместо звука дропа.");
        MenuToggle("soundCustomBelow", sound.PlayCustomSoundsIfBelowThreshold, "Play them at any price", "Играть их при любой цене");
        if (ImGui.Button($"{T("Open the settings folder", "Открыть папку настроек")}##soundFolder"))
        {
            Process.Start("explorer.exe", ConfigDirectory);
        }

        ImGui.SameLine();
        if (ImGui.Button($"{T("Play again for items on screen", "Озвучить заново предметы на экране")}##soundReset"))
        {
            ForgetPlayedDrops();
        }
    }

    #endregion

    #region Panels

    private void DrawPanelsPage()
    {
        var league = Settings.LeagueSpecificSettings;
        var style = Settings.StyleSettings;

        RowSwitch("stashShow", Settings.StashValueSettings.Show, "Value of the stash tab", "Ценность вкладки стеша");
        RowSwitch("inventoryShow", Settings.InventoryValueSettings.Show, "Inventory: total and prices", "Инвентарь: сумма и цены");
        RowSwitch("leagueTotals", league.ShowWindowTotals, "League and vendor windows", "Окна лигмеханик и торговцев",
            "The window's name, what the offered items are worth and the three most valuable of them.",
            "Название окна, сколько стоят предложенные предметы и три самых ценных из них.");
        RowSwitch("tradeShow", Settings.TradeWindowSettings.Show, "Trade", "Обмен");
        RowSwitch("leagueUltimatum", league.ShowUltimatumOverlay, "Ultimatum", "Ультиматум",
            "Prices on the rewards and, from the first beaten wave on, a panel: earned so far, the next wave and the final round.",
            "Цены на наградах и, начиная с первой пройденной волны, панель: сколько заработано, следующая волна и последний раунд.");
        RowSwitch("hoverShow", Settings.HoveredItemSettings.Show, "Price tooltip on hover", "Подсказка с ценой при наведении");

        if (RowButton("resetPanels", "Moved panels", "Сдвинутые панели", "Put all panels back", "Вернуть все на место", enabled: style.PanelOffsets.Count > 0))
            style.PanelOffsets.Clear();
    }

    private void DrawPanelsDetails()
    {
        var stash = Settings.StashValueSettings;
        var inventory = Settings.InventoryValueSettings;
        var hover = Settings.HoveredItemSettings;
        var trade = Settings.TradeWindowSettings;
        var league = Settings.LeagueSpecificSettings;

        MenuSection("Tab value panel", "Панель ценности вкладки");
        MenuInt("stashX", stash.PositionX, "Position X", "Позиция X", "Click and type a number.", "Щёлкните и введите число.");
        MenuInt("stashY", stash.PositionY, "Position Y", "Позиция Y");
        MenuInt("stashTop", stash.TopValuedItemCount, "Most valuable items listed", "Сколько самых ценных предметов показывать");
        MenuToggle("stashBackground", stash.EnableBackground, "Panel background", "Фон панели");
        MenuToggle("stashChat", stash.IgnoreChatPanel, "Keep the panel while the chat is open", "Не скрывать панель при открытом чате");

        MenuSection("Inventory", "Инвентарь");
        ImGui.BeginDisabled(!inventory.Show);
        MenuToggle("inventoryItems", inventory.ShowItemPrices, "Prices on inventory items", "Цены на предметах инвентаря");
        MenuToggle("inventoryDock", inventory.DockTotalToInventory, "Dock the total above the inventory grid", "Прикрепить сумму над сеткой инвентаря",
            "Turn off to place it by hand with the two fields below.", "Выключите, чтобы поставить её вручную полями ниже.");
        ImGui.BeginDisabled(inventory.DockTotalToInventory);
        MenuInt("inventoryX", inventory.PositionX, "Position X", "Позиция X");
        MenuInt("inventoryY", inventory.PositionY, "Position Y", "Позиция Y");
        ImGui.EndDisabled();
        ImGui.EndDisabled();

        MenuSection("Tooltip of the hovered item", "Подсказка при наведении на предмет");
        MenuToggle("hoverFixed", hover.FixedPosition, "Keep it at one place of the screen", "Держать на одном месте экрана",
            "Off: the tooltip follows the cursor, shifted by the offsets. On: it always stands at the position below.",
            "Выкл.: подсказка следует за курсором со сдвигом. Вкл.: всегда стоит в заданной точке экрана.");
        if (hover.FixedPosition)
        {
            MenuInt("hoverFixedX", hover.FixedX, "Position X", "Позиция X");
            MenuInt("hoverFixedY", hover.FixedY, "Position Y", "Позиция Y");
        }
        else
        {
            MenuInt("hoverX", hover.OffsetX, "Shift from the cursor X", "Сдвиг от курсора по X",
                "Negative moves it left, positive right. 0 and 0 is the usual place next to the cursor.",
                "Минус - влево, плюс - вправо. 0 и 0 - обычное место рядом с курсором.");
            MenuInt("hoverY", hover.OffsetY, "Shift from the cursor Y", "Сдвиг от курсора по Y",
                "Negative moves it up, positive down.", "Минус - вверх, плюс - вниз.");
        }

        MenuToggle("sparkShow", hover.Sparkline.Enabled, "Seven day price chart", "График цены за семь дней");
        if (hover.Sparkline.Enabled)
        {
            MenuInt("sparkWidth", hover.Sparkline.Width, "Chart width", "Ширина графика");
            MenuInt("sparkHeight", hover.Sparkline.Height, "Chart height", "Высота графика");
            MenuFloat("sparkLine", hover.Sparkline.TrendThickness, "Line thickness", "Толщина линии");
            MenuFloat("sparkBorder", hover.Sparkline.BorderThickness, "Border thickness", "Толщина рамки");
            MenuFloat("sparkPadding", hover.Sparkline.Padding, "Padding", "Отступ");
            MenuColor("sparkUp", hover.Sparkline.UpTrendColor, "Growth", "Рост");
            ImGui.SameLine();
            MenuColor("sparkDown", hover.Sparkline.DownTrendColor, "Fall", "Падение");
            ImGui.SameLine();
            MenuColor("sparkAxis", hover.Sparkline.AxisColor, "Border", "Рамка");
        }

        MenuSection("Trade and vendor sell window", "Окно обмена и продажи торговцу");
        MenuInt("tradeX", trade.OffsetX, "Panel offset X", "Сдвиг панели по X");
        MenuInt("tradeY", trade.OffsetY, "Panel offset Y", "Сдвиг панели по Y");

        MenuSection("Prices in league and vendor windows", "Цены в окнах лигмеханик и торговцев");
        MenuToggle("leagueRitual", league.ShowRitualWindowPrices, "Ritual", "Ритуал");
        MenuToggle("leagueSanctum", league.ShowSanctumRewardPrices, "Sanctum rewards", "Награды Святилища",
            "Works with an English client only: the reward is read from its text.", "Работает только в английском клиенте: награда читается из её текста.");
        MenuToggle("leagueExpedition", league.ShowExpeditionVendorOverlay, "Expedition vendors", "Торговцы Экспедиции",
            "Works with an English client only: the vendor type is read from the window title.", "Работает только в английском клиенте: тип торговца читается из заголовка окна.");
        MenuToggle("leagueArtifacts", league.ShowArtifactChaosPrices, "Chaos price of artifact costs", "Цена в хаосе для стоимости в артефактах");
        MenuToggle("leagueMercenary", league.ShowMercenaryInventoryPrices, "Mercenary inventory", "Инвентарь наёмника");
        MenuToggle("leagueTrapped", league.ShowTrappedStashPrices, "Trapped stash", "Сундук с ловушкой");
        MenuToggle("leagueVillage", league.ShowVillageRewardWindowPrices, "Kingsmarch rewards", "Награды Кингсмарша");
        MenuToggle("leaguePurchase", league.ShowPurchaseWindowPrices, "Vendor shops", "Лавки торговцев");
        MenuToggle("leagueDisenchant", league.ShowVillageUniqueDisenchantValueWindow, "Window with disenchant values of uniques", "Окно с ценностью распыления уников",
            "A separate window with a sortable table: price, dust and dust per chaos.", "Отдельное окно с таблицей: цена, пыль и пыль за хаос.");
    }

    #endregion

    #region Look

    private void DrawLookPage()
    {
        var style = Settings.StyleSettings;

        RowChoice("menuLook", "Menu colours", "Цвета меню", [T("ExileApi theme", "Тема ExileApi"), T("Dark gold", "Тёмно-золотая")],
            style.MenuFromTheme.Value ? 0 : 1, i => style.MenuFromTheme.Value = i == 0,
            "ExileApi theme: the menu takes the background, text and accent colours of the current ExileApi theme. Dark gold: the built-in look. The language is at the bottom of the sidebar.",
            "Тема ExileApi: меню берёт фон, текст и акцентный цвет текущей темы ExileApi. Тёмно-золотая: встроенный вид. Язык - внизу бокового меню.");
        if (RussianWanted() && !FontHasCyrillic())
        {
            // always in English: this is the case when Russian letters cannot be drawn
            MenuColoredText(style.LossColor, CyrillicFontHint);
        }

        RowSwitch("tierOutline", style.OutlineAllPrices, "Outline on every price", "Обводка у всех цен",
            "Faint for cheap items, stronger as the price grows.", "Едва заметная у дешёвого, ярче с ростом цены.");
        RowSwitch("tierFrame", style.FrameExtraValuableItems, "Golden frame around extra valuable", "Золотая рамка вокруг очень ценного",
            "Around the item and around its ground label.", "Вокруг предмета и вокруг его лейбла на земле.");
    }

    private void DrawLookDetails()
    {
        var style = Settings.StyleSettings;

        MenuSection("Price text by level", "Текст цены по уровням");
        MenuColor("lookNormal", style.NormalTextColor, "Ordinary", "Обычное");
        ImGui.SameLine();
        MenuColor("lookSemi", style.SemiValuableTextColor, "Notable", "Заметное");
        ImGui.SameLine();
        MenuColor("lookValuable", style.ValuableTextColor, "Valuable", "Ценное");
        ImGui.SameLine();
        MenuColor("lookExtra", style.ExtraValuableTextColor, "Extra valuable", "Очень ценное");

        MenuSection("Extra valuable items", "Очень ценные предметы");
        MenuColor("lookGold", style.GoldAccentColor, "Gold: frames and ornaments", "Золото: рамки и украшения");
        MenuColor("lookPlateTop", style.PlateTopColor, "Plate behind the price, top", "Плашка под ценой, верх");
        ImGui.SameLine();
        MenuColor("lookPlateBottom", style.PlateBottomColor, "bottom", "низ");

        MenuSection("Backgrounds", "Фоны");
        MenuColor("lookStrip", style.StripBackgroundColor, "Price strip on an item", "Полоса цены на предмете");
        MenuColor("lookPanel", style.PanelBackgroundColor, "Panels and plaques", "Панели и таблички");
        ImGui.SameLine();
        MenuColor("lookBorder", style.PanelBorderColor, "their border", "их рамка");

        MenuSection("Trade window", "Окно обмена");
        MenuColor("lookProfit", style.ProfitColor, "You get more", "Вы получаете больше");
        ImGui.SameLine();
        MenuColor("lookLoss", style.LossColor, "You give more", "Вы отдаёте больше");

        ImGui.Spacing();
        if (ImGui.Button($"{T("Reset the colours", "Сбросить цвета")}##resetColours"))
        {
            var defaults = new StyleSettings();
            style.NormalTextColor.Value = defaults.NormalTextColor;
            style.SemiValuableTextColor.Value = defaults.SemiValuableTextColor;
            style.ValuableTextColor.Value = defaults.ValuableTextColor;
            style.ExtraValuableTextColor.Value = defaults.ExtraValuableTextColor;
            style.GoldAccentColor.Value = defaults.GoldAccentColor;
            style.PlateTopColor.Value = defaults.PlateTopColor;
            style.PlateBottomColor.Value = defaults.PlateBottomColor;
            style.StripBackgroundColor.Value = defaults.StripBackgroundColor;
            style.PanelBackgroundColor.Value = defaults.PanelBackgroundColor;
            style.PanelBorderColor.Value = defaults.PanelBorderColor;
            style.ProfitColor.Value = defaults.ProfitColor;
            style.LossColor.Value = defaults.LossColor;
        }
    }

    #endregion

    #region League

    private void DrawLeaguePage()
    {
        var data = Settings.DataSourceSettings;

        MenuRow("League", "Лига", null, null, MenuItemWidth, () =>
        {
            CenterFrame(ImGui.GetCursorScreenPos());
            if (ComboBox("##league", data.League)) StartDataReload(data.EffectiveLeague, false);
        }, !data.UseCustomLeague);

        RowSwitch("syncLeague", data.SyncCurrentLeague, "Follow the league of the character", "Брать лигу текущего персонажа");

        var status = PriceStatus();
        string[] reload = [T("Reload prices", "Обновить цены")];
        MenuRow("Prices", "Цены", null, null, ImGui.CalcTextSize(status).X + AddonGap + MenuTheme.SegmentedWidth(reload), () =>
        {
            var start = ImGui.GetCursorScreenPos();
            var ts = ImGui.CalcTextSize(status);
            var failed = CollectedData == null && _updating == 0;
            ImGui.GetWindowDrawList().AddText(start + new Vector2(0, (MenuTheme.ControlHeight - ts.Y) / 2),
                MenuTheme.U32(failed ? MenuTheme.FromColor(Settings.StyleSettings.LossColor) : MenuTheme.TextDim), status);
            ImGui.SetCursorScreenPos(start + new Vector2(ts.X + AddonGap, 0));
            if (MenuTheme.Segmented("##reloadPrices", reload, -1) == 0) StartDataReload(data.EffectiveLeague, true);
        });

        RowSwitch("autoReload", data.AutoReload, "Reload automatically", "Обновлять автоматически", extra: data.AutoReload
            ? IntAddon("reloadPeriod", data.ReloadPeriod, "minutes apart", "минут между обновлениями")
            : null);
    }

    private void DrawLeagueDetails()
    {
        var data = Settings.DataSourceSettings;

        MenuToggle("customLeague", data.UseCustomLeague, "Use a league name typed by hand", "Задать название лиги вручную",
            "For private leagues and events that are not in the list. Press Reload prices after editing the name.",
            "Для приватных лиг и событий, которых нет в списке. После изменения названия нажмите «Обновить цены».");
        if (data.UseCustomLeague)
        {
            MenuText("customLeagueName", data.CustomLeagueName, "League name", "Название лиги");
        }

        MenuSection("Russian game client", "Русский клиент игры");
        MenuNote(
            "poe.ninja only knows English item names. Names of a Russian client are translated with a dictionary built from the public trade lists of pathofexile.com.",
            "poe.ninja знает только английские названия предметов. Названия из русского клиента переводятся по словарю, собранному из открытых списков торговой площадки pathofexile.com.");
        ImGui.TextUnformatted(ClientUsesLocalNames
            ? T("Game client: Russian, names are translated", "Клиент игры: русский, названия переводятся")
            : T("Game client: English, nothing to translate", "Клиент игры: английский, перевод не нужен"));
        var dictionarySource = NameDictionaryIsBuiltIn
            ? T("built into the plugin", "встроен в плагин")
            : $"{T("downloaded", "загружен")} {NameDictionaryDate:dd.MM.yyyy}";
        ImGui.TextUnformatted($"{T("Dictionary", "Словарь")}: {NameDictionarySize} {T("names", "названий")}, {dictionarySource}");
        ImGui.BeginDisabled(NameDictionaryUpdating);
        if (ImGui.Button($"{T("Update the dictionary", "Обновить словарь")}##updateNames"))
        {
            StartNameDictionaryUpdate();
        }

        ImGui.EndDisabled();
        MenuHelp(
            "Downloads four item lists from pathofexile.com and ru.pathofexile.com. Worth doing after a new league starts, when new items have no price in a Russian client.",
            "Скачивает четыре списка предметов с pathofexile.com и ru.pathofexile.com. Стоит сделать после старта новой лиги, если у новых предметов в русском клиенте нет цены.");
        if (NameDictionaryUpdating)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(T("downloading...", "загружается..."));
        }
        else if (NameDictionaryUpdateError != null)
        {
            MenuColoredText(Settings.StyleSettings.LossColor, $"{T("Update failed", "Не удалось обновить")}: {NameDictionaryUpdateError}");
        }
    }

    #endregion

    #region Other

    private void DrawOtherPage()
    {
        var valuation = Settings.ValuationDisablingSettings;
        var debug = Settings.DebugSettings;

        MenuSection("Item types to price", "Какие типы предметов оценивать");
        MenuNote(
            "BaseType is the price of a plain base by item level and influence. It is off by default, because it prices every rare item as its base.",
            "BaseType - цена обычной базы по уровню предмета и влиянию. По умолчанию выключено, потому что оценивает каждый редкий предмет как его базу.");
        if (ImGui.BeginTable("##valuationTypes", 3, ImGuiTableFlags.SizingStretchSame))
        {
            foreach (var type in Enum.GetValues<ItemTypes>())
            {
                if (type == ItemTypes.None) continue;
                ImGui.TableNextColumn();
                var priced = !valuation.IsValuationDisabled(type);
                if (ImGui.Checkbox($"{type}##valuation{type}", ref priced))
                {
                    valuation.SetValuationDisabled(type, !priced);
                }
            }

            ImGui.EndTable();
        }

        MenuSection("Debugging", "Отладка");
        MenuToggle("debugLog", debug.EnableDebugLogging, "Write debug messages, show item details in the tooltip", "Писать отладочные сообщения, показывать детали предмета в подсказке");
        debug.InspectHoverHotkey.DrawPickerButton($"{T("Key to inspect the hovered item", "Клавиша осмотра предмета под курсором")}##debugInspect");
        if (ImGui.Button($"{T("Stop inspecting", "Прекратить осмотр")}##debugReset"))
        {
            _inspectedItem = null;
        }
    }

    #endregion
}
