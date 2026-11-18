using ExileCore.Shared.Enums;
using ExileCore.Shared.Nodes;
using Hexa.NET.ImGui;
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
/// the main settings of a section as rows (label left, control right) with the rest behind "All settings of the section",
/// and a live preview on the right. Colours from the ExileApi theme or the built-in dark gold (<see cref="MenuTheme"/>).
/// Every setting has exactly one place in the menu.
/// </summary>
public partial class Main
{
    private const float MenuItemWidth = 230f;
    private const float SidebarWidth = 230f;
    private const float PreviewWidth = 340f;
    private const float SliderWidth = 220f;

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
            "Prices on items in the stash, the inventory and in league and vendor windows.",
            "Цены на предметах в тайнике, инвентаре, окнах лиг и торговцев.",
            DrawPricesPage, DrawPricesDetails),
        new("ground", "Ground", "На земле",
            "Prices next to item names on the ground, a glow around the most valuable drop and a key that picks up valuable items.",
            "Цены рядом с названиями предметов на земле, свечение самого дорогого и клавиша подбора ценного.",
            DrawGroundPage, DrawGroundDetails),
        new("alerts", "Alerts", "Уведомления",
            "A banner at the top of the screen with an arrow to a valuable drop. It stays until the item is picked up.",
            "Плашка вверху экрана со стрелкой к ценному дропу. Висит, пока предмет не подобран.",
            DrawAlertsPage, DrawAlertsDetails),
        new("sound", "Sound", "Звук",
            "A sound when something valuable drops.",
            "Звук, когда падает ценное.",
            DrawSoundPage, DrawSoundDetails),
        new("panels", "Panels", "Панели",
            "Totals and summaries next to game windows. Drag a panel by the dots in its corner, double click them to put it back.",
            "Суммы и сводки рядом с окнами игры. Панель перетаскивается за точки в углу, двойной щелчок по ним - вернуть на место.",
            DrawPanelsPage, DrawPanelsDetails),
        new("look", "Look", "Оформление",
            "Colours of the menu and of the prices, frames and outlines.",
            "Цвета меню и цен, рамки и обводка.",
            DrawLookPage, DrawLookDetails),
        new("league", "League", "Лига",
            "Where the prices come from and when they are reloaded.",
            "Откуда берутся цены и когда они обновляются.",
            DrawLeaguePage, DrawLeagueDetails),
        new("other", "Other", "Прочее",
            "Which item types get a price, and debugging.",
            "Какие типы предметов оценивать, и отладка.",
            DrawOtherPage, DrawOtherDetails),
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
        _menuPreviewBeside = showPreview;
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
            dl.AddRect(origin, origin + new Vector2(width, height), MenuTheme.U32(MenuTheme.Frame), 0, 1.5f);

            ImGui.SetCursorScreenPos(origin);
            MenuChild("##ninjaSidebar", new Vector2(SidebarWidth, height), ImGuiChildFlags.None,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground, () => DrawMenuNav(height));

            ImGui.SetCursorScreenPos(origin + new Vector2(SidebarWidth, 0));
            var pagePadding = new Vector2(30, 26);
            MenuChild("##ninjaPage", new Vector2(pageWidth, height), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoBackground, () =>
            {
                DrawMenuPage(pages[_menuPage]);
                if (showPreview) return;
                ImGui.Dummy(new Vector2(1, 24));
                DrawMenuPreview();
            }, pagePadding);

            if (showPreview)
            {
                ImGui.SetCursorScreenPos(origin + new Vector2(width - PreviewWidth, 0));
                MenuChild("##ninjaPreview", new Vector2(PreviewWidth, height), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoBackground,
                    DrawMenuPreview, pagePadding);
            }
        }
        finally
        {
            MenuTheme.PopTheme();
        }

        // the menu takes its height and not a pixel more: one more gave the settings window a scroll bar for nothing
        ImGui.SetCursorScreenPos(origin + new Vector2(0, height));
        ImGui.Dummy(new Vector2(width, 1));
    }

    /// <summary>A child window; always closed, and a failing page is reported instead of breaking the whole menu.</summary>
    /// <param name="padding">
    /// The padding of this child only: pushed for its BeginChild and popped at once, so the tooltips, popups and combo lists
    /// opened from inside keep their own
    /// </param>
    private void MenuChild(string id, Vector2 size, ImGuiChildFlags childFlags, ImGuiWindowFlags windowFlags, Action draw, Vector2? padding = null)
    {
        if (padding is { } pad) ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, pad);
        bool visible;
        try
        {
            visible = ImGui.BeginChild(id, size, childFlags, windowFlags);
        }
        finally
        {
            if (padding != null) ImGui.PopStyleVar();
        }

        try
        {
            if (visible) draw();
        }
        catch (Exception ex)
        {
            MenuWarning(ex.Message);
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

    /// <summary>The preview stands beside the page (a wide window), not under it.</summary>
    private bool _menuPreviewBeside;

    /// <summary>The default colour levels, read only: made once, not every frame the page is open.</summary>
    private static readonly VisualPriceSettings DefaultVisualPrices = new();

    /// <summary>A colour as ImGui packs it.</summary>
    private static uint ToU32(Color c) => ((uint)c.A << 24) | ((uint)c.B << 16) | ((uint)c.G << 8) | c.R;

    #region Sidebar

    private void DrawMenuNav(float height)
    {
        var dl = ImGui.GetWindowDrawList();
        var o = ImGui.GetWindowPos();

        MenuTheme.SmallCaps(dl, "i16xaNe.Ninja", o + new Vector2(28, 30), 1.3f, MenuTheme.Gold);
        dl.AddLine(o + new Vector2(0, 86), o + new Vector2(SidebarWidth, 86), MenuTheme.U32(MenuTheme.Separator));

        // the sections never run into the block at the bottom, however low the window: the step shrinks instead
        var pages = MenuPages;
        const float top = 100f;
        var bottomBlock = height - 118;
        var step = MathF.Min(48f, (bottomBlock - 8 - top) / pages.Length);
        var itemHeight = MathF.Max(24f, MathF.Min(42f, step - 6));
        var y = top;
        for (var i = 0; i < pages.Length; i++)
        {
            var label = T(pages[i].English, pages[i].Russian);
            var min = o + new Vector2(14, y);
            var size = new Vector2(SidebarWidth - 28, itemHeight);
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
            y += step;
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
        // the stored choice is what is selected. On Auto neither is, the one in use is only marked: picked by the Windows or
        // client language while the font may not draw it, a selected EN could not be clicked at all
        var language = Settings.StyleSettings.Language.Value;
        var russian = language == StyleSettings.LanguageRussian;
        var english = language == StyleSettings.LanguageEnglish;
        var auto = !russian && !english;
        if (LanguageButton("RU", false, russian, auto && _menuRussian, size)) SetLanguage(StyleSettings.LanguageRussian);
        ImGui.SameLine(0, 8);
        if (LanguageButton("EN", true, english, auto && !_menuRussian, size)) SetLanguage(StyleSettings.LanguageEnglish);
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
    /// <param name="inUse">Not chosen, but the language Auto uses right now: marked with a dim frame</param>
    private static bool LanguageButton(string code, bool english, bool selected, bool inUse, Vector2 size)
    {
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##lang.{code}", size);
        var hovered = ImGui.IsItemHovered();
        var max = min + size;
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(min, max, MenuTheme.U32(selected ? MenuTheme.SegmentOnBg : MenuTheme.SegmentBg), 2f);
        dl.AddRect(min, max, MenuTheme.U32(selected ? MenuTheme.Gold : hovered || inUse ? MenuTheme.GoldDim : MenuTheme.SegmentBorder), 2f,
            selected ? 1.5f : 1f);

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
        var label = _menuShowAll ? T("Main settings only", "Только главное") : T("All settings of the section", "Все настройки раздела");
        // at the bottom of a short page, measured in the page's own space (scrolling moves the screen, not the content), and
        // only when nothing follows: with the preview under the settings, pinning it pushed the preview out of the page and
        // the page grew with every scroll
        var cursorY = ImGui.GetCursorPosY();
        var bottom = ImGui.GetWindowHeight() - 56;
        ImGui.SetCursorPosY(_menuPreviewBeside && cursorY + 20 < bottom ? bottom : cursorY + 18);
        var pos = ImGui.GetCursorScreenPos();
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

    /// <summary>The help of a row in the language of the menu, or none.</summary>
    private string HelpText(string english, string russian) => english == null ? null : T(english, russian ?? english);

    private static float TextWidth(string text) => string.IsNullOrEmpty(text) ? 0 : ImGui.CalcTextSize(text).X;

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
        if (ImGui.IsItemHovered()) MenuTheme.Tip(T("Listen", "Прослушать"));
    }

    /// <summary>A heading over a group of rows.</summary>
    private void MenuGroup(string english, string russian) => MenuTheme.Group(T(english, russian));

    /// <summary>A dim note, wrapped to the page.</summary>
    private void MenuNote(string english, string russian)
    {
        ImGui.Dummy(new Vector2(1, 4));
        ImGui.PushStyleColor(ImGuiCol.Text, MenuTheme.TextDim);
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(T(english, russian));
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
        ImGui.Dummy(new Vector2(1, 4));
    }

    /// <summary>A warning in the loss colour, wrapped to the page.</summary>
    private void MenuWarning(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, MenuTheme.FromColor(Settings.StyleSettings.LossColor));
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    private static void MenuColoredText(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    /// <summary>A tooltip for the item just drawn.</summary>
    private static void ItemTip(string text)
    {
        if (!string.IsNullOrEmpty(text) && ImGui.IsItemHovered() && !ImGui.IsItemActive()) MenuTheme.Tip(text);
    }

    /// <summary>Returns true when another value was picked.</summary>
    private static bool ComboBox(string label, ListNode node, Func<string, string> display = null)
    {
        var current = node.Value ?? "";
        var changed = false;
        ImGui.SetNextItemWidth(MenuItemWidth);
        if (!ImGui.BeginCombo(label, display?.Invoke(current) ?? current)) return false;
        try
        {
            // a copy: the league list can be replaced from another thread
            foreach (var value in node.Values.ToList())
            {
                if (ImGui.Selectable($"{display?.Invoke(value) ?? value}##{value}", value == current) && value != current)
                {
                    node.Value = value;
                    changed = true;
                }
            }
        }
        finally
        {
            // whatever happens inside, the combo is closed: an open one would break every later ImGui window
            ImGui.EndCombo();
        }

        return changed;
    }

    /// <summary>A colour swatch with its caption after it; the picker opens on a click.</summary>
    private static void ColorSwatch(string label, ColorNode node)
    {
        var color = node.Value;
        var value = new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);
        if (ImGui.ColorEdit4(label, ref value, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf))
        {
            node.Value = new Color(ToByte(value.X), ToByte(value.Y), ToByte(value.Z), ToByte(value.W));
        }

        return;

        static byte ToByte(float channel) => (byte)Math.Clamp((int)MathF.Round(channel * 255f), 0, 255);
    }

    #endregion

    #region Numbers

    private const float AddonInputWidth = 84f;
    private const float AddonGap = 14f;
    private const float AddonTextGap = 8f;

    /// <summary>Numbers being typed into number fields, by field, until the field is left.</summary>
    private readonly Dictionary<string, double> _typedNumbers = new();

    /// <summary>
    /// A field to type a whole number into. The number is applied once typing is done (Enter, or a click elsewhere): applied on
    /// every key, clearing the field to type a new value set it to its minimum for a moment, and typing 500 passed through 5
    /// and 50. Returns the typed number on the frame it is applied.
    /// </summary>
    /// <remarks>
    /// While typing, the field gets the number typed so far, not the setting: ImGui reports a change against what it is given,
    /// so typing 5 and then 50 over a setting of 50 would have kept the 5.
    /// </remarks>
    private int? TypedInt(string id, int current, float width, string hint)
    {
        var value = _typedNumbers.TryGetValue(id, out var typing) ? (int)typing : current;
        ImGui.SetNextItemWidth(width);
        if (ImGui.InputInt($"##{id}", ref value, 0, 0)) _typedNumbers[id] = value;
        int? done = null;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            if (_typedNumbers.Remove(id, out var typed)) done = (int)typed;
        }
        else if (!ImGui.IsItemActive())
        {
            _typedNumbers.Remove(id);
        }

        ItemTip(hint ?? T("Click and type a number", "Щёлкните и введите число"));
        return done;
    }

    /// <summary>A field to type a fractional number into; applied once typing is done, as <see cref="TypedInt"/>.</summary>
    private float? TypedFloat(string id, float current, string format, float width, string hint)
    {
        var value = _typedNumbers.TryGetValue(id, out var typing) ? (float)typing : current;
        ImGui.SetNextItemWidth(width);
        if (ImGui.InputFloat($"##{id}", ref value, 0, 0, format)) _typedNumbers[id] = value;
        float? done = null;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            if (_typedNumbers.Remove(id, out var typed)) done = (float)typed;
        }
        else if (!ImGui.IsItemActive())
        {
            _typedNumbers.Remove(id);
        }

        ItemTip(hint ?? T("Click and type a number", "Щёлкните и введите число"));
        return done;
    }

    /// <summary>Something drawn in a row next to its main control: a number with words around it, a slider.</summary>
    private readonly record struct RowAddon(float Width, Action Draw);

    /// <summary>A number field with a word before and after it, "from [ 20 ] chaos", all a control high.</summary>
    private static RowAddon NumberAddon(string prefix, string suffix, Action field)
    {
        var prefixWidth = string.IsNullOrEmpty(prefix) ? 0 : TextWidth(prefix) + AddonTextGap;
        var suffixWidth = string.IsNullOrEmpty(suffix) ? 0 : AddonTextGap + TextWidth(suffix);
        return new RowAddon(prefixWidth + AddonInputWidth + suffixWidth, () =>
        {
            var start = ImGui.GetCursorScreenPos();
            var dl = ImGui.GetWindowDrawList();
            var color = MenuTheme.U32(MenuTheme.TextDim);
            var textY = MathF.Round(start.Y + (MenuTheme.ControlHeight - ImGui.GetTextLineHeight()) / 2);
            if (prefixWidth > 0) dl.AddText(new Vector2(start.X, textY), color, prefix);
            CenterFrame(start + new Vector2(prefixWidth, 0));
            field();
            if (suffixWidth > 0) dl.AddText(new Vector2(start.X + prefixWidth + AddonInputWidth + AddonTextGap, textY), color, suffix);
        });
    }

    private RowAddon IntAddon(string id, RangeNode<int> node, string prefixEnglish, string prefixRussian, string suffixEnglish, string suffixRussian) =>
        NumberAddon(prefixEnglish == null ? null : T(prefixEnglish, prefixRussian), suffixEnglish == null ? null : T(suffixEnglish, suffixRussian), () =>
        {
            if (TypedInt(id, node.Value, AddonInputWidth, null) is { } typed) node.Value = Math.Clamp(typed, node.Min, node.Max);
        });

    private RowAddon FloatAddon(string id, RangeNode<float> node, string format, string prefixEnglish, string prefixRussian, string suffixEnglish,
        string suffixRussian) =>
        NumberAddon(prefixEnglish == null ? null : T(prefixEnglish, prefixRussian), suffixEnglish == null ? null : T(suffixEnglish, suffixRussian), () =>
        {
            if (TypedFloat(id, node.Value, format, AddonInputWidth, null) is { } typed) node.Value = Math.Clamp(typed, node.Min, node.Max);
        });

    /// <summary>A slider that shows a fraction as a percentage: 1.3 is 130%.</summary>
    private static void PercentSlider(string id, RangeNode<float> node, float width)
    {
        var percent = node.Value * 100f;
        ImGui.SetNextItemWidth(width);
        if (ImGui.SliderFloat($"##{id}", ref percent, node.Min * 100f, node.Max * 100f, "%.0f%%"))
        {
            node.Value = Math.Clamp(percent / 100f, node.Min, node.Max);
        }
    }

    #endregion

    #region Rows

    /// <summary>A setting row: the caption left (hover the circle for the help), the control right.</summary>
    private void MenuRow(string english, string russian, string helpEnglish, string helpRussian, float controlWidth, Action control, bool enabled = true,
        Vector4? labelColor = null) =>
        MenuTheme.Row(T(english, russian), HelpText(helpEnglish, helpRussian), new Vector2(controlWidth, MenuTheme.ControlHeight), control, enabled,
            labelColor);

    /// <summary>
    /// A row of pieces that wrap onto more lines when the page is narrow. <paramref name="draw"/> gets where each piece
    /// starts on the screen, and the width they wrapped in.
    /// </summary>
    private void FlowRow(string english, string russian, string helpEnglish, string helpRussian, float[] widths, float[] gaps,
        Action<Vector2[], float> draw, bool enabled = true)
    {
        MenuTheme.Row(T(english, russian), HelpText(helpEnglish, helpRussian),
            max =>
            {
                MenuTheme.Flow(widths, gaps, max, out var size);
                return size;
            },
            (max, _) =>
            {
                var start = ImGui.GetCursorScreenPos();
                var at = MenuTheme.Flow(widths, gaps, max, out var _);
                draw(at.Select(x => start + x).ToArray(), max);
            }, enabled);
    }

    /// <summary>Puts the cursor where a native widget of frame height sits centred in a row.</summary>
    private static void CenterFrame(Vector2 start) =>
        ImGui.SetCursorScreenPos(start + new Vector2(0, MathF.Round((MenuTheme.ControlHeight - ImGui.GetFrameHeight()) / 2)));

    private static void DrawToggle(string id, ToggleNode node)
    {
        var start = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(start + new Vector2(0, (MenuTheme.ControlHeight - MenuTheme.ToggleSize.Y) / 2));
        MenuTheme.Toggle($"##switch_{id}", node);
    }

    /// <param name="extra">A number in the same row: the value the switch is about</param>
    private void RowSwitch(string id, ToggleNode node, string english, string russian, string helpEnglish = null, string helpRussian = null,
        RowAddon? extra = null, bool enabled = true)
    {
        var toggle = MenuTheme.ToggleSize.X;
        if (extra is not { } addon)
        {
            MenuRow(english, russian, helpEnglish, helpRussian, toggle, () => DrawToggle(id, node), enabled);
            return;
        }

        float[] gaps = [0, AddonGap];
        float[] besideLabel = [addon.Width, toggle];
        float[] underLabel = [toggle, addon.Width];
        MenuTheme.Row(T(english, russian), HelpText(helpEnglish, helpRussian),
            max =>
            {
                MenuTheme.Flow(besideLabel, gaps, max, out var size);
                return size;
            },
            (max, stacked) =>
            {
                // beside the label the switch keeps to the right edge, as in every other row; under it the switch comes first
                var start = ImGui.GetCursorScreenPos();
                var at = MenuTheme.Flow(stacked ? underLabel : besideLabel, gaps, max, out _);
                ImGui.SetCursorScreenPos(start + (stacked ? at[1] : at[0]));
                addon.Draw();
                ImGui.SetCursorScreenPos(start + (stacked ? at[0] : at[1]));
                DrawToggle(id, node);
            }, enabled);
    }

    /// <summary>A row of answers to pick one from; they wrap onto more lines when the page is narrow.</summary>
    /// <param name="extra">More after the answers: the number of a custom answer</param>
    private void RowChoice(string id, string english, string russian, IReadOnlyList<string> options, int selected, Action<int> pick,
        string helpEnglish = null, string helpRussian = null, RowAddon? extra = null, bool enabled = true)
    {
        var (widths, gaps) = MenuTheme.SegmentPieces(options);
        if (extra is { } addon)
        {
            widths = [.. widths, addon.Width];
            gaps = [.. gaps, AddonGap];
        }

        FlowRow(english, russian, helpEnglish, helpRussian, widths, gaps, (at, max) =>
        {
            // the answers wrap in the same width as the whole flow, so they lie where the flow put them: a flow places each
            // piece by the pieces before it only
            ImGui.SetCursorScreenPos(at[0]);
            var clicked = MenuTheme.Segmented($"##{id}", options, selected, max);
            if (extra is { } a)
            {
                ImGui.SetCursorScreenPos(at[^1]);
                a.Draw();
            }

            if (clicked >= 0 && clicked != selected) pick(clicked);
        }, enabled);
    }

    /// <summary>
    /// A choice of where something starts: everything (from 0), 30+, 50+ or 500+ chaos, or "Custom" with a chaos value of the
    /// player's own typed right in the row. The typed value is kept while another answer is chosen.
    /// </summary>
    private void RowLevel(string id, LevelChoice choice, int from, string english, string russian, string helpEnglish = null, string helpRussian = null,
        bool enabled = true)
    {
        var options = new List<string>();
        for (var level = from; level <= 3; level++)
        {
            options.Add(level == 0 ? T("All", "Всё") : $"{FormatCompact(PresetFloor(level), 0)}+");
        }

        var customIndex = options.Count;
        options.Add(T("Custom", "Своё"));
        var selected = choice.IsCustom ? customIndex : Math.Clamp(choice.Level.Value, from, 3) - from;
        const string levelHelpEnglish = "Prices in chaos. Custom: type any price.";
        const string levelHelpRussian = "Цены в хаосе. «Своё» - введите любую цену.";
        RowChoice(id, english, russian, options, selected, i => choice.Level.Value = i == customIndex ? LevelChoice.Custom : i + from,
            helpEnglish == null ? levelHelpEnglish : $"{helpEnglish} {levelHelpEnglish}",
            helpRussian == null ? levelHelpRussian : $"{helpRussian} {levelHelpRussian}",
            choice.IsCustom ? IntAddon($"{id}_chaos", choice.Chaos, null, null, "chaos", "хаоса") : null, enabled);
    }

    /// <summary>Steps of a number whose "Custom" shows a slider, opened by hand or because the number lies between the steps.</summary>
    private readonly HashSet<string> _customStepsOpen = [];

    /// <summary>A few named steps of a fraction, and "Custom" for any value in between, set in percent with a slider in the row.</summary>
    private void RowSteps(string id, RangeNode<float> node, string english, string russian, IReadOnlyList<(float Value, string English, string Russian)> steps,
        string customEnglish, string customRussian, string helpEnglish = null, string helpRussian = null, bool enabled = true)
    {
        var matched = -1;
        for (var i = 0; i < steps.Count; i++)
        {
            if (MathF.Abs(node.Value - steps[i].Value) < 0.01f) matched = i;
        }

        var customIndex = steps.Count;
        var custom = matched < 0 || _customStepsOpen.Contains(id);
        var options = steps.Select(x => T(x.English, x.Russian)).Append(T(customEnglish, customRussian)).ToList();
        const float sliderWidth = 160f;
        RowAddon? slider = custom
            ? new RowAddon(sliderWidth, () =>
            {
                CenterFrame(ImGui.GetCursorScreenPos());
                PercentSlider($"{id}_custom", node, sliderWidth);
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
            helpEnglish, helpRussian, slider, enabled);
    }

    /// <summary>A whole number: a slider for a short range, a typed number for a long one.</summary>
    private void RowInt(string id, RangeNode<int> node, string english, string russian, string helpEnglish = null, string helpRussian = null,
        bool enabled = true)
    {
        if (node.Max - node.Min > 400)
        {
            var field = IntAddon(id, node, null, null, null, null);
            MenuRow(english, russian, helpEnglish, helpRussian, field.Width, field.Draw, enabled);
            return;
        }

        MenuRow(english, russian, helpEnglish, helpRussian, SliderWidth, () =>
        {
            CenterFrame(ImGui.GetCursorScreenPos());
            var value = node.Value;
            ImGui.SetNextItemWidth(SliderWidth);
            if (ImGui.SliderInt($"##{id}", ref value, node.Min, node.Max)) node.Value = Math.Clamp(value, node.Min, node.Max);
        }, enabled);
    }

    /// <summary>A fractional number on a slider.</summary>
    private void RowFloat(string id, RangeNode<float> node, string format, string english, string russian, string helpEnglish = null,
        string helpRussian = null)
    {
        MenuRow(english, russian, helpEnglish, helpRussian, SliderWidth, () =>
        {
            CenterFrame(ImGui.GetCursorScreenPos());
            var value = node.Value;
            ImGui.SetNextItemWidth(SliderWidth);
            if (ImGui.SliderFloat($"##{id}", ref value, node.Min, node.Max, format)) node.Value = Math.Clamp(value, node.Min, node.Max);
        });
    }

    /// <summary>A fraction on a slider in percent.</summary>
    private void RowPercent(string id, RangeNode<float> node, string english, string russian, string helpEnglish = null, string helpRussian = null)
    {
        MenuRow(english, russian, helpEnglish, helpRussian, SliderWidth, () =>
        {
            CenterFrame(ImGui.GetCursorScreenPos());
            PercentSlider(id, node, SliderWidth);
        });
    }

    /// <summary>A typed fraction with words around it, as the only control of a row.</summary>
    private void RowNumber(string id, RangeNode<float> node, string format, string english, string russian, string prefixEnglish, string prefixRussian,
        string suffixEnglish, string suffixRussian, string helpEnglish = null, string helpRussian = null)
    {
        var field = FloatAddon(id, node, format, prefixEnglish, prefixRussian, suffixEnglish, suffixRussian);
        MenuRow(english, russian, helpEnglish, helpRussian, field.Width, field.Draw);
    }

    /// <summary>Two typed numbers, X and Y, in one row.</summary>
    private void RowXY(string id, RangeNode<int> x, RangeNode<int> y, string english, string russian, string helpEnglish = null, string helpRussian = null,
        bool enabled = true)
    {
        var fieldX = IntAddon($"{id}_x", x, "X", "X", null, null);
        var fieldY = IntAddon($"{id}_y", y, "Y", "Y", null, null);
        FlowRow(english, russian, helpEnglish, helpRussian, [fieldX.Width, fieldY.Width], [0, AddonGap + 4], (at, _) =>
        {
            ImGui.SetCursorScreenPos(at[0]);
            fieldX.Draw();
            ImGui.SetCursorScreenPos(at[1]);
            fieldY.Draw();
        }, enabled);
    }

    /// <summary>Colour swatches with their captions, wrapping when the page is narrow.</summary>
    private void RowColors(string id, string english, string russian, IReadOnlyList<(ColorNode Node, string English, string Russian)> colors,
        string helpEnglish = null, string helpRussian = null)
    {
        var frame = ImGui.GetFrameHeight();
        var inner = ImGui.GetStyle().ItemInnerSpacing.X;
        var labels = colors.Select(c => T(c.English, c.Russian)).ToArray();
        var widths = labels.Select(label => frame + inner + TextWidth(label)).ToArray();
        var gaps = Enumerable.Repeat(20f, colors.Count).ToArray();
        FlowRow(english, russian, helpEnglish, helpRussian, widths, gaps, (at, _) =>
        {
            for (var i = 0; i < colors.Count; i++)
            {
                CenterFrame(at[i]);
                ColorSwatch($"{labels[i]}##{id}.{i}", colors[i].Node);
            }
        });
    }

    /// <summary>
    /// A hotkey: the button shows the key and opens the ExileApi key picker. The picker button shows only the text it is
    /// given, so the key is put into it; the part after ### keeps its id (and that of its popup) the same whatever the key.
    /// </summary>
    private void RowKey(string id, HotkeyNodeV2 node, string english, string russian, string helpEnglish = null, string helpRussian = null)
    {
        var key = node.Value?.ToString();
        if (string.IsNullOrEmpty(key) || key == "None") key = T("Not set", "Не задана");
        var width = TextWidth(key) + ImGui.GetStyle().FramePadding.X * 2;
        MenuRow(english, russian, helpEnglish, helpRussian, width, () =>
        {
            CenterFrame(ImGui.GetCursorScreenPos());
            if (node.DrawPickerButton($"{key}###{id}")) RegisterHotkey(node);
            ItemTip(T("Click and press a key", "Щёлкните и нажмите клавишу"));
        });
    }

    /// <summary>A row with the list of sounds and a button that plays the chosen one.</summary>
    private void RowSound(string id, ListNode node, string english, string russian, string helpEnglish, string helpRussian, bool enabled = true)
    {
        MenuRow(english, russian, helpEnglish, helpRussian, MenuItemWidth + 8 + ImGui.GetFrameHeight(), () =>
        {
            CenterFrame(ImGui.GetCursorScreenPos());
            ComboBox($"##sound_{id}", node, SoundDisplayName);
            ImGui.SameLine(0, 8);
            ListenButton(id, node.Value);
        }, enabled);
    }

    /// <summary>A row with framed buttons; returns the index of the clicked one, or -1.</summary>
    private int RowButtons(string id, string english, string russian, IReadOnlyList<string> buttons, string helpEnglish = null, string helpRussian = null,
        bool enabled = true)
    {
        var clicked = -1;
        var (widths, gaps) = MenuTheme.SegmentPieces(buttons);
        FlowRow(english, russian, helpEnglish, helpRussian, widths, gaps, (at, max) =>
        {
            ImGui.SetCursorScreenPos(at[0]);
            clicked = MenuTheme.Segmented($"##{id}", buttons, -1, max);
        }, enabled);
        return enabled ? clicked : -1;
    }

    /// <summary>A row with one framed button; returns true when it is clicked.</summary>
    private bool RowButton(string id, string english, string russian, string buttonEnglish, string buttonRussian, string helpEnglish = null,
        string helpRussian = null, bool enabled = true) =>
        RowButtons(id, english, russian, [T(buttonEnglish, buttonRussian)], helpEnglish, helpRussian, enabled) == 0;

    /// <summary>A row that only tells something: the text where a control would be.</summary>
    private void RowInfo(string english, string russian, string text, string helpEnglish = null, string helpRussian = null, Vector4? color = null)
    {
        MenuRow(english, russian, helpEnglish, helpRussian, TextWidth(text), () =>
        {
            var start = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddText(start + new Vector2(0, MathF.Round((MenuTheme.ControlHeight - ImGui.GetTextLineHeight()) / 2)),
                MenuTheme.U32(color ?? MenuTheme.TextSoft), text);
        });
    }

    #endregion

    #region Prices

    private void DrawPricesPage()
    {
        var overlay = Settings.PriceOverlaySettings;
        var style = Settings.StyleSettings;

        RowSwitch("overlayShow", overlay.Show, "Prices on items", "Цены на предметах",
            "A strip with the price on every item.", "Полоса с ценой на каждом предмете.");
        string[] marks = [StyleSettings.MarkSymbol, StyleSettings.MarkLetter, StyleSettings.MarkBoth];
        RowChoice("currencyMark", "Currency mark", "Обозначение валюты",
            [T("Icons", "Иконки"), T("Letters D / C", "Буквы D / C"), T("Both", "Оба")],
            Array.IndexOf(marks, style.CurrencyMark.Value), i => style.CurrencyMark.Value = marks[i],
            "How chaos and divines are marked in the prices on items and on the ground. Panels, alerts and the tooltip always show icons.",
            "Как отмечать хаос и бошечки в ценах на предметах и на земле. В панелях, уведомлениях и подсказке всегда иконки.");
        RowSwitch("showInDivines", style.ShowExpensiveInDivines, "Expensive in divines", "Дорогое в бошечках",
            "Prices from this value on are written in divines instead of chaos.", "Цены от этого значения пишутся в бошечках, а не в хаосе.",
            style.ShowExpensiveInDivines ? FloatAddon("divineSwitch", style.DivineSwitchThreshold, "%.2f", "from", "от", "divine", "бошечки") : null);
        RowSwitch("overlayMinOnly", overlay.ShowAboveMinValueOnly, "Hide cheap items", "Скрывать дешёвое",
            "Items worth this much or less get no price strip.", "Предметы с такой ценой и дешевле остаются без полосы с ценой.",
            overlay.ShowAboveMinValueOnly ? FloatAddon("overlayMin", overlay.MinValueForDisplay, "%.1f", "up to", "до", "chaos", "хаоса") : null);
        RowValueLevels();
    }

    /// <summary>
    /// The three levels of the price colour as three numbers in one row, each in its own colour. They always stay in order:
    /// raising one pushes the next up, once the number is typed in.
    /// </summary>
    private void RowValueLevels()
    {
        var v = Settings.VisualPriceSettings;
        var st = Settings.StyleSettings;
        var levels = new[]
        {
            (Node: v.SemiValuableColorThreshold, Tip: T("Notable: lighter text from this price", "Заметное: светлый текст от этой цены"),
                Color: st.SemiValuableTextColor.Value),
            (Node: v.ValuableColorThreshold, Tip: T("Valuable: gold text from this price", "Ценное: золотой текст от этой цены"),
                Color: st.ValuableTextColor.Value),
            (Node: v.ExtraValuableColorThreshold,
                Tip: T("Extra valuable: a plate, a gold frame and the second drop sound from this price",
                    "Очень ценное: плашка, золотая рамка и второй звук дропа от этой цены"),
                Color: st.ExtraValuableTextColor.Value),
        };

        const float mark = 10f, input = 76f;
        const float piece = mark + 8 + input;
        FlowRow("Price colour levels, chaos", "Уровни цвета цены, хаос",
            "From which price the text turns lighter (notable), gold (valuable), and gets a plate and a gold frame (extra valuable). " +
            "From the extra valuable level the second drop sound plays.",
            "С какой цены текст становится светлее (заметное), золотым (ценное) и получает плашку с золотой рамкой (очень ценное). " +
            "С уровня «очень ценное» играет второй звук дропа.",
            [piece, piece, piece], [0, AddonGap, AddonGap], (at, _) =>
            {
                var dl = ImGui.GetWindowDrawList();
                for (var i = 0; i < levels.Length; i++)
                {
                    var (node, tip, color) = levels[i];
                    var p = at[i];
                    MenuDiamond(dl, new Vector2(p.X + mark / 2, p.Y + MenuTheme.ControlHeight / 2), mark, color);
                    CenterFrame(p + new Vector2(mark + 8, 0));
                    ImGui.PushStyleColor(ImGuiCol.Text, MenuTheme.FromColor(color));
                    var typed = TypedInt($"valueLevel{i}", node.Value, input, tip);
                    ImGui.PopStyleColor();
                    if (typed is { } value) SetValueLevel(i, Math.Clamp(value, 0, 100000));
                }
            });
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
        var visual = Settings.VisualPriceSettings;
        var data = Settings.DataSourceSettings;

        RowSwitch("overlayHover", overlay.DoNotDrawWhileAnItemIsHovered, "Hide prices while hovering an item", "Прятать цены при наведении",
            "While the cursor is on an item, the price strips are hidden and do not cover the game tooltip.",
            "Пока курсор на предмете, цены не рисуются и не закрывают подсказку игры.");
        RowInt("overlayHeight", overlay.BoxHeight, "Strip height, px", "Высота полосы, пикс.",
            "Never thinner than a line of text.", "Не тоньше строки текста.");
        RowSwitch("overlayUnit", overlay.ShowUnitValue, "Price per item in stacks", "Цена за штуку в стопках",
            "A stack shows the price of one item instead of the whole stack. A price below the number is red.",
            "У стопки показывается цена одной штуки, а не всей стопки. Цена ниже указанной - красная.",
            overlay.ShowUnitValue ? FloatAddon("overlayUnitHint", overlay.UnitValueHintThreshold, "%.2f", "red below", "красная ниже", "chaos", "хаоса") : null);
        RowChoice("digits", "Decimals in small prices", "Знаков после запятой", ["0", "1", "2"],
            Math.Clamp(visual.SignificantDigits.Value, 0, 2), i => visual.SignificantDigits.Value = Math.Clamp(i, visual.SignificantDigits.Min, visual.SignificantDigits.Max),
            "For prices under 10 chaos. From 10 to 100 there is one at most, from 100 on none.",
            "Для цен меньше 10 хаоса. От 10 до 100 - не больше одного, от 100 - целые числа.");
        RowInt("updatePeriod", data.ItemUpdatePeriodMs, "Price refresh interval, ms", "Интервал пересчёта цен, мс",
            "How often the items in the stash, the inventory and open windows are read again. Lower reacts faster, higher spares the CPU.",
            "Как часто заново читаются предметы в тайнике, инвентаре и открытых окнах. Меньше - быстрее отклик, больше - меньше нагрузка на процессор.");

        var defaults = DefaultVisualPrices;
        var reset = $"{defaults.SemiValuableColorThreshold.Value} / {defaults.ValuableColorThreshold.Value} / {defaults.ExtraValuableColorThreshold.Value}";
        if (RowButton("valueLevelsReset", "Colour levels by default", "Уровни цвета по умолчанию", $"Back to {reset}", $"Вернуть {reset}"))
        {
            visual.SemiValuableColorThreshold.Value = defaults.SemiValuableColorThreshold.Value;
            visual.ValuableColorThreshold.Value = defaults.ValuableColorThreshold.Value;
            visual.ExtraValuableColorThreshold.Value = defaults.ExtraValuableColorThreshold.Value;
        }

        MenuGroup("Where the price sits on an item", "Где цена стоит на предмете");
        MenuNote(
            "For each type of stash tab. In tabs with fixed slots (currency, fragments) the price reads better above the cell.",
            "Для каждого типа вкладки тайника. Во вкладках с фиксированными ячейками (валюта, фрагменты) цена лучше читается над ячейкой.");
        DrawStashLayoutTable();
    }

    /// <summary>Where the price strip sits, as the four answers a player knows: (vertical, edge) pairs.</summary>
    private static readonly (PriceOverlayVertical Vertical, PriceOverlayEdge Edge)[] StripPlaces =
    [
        (PriceOverlayVertical.Top, PriceOverlayEdge.Outside),
        (PriceOverlayVertical.Top, PriceOverlayEdge.Inside),
        (PriceOverlayVertical.Bottom, PriceOverlayEdge.Inside),
        (PriceOverlayVertical.Bottom, PriceOverlayEdge.Outside),
    ];

    private void DrawStashLayoutTable()
    {
        var stash = Settings.StashValueSettings;
        string[] places =
        [
            T("Above the cell", "Над ячейкой"),
            T("Top of the cell", "Вверху ячейки"),
            T("Bottom of the cell", "Внизу ячейки"),
            T("Below the cell", "Под ячейкой"),
        ];
        var style = ImGui.GetStyle();
        var comboWidth = places.Max(TextWidth) + style.FramePadding.X * 2 + ImGui.GetFrameHeight() + 8;
        if (!ImGui.BeginTable("##stashTabPlaces", 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.NoSavedSettings)) return;
        try
        {
            ImGui.TableSetupColumn(T("Tab", "Вкладка"), ImGuiTableColumnFlags.WidthStretch, 0f);
            ImGui.TableSetupColumn(T("Price", "Цена"), ImGuiTableColumnFlags.WidthFixed, 0f);
            ImGui.TableSetupColumn(T("Where", "Где"), ImGuiTableColumnFlags.WidthFixed, comboWidth);
            ImGui.TableHeadersRow();
            foreach (var type in Enum.GetValues<InventoryType>())
            {
                var typeName = type.ToString();
                var layout = stash.GetPriceOverlayLayout(type);
                var enabled = layout.Enabled;
                // a layout of a hand edited config that is no known one counts as inside at the bottom, as the strips draw it
                var place = Array.IndexOf(StripPlaces, (layout.Vertical, layout.Edge));
                if (place < 0) place = 2;

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(StashTabName(typeName));
                if (_menuRussian) ItemTip(typeName);

                ImGui.TableNextColumn();
                var changed = ImGui.Checkbox($"##stashEnabled{typeName}", ref enabled);

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(comboWidth);
                changed |= ImGui.Combo($"##stashPlace{typeName}", ref place, places, places.Length);

                // a new layout each time: the one read above may be the default shared by other tab types
                if (changed)
                {
                    var (vertical, edge) = StripPlaces[Math.Clamp(place, 0, StripPlaces.Length - 1)];
                    stash.SetPriceOverlayLayout(type, new StashPriceOverlayLayout { Enabled = enabled, Vertical = vertical, Edge = edge });
                }
            }
        }
        finally
        {
            ImGui.EndTable();
        }
    }

    /// <summary>A stash tab type as players call it. By its name: the list of types differs between ExileApi versions.</summary>
    private string StashTabName(string type) => type switch
    {
        "InvalidInventory" => T("Unknown", "Неизвестная"),
        "PlayerInventory" => T("Inventory", "Инвентарь"),
        "NormalStash" => T("Normal", "Обычная"),
        "QuadStash" => T("Quad", "Квадро"),
        "CurrencyStash" => T("Currency", "Валюта"),
        "EssenceStash" => T("Essence", "Сущности"),
        "DivinationStash" => T("Divination cards", "Гадальные карты"),
        "MapStash" => T("Maps", "Карты"),
        "FragmentStash" => T("Fragments", "Фрагменты"),
        "DelveStash" => T("Delve", "Ископаемые"),
        "BlightStash" => T("Blight", "Скверна"),
        "DeliriumStash" => T("Delirium", "Делириум"),
        "MetamorphStash" => T("Metamorph", "Метаморф"),
        "UniqueStash" => T("Uniques", "Уникальные"),
        "FlaskStash" => T("Flasks", "Флаконы"),
        "GemStash" => T("Gems", "Камни"),
        "VendorInventory" => T("Vendor", "Торговец"),
        "UltimatumStash" => T("Ultimatum", "Ультиматум"),
        "BreachStash" => T("Breach", "Разлом"),
        _ => type,
    };

    #endregion

    #region Ground

    private void DrawGroundPage()
    {
        var ground = Settings.GroundItemSettings;
        var unique = Settings.UniqueIdentificationSettings;
        var pickup = Settings.PickupSettings;

        RowSwitch("groundShow", ground.PriceItemsOnGround, "Prices on the ground", "Цены на земле",
            "A price plate next to the item name. An unidentified unique shows from its cheapest to its most expensive variant.",
            "Плашка с ценой рядом с названием предмета. У неопознанного уника - от самого дешёвого до самого дорогого варианта.");
        RowLevel("groundFrom", ground.ShowFrom, 0, "Show from", "Показывать от",
            "An unidentified unique counts as its most expensive variant.",
            "Неопознанный уник считается по самому дорогому варианту.", ground.PriceItemsOnGround);
        RowSwitch("groundBest", ground.HighlightBestDrop, "Glow around the most valuable", "Свечение самого дорогого",
            "A pulsing gold glow and a marker above the most valuable item on the ground.",
            "Пульсирующее золотое свечение и метка над самым дорогим предметом на земле.");
        RowLevel("groundBestFrom", ground.HighlightFrom, 0, "Glow from", "Светится от", enabled: ground.HighlightBestDrop);
        RowSwitch("uniqueShow", unique.ShowRealUniqueNameOnGround, "Names of unidentified uniques", "Имена неопознанных уников",
            "The name of the item shows which uniques it can be, by its base and art.",
            "Вместо базы на названии предмета пишутся уники, которыми он может оказаться (по базе и картинке).");

        MenuGroup("Pickup", "Подбор");
        RowKey("pickupKey", pickup.Hotkey, "Pickup key", "Клавиша подбора",
            "Picks up the items on the ground worth the price below, nearest first, by clicking their names. " +
            "Stops when nothing is left, on Esc or when you move the mouse. No key: pickup is off.",
            "Подбирает предметы на земле от цены ниже, сначала ближние, щелчком по названию. " +
            "Останавливается, когда подбирать нечего, по Esc или если сдвинуть мышь. Без клавиши подбор выключен.");
        var keySet = pickup.Hotkey.Value?.ToString() is { Length: > 0 } key && key != "None";
        RowLevel("pickupFrom", pickup.From, 0, "Pick up from", "Подбирать от",
            "An unidentified unique counts as its most expensive variant. Items without a price are never picked up.",
            "Неопознанный уник считается по самому дорогому варианту. Предметы без цены не подбираются.", keySet);
        RowChoice("pickupMode", "How the key works", "Как работает клавиша",
            [T("Press once", "Нажатие"), T("Hold", "Удержание")], pickup.HoldToPick ? 1 : 0, i => pickup.HoldToPick.Value = i == 1,
            "Press once: everything valuable in reach is picked up; press again or Esc to stop. Hold: items are picked up while the key is held.",
            "Нажатие: подбирается всё ценное в радиусе, повторное нажатие или Esc - стоп. Удержание: подбор идёт, пока клавиша зажата.",
            enabled: keySet);
    }

    private void DrawGroundDetails()
    {
        var ground = Settings.GroundItemSettings;
        var unique = Settings.UniqueIdentificationSettings;
        var pickup = Settings.PickupSettings;

        RowSwitch("groundUniques", ground.OnlyPriceUniquesOnGround, "Prices on uniques only", "Цены только у уников",
            "Other items on the ground get no price plate.", "Остальные предметы на земле остаются без цены.");
        RowPercent("groundScale", ground.GroundPriceTextScale, "Price text size", "Размер текста цены",
            "The text is never taller than the item name.", "Текст не бывает выше названия предмета.");
        RowSwitch("groundHeist", ground.PriceHeistRewards, "Heist reward displays", "Награды на витринах Кражи",
            "Prices on the rewards behind glass in Heist.", "Цены на наградах за стеклом в Краже.");

        MenuGroup("Pickup", "Подбор");
        RowInt("pickupRange", pickup.Range, "Radius, cells", "Радиус, клеток",
            "How far from the character an item may lie to be picked up.", "Как далеко от персонажа может лежать предмет, чтобы его подобрать.");
        RowInt("pickupDelay", pickup.ClickDelayMs, "Click again after, ms", "Повторный щелчок через, мс",
            "While the character walks to a far item, it is clicked again this often. An item still lying there after 5 seconds is skipped.",
            "Пока персонаж идёт к дальнему предмету, щелчок повторяется с этим интервалом. Предмет, который лежит и через 5 секунд, пропускается.");
        RowSwitch("pickupCursor", pickup.ReturnCursor, "Put the cursor back", "Возвращать курсор",
            "When the pickup ends, the cursor goes back to where it was.", "После подбора курсор возвращается туда, где был.");
        MenuNote("Items that do not fit into the inventory are left on the ground.", "Предметы, которые не помещаются в инвентарь, остаются на земле.");

        MenuGroup("Unidentified uniques", "Неопознанные уники");
        RowSwitch("uniqueValuable", unique.OnlyShowRealUniqueNameForValuableUniques, "Only when it can be valuable", "Только если может быть ценным",
            "Names are shown only when one of the variants reaches the valuable level (Prices page).",
            "Имена показываются, только если хотя бы один вариант дотягивает до уровня «ценное» (раздел «Цены»).");
        RowSwitch("uniqueWarning", unique.ShowWarningTextForUnknownUniques, "Mark unknown ones with ???", "Помечать неизвестные знаком ???",
            "When no unique matches the base and art of the item.", "Когда ни один уник не подходит по базе и картинке предмета.");
        RowPercent("uniqueSize", unique.UniqueLabelSize, "Width of the names", "Ширина имён",
            "How much of the item name the names may take.", "Какую часть названия предмета могут занять имена.");
        RowColors("uniqueColors", "Colours", "Цвета",
        [
            (unique.UniqueItemNameTextColor, "text", "текст"),
            (unique.UniqueItemNameBackgroundColor, "background", "фон"),
        ]);
        RowColors("uniqueValuableColors", "Colours if valuable", "Цвета ценного",
        [
            (unique.ValuableUniqueItemNameTextColor, "text", "текст"),
            (unique.ValuableUniqueItemNameBackgroundColor, "background", "фон"),
        ], "From the valuable level (Prices page).", "От уровня «ценное» (раздел «Цены»).");

        MenuGroup("Never suggest these uniques", "Не предлагать эти уники");
        MenuNote(
            "Names in English or in the language of the client. Applied after the next area change.",
            "Названия на английском или на языке клиента. Применяется после смены локации.");
        var excluded = unique.ExcludedUniques.Content;
        var remove = T("Remove", "Убрать");
        var style = ImGui.GetStyle();
        var removeWidth = TextWidth(remove) + style.FramePadding.X * 2;
        for (var i = 0; i < excluded.Count; i++)
        {
            var name = excluded[i].Value ?? "";
            ImGui.SetNextItemWidth(MathF.Max(80, MathF.Min(MenuItemWidth + 120, ImGui.GetContentRegionAvail().X - removeWidth - style.ItemSpacing.X)));
            if (ImGui.InputText($"##excludedUnique{i}", ref name, 120)) excluded[i].Value = name;
            ImGui.SameLine();
            if (ImGui.Button($"{remove}##excludedRemove{i}"))
            {
                // the rest of the list is drawn next frame: drawn now, the next row would take the ids of the removed one
                excluded.RemoveAt(i);
                break;
            }
        }

        if (ImGui.Button($"{T("Add a unique", "Добавить уник")}##excludedAdd")) excluded.Add(new TextNode(""));

        MenuGroup("Unique art", "Картинки уников");
        RowSwitch("uniqueIgnoreGame", unique.IgnoreGameUniqueArtMapping, "Use the saved file only", "Только сохранённый файл",
            "Do not read the game files to match art to uniques: use uniqueArtMapping.json only.",
            "Не читать файлы игры, чтобы сопоставить картинки и уники: брать только uniqueArtMapping.json.");
        if (RowButton("rebuildMapping", "Save from the game files", "Сохранить из файлов игры", "Save", "Сохранить",
                "Writes uniqueArtMapping.json next to the plugin. It is used when the game files cannot be read.",
                "Записывает uniqueArtMapping.json рядом с плагином. Он используется, когда файлы игры прочитать не удаётся."))
        {
            RebuildUniqueArtMappingBackup();
        }
    }

    #endregion

    #region Alerts

    private static readonly string[] AlertStyles =
        [DropAlertSettings.StyleBanner, DropAlertSettings.StyleCard, DropAlertSettings.StyleCompact, DropAlertSettings.StyleMinimal];

    private void DrawAlertsPage()
    {
        var alerts = Settings.DropAlertSettings;
        var on = alerts.Enabled.Value;

        RowSwitch("alertsOn", alerts.Enabled, "Show alerts", "Показывать уведомления",
            "Stays until the item is picked up. When you walk away, it dims and waits.",
            "Висит, пока предмет не подобран. Если отойти далеко, тускнеет и ждёт.");
        RowLevel("alertsFrom", alerts.From, 1, "Show from", "Показывать от",
            "An unidentified unique counts as its most expensive variant.", "Неопознанный уник считается по самому дорогому варианту.", on);
        RowChoice("alertsStyle", "Style", "Вид",
            [T("Banner", "Баннер"), T("Card", "Карточка"), T("Compact", "Строка"), T("Minimal", "Только текст")],
            Array.IndexOf(AlertStyles, alerts.Style.Value), i => alerts.Style.Value = AlertStyles[i], enabled: on);
        RowSteps("alertsSize", alerts.Scale, "Size", "Размер",
            [(0.8f, "Small", "Мелкий"), (1f, "Normal", "Обычный"), (1.3f, "Large", "Крупный")], "Custom", "Свой",
            "Text, icons, the arrow and the spacing grow together.", "Текст, иконки, стрелка и отступы меняются вместе.", on);

        if (RowButton("alertsPreview", "Try it in the game", "Проверить в игре", "Show for 8 seconds", "Показать на 8 секунд",
                "Sample alerts at the top of the screen, even with the alerts off.", "Примеры уведомлений вверху экрана, даже если они выключены."))
        {
            StartAlertPreview();
        }
    }

    private void DrawAlertsDetails()
    {
        var alerts = Settings.DropAlertSettings;

        RowInt("alertsMax", alerts.MaxShown, "At most on the screen", "Не больше на экране",
            "More alerts wait until one of these is picked up.", "Остальные ждут, пока не подберут один из показанных.");
        RowInt("alertsY", alerts.OffsetY, "From the top of the screen, px", "Отступ сверху, пикс.");
        RowKey("alertsKey", alerts.ClearHotkey, "Key to clear the alerts", "Клавиша: убрать все",
            "Removes every alert; the items still lying there do not bring them back.",
            "Убирает все уведомления; предметы, которые ещё лежат, их не вернут.");
        if (RowButton("alertsClear", "Alerts on the screen", "Уведомления на экране", "Clear now", "Убрать сейчас")) ClearDropAlerts();
        MenuNote("Alerts are also cleared when you change area.", "При смене локации уведомления убираются сами.");
    }

    #endregion

    #region Sound

    private void DrawSoundPage()
    {
        var sound = Settings.SoundNotificationSettings;
        if (SoundLibrary.Count == 0) ReloadSoundListSoon();
        var on = sound.Enabled.Value;
        var extraFrom = FormatCompact(LevelFloor(3), 0);

        RowSwitch("soundOn", sound.Enabled, "Drop sound", "Звук дропа");
        RowLevel("soundFrom", sound.From, 1, "Play from", "Звучать от", enabled: on);
        RowSound("valuable", sound.ValuableSound, "Valuable drop", "Ценный дроп",
            $"For drops cheaper than {extraFrom} chaos.", $"Для дропа дешевле {extraFrom} хаоса.", on);
        RowSound("extra", sound.ExtraValuableSound, "Extra valuable drop", "Очень ценный дроп",
            $"For drops from {extraFrom} chaos on: the extra valuable level on the Prices page.",
            $"Для дропа от {extraFrom} хаоса - уровень «очень ценное» в разделе «Цены».", on);
        RowSteps("soundVolume", sound.Volume, "Volume", "Громкость",
            [(0.5f, "Quiet", "Тихая"), (1f, "Medium", "Средняя"), (1.6f, "Loud", "Громкая")], "Custom", "Своя", enabled: on);
    }

    private void DrawSoundDetails()
    {
        var sound = Settings.SoundNotificationSettings;

        MenuGroup("All sounds", "Все звуки");
        MenuNote("Listen to them here, pick them in the two lists above.", "Здесь можно прослушать, выбрать - в двух списках выше.");
        if (ImGui.BeginTable("##soundLibrary", 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.NoSavedSettings))
        {
            ImGui.TableSetupColumn("##listen", ImGuiTableColumnFlags.WidthFixed, 0f);
            ImGui.TableSetupColumn(T("Sound", "Звук"), ImGuiTableColumnFlags.WidthStretch, 0f);
            ImGui.TableSetupColumn(T("In use", "Стоит на"), ImGuiTableColumnFlags.WidthFixed, 0f);
            ImGui.TableHeadersRow();
            foreach (var name in SoundLibrary)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ListenButton($"lib_{name}", name);
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                var valuable = name == sound.ValuableSound.Value;
                var extra = name == sound.ExtraValuableSound.Value;
                if (valuable || extra) MenuColoredText(MenuTheme.Gold, SoundDisplayName(name));
                else ImGui.TextUnformatted(SoundDisplayName(name));
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                var use = valuable && extra ? T("valuable, extra valuable", "ценный, очень ценный")
                    : valuable ? T("valuable", "ценный")
                    : extra ? T("extra valuable", "очень ценный")
                    : "";
                if (use.Length > 0) MenuColoredText(MenuTheme.TextDim, use);
            }

            ImGui.EndTable();
        }

        MenuGroup("Your own sounds", "Свои звуки");
        MenuNote(
            $"Put sound files into the sounds folder and press Reload: they appear in the lists. Most formats work (WAV, MP3, OGG, FLAC, M4A and others). " +
            $"A sound longer than {MaxSoundSeconds:0} seconds is cut. A short sound without silence at the start works best. An edited built-in sound keeps your version.",
            $"Положите файлы в папку звуков и нажмите «Перечитать» - они появятся в списках. Подходят почти все форматы (WAV, MP3, OGG, FLAC, M4A и другие). " +
            $"Звук длиннее {MaxSoundSeconds:0} секунд обрезается. Лучше всего короткий звук без тишины в начале. Изменённый встроенный звук не перезаписывается.");
        var folder = RowButtons("soundLibraryFolder", "Sounds folder", "Папка звуков", [T("Open", "Открыть"), T("Reload", "Перечитать")]);
        if (folder == 0)
        {
            Directory.CreateDirectory(SoundDirectory);
            StartProcess(new ProcessStartInfo("explorer.exe", SoundDirectory));
        }
        else if (folder == 1)
        {
            ReloadSoundList();
        }

        var converting = SoundConversionsPending;
        if (converting > 0) MenuNote($"Converting to WAV: {converting}...", $"Переводятся в WAV: {converting}...");
        if (RejectedSoundFiles.Count > 0)
        {
            MenuWarning(
                $"{T("Could not be read, skipped", "Не удалось прочитать, пропущены")}: {string.Join(", ", RejectedSoundFiles.Take(6))}{(RejectedSoundFiles.Count > 6 ? " ..." : "")}");
        }

        MenuGroup("A sound of its own for a unique", "Свой звук для уника");
        MenuNote(
            "Put a file named after the unique next to the settings, for example Mageblood.wav or Mageblood.mp3 (the English name). It plays instead of the drop sound.",
            "Положите рядом с настройками файл с названием уника, например Mageblood.wav или Mageblood.mp3 (название английское). Он играет вместо звука дропа.");
        RowSwitch("soundCustomBelow", sound.PlayCustomSoundsIfBelowThreshold, "At any price", "При любой цене",
            "Off: only when the drop reaches the Play from price.", "Выкл.: только если дроп дотягивает до цены «Звучать от».");
        if (RowButton("soundFolder", "Settings folder", "Папка настроек", "Open", "Открыть"))
        {
            StartProcess(new ProcessStartInfo("explorer.exe", ConfigDirectory));
        }

        if (RowButton("soundReset", "Items already on the screen", "Предметы на экране", "Play again", "Озвучить заново",
                "Drops that have already played their sound play it again.", "Предметы, которые уже прозвучали, прозвучат снова."))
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

        RowSwitch("stashShow", Settings.StashValueSettings.Show, "Stash tab value", "Ценность вкладки тайника",
            "The total of the open tab and its most valuable items.", "Сумма открытой вкладки и самые ценные предметы в ней.");
        RowSwitch("inventoryShow", Settings.InventoryValueSettings.Show, "Inventory total and prices", "Сумма и цены в инвентаре");
        RowSwitch("leagueTotals", league.ShowWindowTotals, "League and vendor windows", "Окна лиг и торговцев",
            "The name of the window, what the offered items are worth and the three most valuable of them.",
            "Название окна, сколько стоят предложенные предметы и три самых ценных из них.");
        RowSwitch("tradeShow", Settings.TradeWindowSettings.Show, "Trade window", "Окно обмена",
            "What each side offers and your profit or loss. Also in the window for selling to a vendor.",
            "Сколько стоит предложение каждой стороны, ваша выгода или убыток. Также в окне продажи торговцу.");
        RowSwitch("leagueUltimatum", league.ShowUltimatumOverlay, "Ultimatum", "Ультиматум",
            "Prices on the rewards and, from the first beaten wave on, a panel: earned so far, the next wave and the final round.",
            "Цены на наградах и, с первой пройденной волны, панель: сколько заработано, следующая волна и последний раунд.");
        RowSwitch("hoverShow", Settings.HoveredItemSettings.Show, "Price tooltip on hover", "Подсказка с ценой при наведении");

        if (RowButton("resetPanels", "Moved panels", "Сдвинутые панели", "Put all back", "Вернуть все на место", enabled: style.PanelOffsets.Count > 0))
            style.PanelOffsets.Clear();
    }

    private void DrawPanelsDetails()
    {
        var stash = Settings.StashValueSettings;
        var inventory = Settings.InventoryValueSettings;
        var hover = Settings.HoveredItemSettings;
        var trade = Settings.TradeWindowSettings;
        var league = Settings.LeagueSpecificSettings;

        MenuGroup("Stash tab value", "Ценность вкладки");
        RowXY("stashPos", stash.PositionX, stash.PositionY, "Position, px", "Положение, пикс.",
            "The top left corner on the screen. Dragging the panel moves it from here.",
            "Левый верхний угол на экране. Если перетащить панель, она сдвигается от этой точки.");
        RowInt("stashTop", stash.TopValuedItemCount, "Most valuable items listed", "Самых ценных в списке");
        RowSwitch("stashBackground", stash.EnableBackground, "Background", "Фон панели");
        RowSwitch("stashChat", stash.IgnoreChatPanel, "Keep it while the chat is open", "Не прятать при открытом чате");

        MenuGroup("Inventory", "Инвентарь");
        var inventoryOn = inventory.Show.Value;
        RowSwitch("inventoryItems", inventory.ShowItemPrices, "Prices on inventory items", "Цены на предметах инвентаря", enabled: inventoryOn);
        RowSwitch("inventoryDock", inventory.DockTotalToInventory, "Total above the inventory", "Сумма над инвентарём",
            "Off: place it by hand with the position below.", "Выкл.: поставьте её вручную в положение ниже.", enabled: inventoryOn);
        RowXY("inventoryPos", inventory.PositionX, inventory.PositionY, "Position, px", "Положение, пикс.",
            "The top left corner on the screen.", "Левый верхний угол на экране.", inventoryOn && !inventory.DockTotalToInventory);

        MenuGroup("Tooltip on hover", "Подсказка при наведении");
        RowSwitch("hoverFixed", hover.FixedPosition, "Fixed place on the screen", "На одном месте экрана",
            "Off: the tooltip follows the cursor.", "Выкл.: подсказка следует за курсором.");
        if (hover.FixedPosition)
        {
            RowXY("hoverFixedPos", hover.FixedX, hover.FixedY, "Position, px", "Положение, пикс.",
                "The top left corner on the screen.", "Левый верхний угол на экране.");
        }
        else
        {
            RowXY("hoverOffset", hover.OffsetX, hover.OffsetY, "Shift from the cursor, px", "Сдвиг от курсора, пикс.",
                "Minus: left or up, plus: right or down. 0 and 0 is the usual place next to the cursor.",
                "Минус - влево или вверх, плюс - вправо или вниз. 0 и 0 - обычное место рядом с курсором.");
        }

        RowNumber("fraction", Settings.VisualPriceSettings.MaximalValueForFractionalDisplay, "%.2f", "Small prices as 1/N", "Мелкие цены дробью",
            "below", "ниже", "chaos", "хаоса",
            "In the tooltip a price of 0.05 chaos reads as 1/20. 0: off.", "В подсказке цена 0.05 хаоса пишется как 1/20. 0 - выключить.");
        var spark = hover.Sparkline;
        RowSwitch("sparkShow", spark.Enabled, "Price chart for 7 days", "График цены за 7 дней");
        if (spark.Enabled)
        {
            RowInt("sparkWidth", spark.Width, "Chart width, px", "Ширина графика, пикс.");
            RowInt("sparkHeight", spark.Height, "Chart height, px", "Высота графика, пикс.");
            RowFloat("sparkLine", spark.TrendThickness, "%.1f", "Line thickness, px", "Толщина линии, пикс.");
            RowFloat("sparkBorder", spark.BorderThickness, "%.1f", "Frame thickness, px", "Толщина рамки, пикс.");
            RowFloat("sparkPadding", spark.Padding, "%.1f", "Inner padding, px", "Отступ внутри, пикс.");
            RowColors("sparkColors", "Chart colours", "Цвета графика",
            [
                (spark.UpTrendColor, "rise", "рост"),
                (spark.DownTrendColor, "fall", "падение"),
                (spark.AxisColor, "frame", "рамка"),
            ]);
        }

        MenuGroup("Trade window", "Окно обмена");
        RowXY("tradeOffset", trade.OffsetX, trade.OffsetY, "Panel shift, px", "Сдвиг панели, пикс.",
            "From its place to the right of the trade window. Minus: left or up.", "От места справа от окна обмена. Минус - влево или вверх.");

        MenuGroup("Prices in league and vendor windows", "Цены в окнах лиг и торговцев");
        RowSwitch("leagueRitual", league.ShowRitualWindowPrices, "Ritual", "Ритуал");
        RowSwitch("leagueSanctum", league.ShowSanctumRewardPrices, "Sanctum rewards", "Награды Святилища",
            "Works with an English client only: the reward is read from its text.", "Работает только в английском клиенте: награда читается из её текста.");
        RowSwitch("leagueExpedition", league.ShowExpeditionVendorOverlay, "Expedition vendors", "Торговцы Экспедиции",
            "Works with an English client only: the vendor is told by the window title.", "Работает только в английском клиенте: торговец узнаётся по заголовку окна.");
        RowSwitch("leagueArtifacts", league.ShowArtifactChaosPrices, "Artifact costs in chaos", "Цена артефактов в хаосе",
            "At Expedition vendors the cost in artifacts is also shown in chaos.", "У торговцев Экспедиции стоимость в артефактах показывается и в хаосе.");
        RowSwitch("leagueMercenary", league.ShowMercenaryInventoryPrices, "Mercenary inventory", "Инвентарь наёмника");
        RowSwitch("leagueTrapped", league.ShowTrappedStashPrices, "Trapped stash", "Сундук с ловушкой");
        RowSwitch("leagueVillage", league.ShowVillageRewardWindowPrices, "Kingsmarch rewards", "Награды Кингсмарша");
        RowSwitch("leaguePurchase", league.ShowPurchaseWindowPrices, "Vendor shops", "Лавки торговцев");
        RowSwitch("leagueDisenchant", league.ShowVillageUniqueDisenchantValueWindow, "Disenchant values of uniques", "Ценность распыления уников",
            "A separate window with a table to sort: price, dust and dust per chaos.", "Отдельное окно с таблицей: цена, пыль и пыль за хаос.");
    }

    #endregion

    #region Look

    private void DrawLookPage()
    {
        var style = Settings.StyleSettings;

        RowChoice("menuLook", "Menu colours", "Цвета меню", [T("ExileApi theme", "Тема ExileApi"), T("Dark gold", "Тёмно-золотые")],
            style.MenuFromTheme.Value ? 0 : 1, i => style.MenuFromTheme.Value = i == 0,
            "ExileApi theme: the colours of your current ExileApi theme. Dark gold: the plugin's own look. The language is at the bottom left.",
            "Тема ExileApi - цвета текущей темы ExileApi. Тёмно-золотые - собственный вид плагина. Язык меняется внизу слева.");
        if (RussianWanted() && !FontHasCyrillic())
        {
            // always in English: this is the case when Russian letters cannot be drawn
            MenuWarning(CyrillicFontHint);
        }

        RowSwitch("tierOutline", style.OutlineAllPrices, "Outline on every price", "Обводка у всех цен",
            "Faint on cheap items, stronger as the price grows.", "Едва заметная у дешёвого, ярче с ростом цены.");
        RowSwitch("tierFrame", style.FrameExtraValuableItems, "Gold frame on extra valuable", "Золотая рамка у очень ценного",
            "Around the item and around its name on the ground.", "Вокруг предмета и вокруг его названия на земле.");
    }

    private void DrawLookDetails()
    {
        var style = Settings.StyleSettings;

        MenuGroup("Price text", "Цвет цены");
        RowColors("lookText", "By level", "По уровням",
        [
            (style.NormalTextColor, "ordinary", "обычное"),
            (style.SemiValuableTextColor, "notable", "заметное"),
            (style.ValuableTextColor, "valuable", "ценное"),
            (style.ExtraValuableTextColor, "extra valuable", "очень ценное"),
        ], "The levels are set on the Prices page.", "Уровни задаются в разделе «Цены».");

        MenuGroup("Extra valuable items", "Очень ценные предметы");
        RowColors("lookGold", "Gold", "Золото", [(style.GoldAccentColor, "frames and ornaments", "рамки и украшения")]);
        RowColors("lookPlate", "Plate under the price", "Плашка под ценой",
        [
            (style.PlateTopColor, "top", "верх"),
            (style.PlateBottomColor, "bottom", "низ"),
        ]);

        MenuGroup("Backgrounds", "Фоны");
        RowColors("lookStrip", "Price strip on an item", "Полоса цены на предмете", [(style.StripBackgroundColor, "background", "фон")]);
        RowColors("lookPanel", "Panels and plates", "Панели и плашки",
        [
            (style.PanelBackgroundColor, "background", "фон"),
            (style.PanelBorderColor, "frame", "рамка"),
        ]);

        MenuGroup("Trade window", "Окно обмена");
        RowColors("lookTrade", "Profit and loss", "Выгода и убыток",
        [
            (style.ProfitColor, "you get more", "вы получаете больше"),
            (style.LossColor, "you give more", "вы отдаёте больше"),
        ]);

        if (RowButton("resetColours", "All the colours above", "Все цвета выше", "Reset", "Сбросить",
                "Back to the colours of a fresh install.", "Вернуть цвета по умолчанию."))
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

        MenuRow("League", "Лига", "Prices are taken from poe.ninja for this league.", "Цены берутся с poe.ninja для этой лиги.", MenuItemWidth, () =>
        {
            CenterFrame(ImGui.GetCursorScreenPos());
            if (ComboBox("##league", data.League)) StartDataReload(data.EffectiveLeague, false);
        }, !data.UseCustomLeague);

        RowSwitch("syncLeague", data.SyncCurrentLeague, "Follow the character's league", "Лига текущего персонажа",
            "On every area change the league of the character is picked. Solo self-found uses the trade league of the same kind.",
            "При смене локации выбирается лига персонажа. Для SSF берётся торговая лига того же типа.");

        var status = PriceStatus();
        string[] reload = [T("Reload prices", "Обновить цены")];
        var failed = CollectedData == null && _updating == 0;
        FlowRow("Prices", "Цены", null, null, [TextWidth(status), MenuTheme.SegmentedWidth(reload)], [0, AddonGap], (at, _) =>
        {
            ImGui.GetWindowDrawList().AddText(at[0] + new Vector2(0, MathF.Round((MenuTheme.ControlHeight - ImGui.GetTextLineHeight()) / 2)),
                MenuTheme.U32(failed ? MenuTheme.FromColor(Settings.StyleSettings.LossColor) : MenuTheme.TextDim), status);
            ImGui.SetCursorScreenPos(at[1]);
            if (MenuTheme.Segmented("##reloadPrices", reload, -1) == 0) StartDataReload(data.EffectiveLeague, true);
        });

        RowSwitch("autoReload", data.AutoReload, "Reload automatically", "Обновлять автоматически", extra: data.AutoReload
            ? IntAddon("reloadPeriod", data.ReloadPeriod, "every", "каждые", "min", "мин.")
            : null);
    }

    private void DrawLeagueDetails()
    {
        var data = Settings.DataSourceSettings;

        RowSwitch("customLeague", data.UseCustomLeague, "League name typed by hand", "Своё название лиги",
            "For private leagues and events that are not in the list. Press Reload prices after editing the name.",
            "Для приватных лиг и событий, которых нет в списке. После изменения названия нажмите «Обновить цены».");
        if (data.UseCustomLeague)
        {
            MenuRow("League name", "Название лиги", null, null, MenuItemWidth, () =>
            {
                CenterFrame(ImGui.GetCursorScreenPos());
                var value = data.CustomLeagueName.Value ?? "";
                ImGui.SetNextItemWidth(MenuItemWidth);
                if (ImGui.InputText("##customLeagueName", ref value, 200)) data.CustomLeagueName.Value = value;
            });
        }

        MenuGroup("Russian game client", "Русский клиент игры");
        MenuNote(
            "poe.ninja knows only English item names. The names of a Russian client are translated with a dictionary made from the public trade lists of pathofexile.com.",
            "poe.ninja знает только английские названия предметов. Названия из русского клиента переводятся по словарю из открытых торговых списков pathofexile.com.");
        RowInfo("Game client", "Клиент игры", ClientUsesLocalNames
            ? T("Russian, names are translated", "русский, названия переводятся")
            : T("English, nothing to translate", "английский, перевод не нужен"));

        var size = NameDictionarySize;
        var source = NameDictionaryIsBuiltIn
            ? T("built into the plugin", "встроенный")
            : $"{T("downloaded", "загружен")} {NameDictionaryDate:dd.MM.yyyy}";
        var words = _menuRussian ? RussianPlural(size, "название", "названия", "названий") : size == 1 ? "name" : "names";
        var dictionary = $"{FormatCompact(size, 0)} {words}, {source}";
        string[] update = [NameDictionaryUpdating ? T("downloading...", "загружается...") : T("Update", "Обновить")];
        FlowRow("Dictionary", "Словарь",
            "Downloads four item lists from pathofexile.com and ru.pathofexile.com. Worth doing after a new league starts, when new items have no price in a Russian client.",
            "Скачивает четыре списка предметов с pathofexile.com и ru.pathofexile.com. Стоит сделать после старта новой лиги, если у новых предметов в русском клиенте нет цены.",
            [TextWidth(dictionary), MenuTheme.SegmentedWidth(update)], [0, AddonGap], (at, _) =>
            {
                ImGui.GetWindowDrawList().AddText(at[0] + new Vector2(0, MathF.Round((MenuTheme.ControlHeight - ImGui.GetTextLineHeight()) / 2)),
                    MenuTheme.U32(MenuTheme.TextSoft), dictionary);
                ImGui.SetCursorScreenPos(at[1]);
                ImGui.BeginDisabled(NameDictionaryUpdating);
                if (MenuTheme.Segmented("##updateNames", update, -1) == 0 && !NameDictionaryUpdating) StartNameDictionaryUpdate();
                ImGui.EndDisabled();
            });
        if (!NameDictionaryUpdating && NameDictionaryUpdateError != null)
        {
            MenuWarning($"{T("Update failed", "Не удалось обновить")}: {NameDictionaryUpdateError}");
        }
    }

    /// <summary>The Russian word for a count: 1 название, 2 названия, 5 названий.</summary>
    private static string RussianPlural(int count, string one, string few, string many)
    {
        var n = Math.Abs(count) % 100;
        if (n is >= 11 and <= 14) return many;
        return (n % 10) switch
        {
            1 => one,
            >= 2 and <= 4 => few,
            _ => many,
        };
    }

    #endregion

    #region Other

    private void DrawOtherPage()
    {
        var valuation = Settings.ValuationDisablingSettings;

        MenuNote(
            "A type that is not ticked gets no price anywhere. Plain bases (BaseType) are off at first: they would price every rare item as its base.",
            "Тип без галочки нигде не получает цену. Обычные базы (BaseType) сначала выключены: иначе каждый редкий предмет оценивался бы как его база.");
        var columns = Math.Clamp((int)(ImGui.GetContentRegionAvail().X / 210), 1, 4);
        if (ImGui.BeginTable("##valuationTypes", columns, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.NoSavedSettings))
        {
            foreach (var type in Enum.GetValues<ItemTypes>())
            {
                if (type == ItemTypes.None) continue;
                ImGui.TableNextColumn();
                var priced = !valuation.IsValuationDisabled(type);
                if (ImGui.Checkbox($"{ItemTypeName(type)}##valuation{type}", ref priced))
                {
                    valuation.SetValuationDisabled(type, !priced);
                }

                if (_menuRussian) ItemTip(type.ToString());
            }

            ImGui.EndTable();
        }
    }

    private void DrawOtherDetails()
    {
        var debug = Settings.DebugSettings;

        MenuGroup("Debugging", "Отладка");
        RowSwitch("debugLog", debug.EnableDebugLogging, "Debug log", "Отладочный журнал",
            "Writes debug messages to the log and shows item details in the price tooltip.",
            "Пишет отладочные сообщения в журнал и показывает подробности предмета в подсказке с ценой.");
        RowKey("debugInspect", debug.InspectHoverHotkey, "Key to inspect an item", "Клавиша осмотра предмета",
            "Opens a window with everything ExileApi reads from the item under the cursor.",
            "Открывает окно со всем, что ExileApi читает из предмета под курсором.");
        if (RowButton("debugReset", "Inspection window", "Окно осмотра", "Close", "Закрыть", enabled: _inspectedItem != null))
        {
            _inspectedItem = null;
        }
    }

    /// <summary>An item type as players call it.</summary>
    private string ItemTypeName(ItemTypes type) => type switch
    {
        ItemTypes.Currency => T("Currency", "Валюта"),
        ItemTypes.DivinationCard => T("Divination cards", "Гадальные карты"),
        ItemTypes.Essence => T("Essences", "Сущности"),
        ItemTypes.Fragment => T("Fragments", "Фрагменты"),
        ItemTypes.UniqueAccessory => T("Unique accessories", "Уники: бижутерия"),
        ItemTypes.UniqueArmour => T("Unique armour", "Уники: броня"),
        ItemTypes.UniqueFlask => T("Unique flasks", "Уники: флаконы"),
        ItemTypes.UniqueJewel => T("Unique jewels", "Уники: самоцветы"),
        ItemTypes.UniqueMap => T("Unique maps", "Уники: карты"),
        ItemTypes.UniqueWeapon => T("Unique weapons", "Уники: оружие"),
        ItemTypes.Map => T("Maps", "Карты"),
        ItemTypes.Resonator => T("Resonators", "Резонаторы"),
        ItemTypes.Fossil => T("Fossils", "Ископаемые"),
        ItemTypes.Scarab => T("Scarabs", "Скарабеи"),
        ItemTypes.Incubator => T("Incubators", "Инкубаторы"),
        ItemTypes.Oil => T("Oils", "Масла"),
        ItemTypes.Catalyst => T("Catalysts", "Катализаторы"),
        ItemTypes.DeliriumOrbs => T("Delirium orbs", "Сферы делириума"),
        ItemTypes.Vials => T("Vials", "Склянки"),
        ItemTypes.Invitation => T("Invitations", "Приглашения"),
        ItemTypes.Artifact => T("Artifacts", "Артефакты"),
        ItemTypes.SkillGem => T("Skill gems", "Камни умений"),
        ItemTypes.ClusterJewel => T("Cluster jewels", "Кластерные самоцветы"),
        ItemTypes.Tattoo => T("Tattoos", "Татуировки"),
        ItemTypes.Omen => T("Omens", "Знамения"),
        ItemTypes.Beast => T("Beasts", "Звери"),
        ItemTypes.KalguuranRune => T("Kalguuran runes", "Калгуурские руны"),
        ItemTypes.InscribedUltimatum => T("Inscribed Ultimatums", "Ультиматумы"),
        ItemTypes.AllflameEmber => T("Allflame embers", "Угли Всепламени"),
        ItemTypes.DjinnCoin => T("Djinn coins", "Монеты джиннов"),
        ItemTypes.Wombgift => T("Wombgifts", "Дары утробы"),
        ItemTypes.Astrolabe => T("Astrolabes", "Астролябии"),
        ItemTypes.BaseType => T("Plain bases (BaseType)", "Обычные базы (BaseType)"),
        ItemTypes.Ducat => T("Ducats", "Дукаты"),
        _ => type.ToString(),
    };

    #endregion
}
