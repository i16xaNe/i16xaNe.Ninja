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
/// The settings menu: sections on the left, the few settings that matter on top of each section with everything else
/// folded under "All settings of this section", and a live preview on the right. Every caption in English and Russian.
/// </summary>
public partial class Main
{
    private const float MenuItemWidth = 230f;
    private const float NavWidth = 184f;
    private const float PreviewWidth = 340f;
    private const float RowLabelWidth = 236f;
    private static readonly string[] VerticalLabelsEn = ["Top", "Bottom"];
    private static readonly string[] VerticalLabelsRu = ["Сверху", "Снизу"];
    private static readonly string[] EdgeLabelsEn = ["Outside the cell", "Inside the cell"];
    private static readonly string[] EdgeLabelsRu = ["Снаружи ячейки", "Внутри ячейки"];

    // the colours of the menu itself, from the look of the overlay
    private static readonly Color MenuTitleColor = new(230, 201, 131);
    private static readonly Color MenuMutedColor = new(143, 128, 98);
    private static readonly Color MenuFaintColor = new(111, 101, 82);
    private static readonly Color MenuRuleColor = new(46, 39, 28);
    private static readonly Color MenuChipColor = new(15, 13, 10);
    private static readonly Color MenuChipBorderColor = new(58, 46, 27);
    private static readonly Color MenuChipSelectedColor = new(42, 30, 12);
    private static readonly Color MenuNavColor = new(11, 10, 8);
    private static readonly Color MenuPreviewColor = new(18, 19, 16);

    private bool _menuRussian;
    private int _menuPage;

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
            "Language, colours and finishing touches.",
            "Язык, цвета и мелочи оформления.",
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
        var height = MathF.Max(available.Y - 2, 520);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        // a narrow window puts the preview under the settings instead of next to them
        var wide = available.X >= NavWidth + 470 + PreviewWidth + spacing * 2;
        var pageWidth = wide ? available.X - NavWidth - PreviewWidth - spacing * 2 : available.X - NavWidth - spacing;

        MenuChild("##ninjaNav", new Vector2(NavWidth, height), MenuNavColor, DrawMenuNav);
        ImGui.SameLine();
        MenuChild("##ninjaPage", new Vector2(pageWidth, height), null, () =>
        {
            DrawMenuPage(pages[_menuPage]);
            if (wide) return;
            ImGui.Spacing();
            ImGui.Separator();
            DrawMenuPreview();
        });

        if (!wide) return;
        ImGui.SameLine();
        MenuChild("##ninjaPreview", new Vector2(PreviewWidth, height), MenuPreviewColor, DrawMenuPreview);
    }

    /// <summary>A framed child window; always closed, and a failing page is reported instead of breaking the whole menu.</summary>
    private void MenuChild(string id, Vector2 size, Color? background, Action draw)
    {
        if (background is { } color) ImGui.PushStyleColor(ImGuiCol.ChildBg, ToU32(color));
        var visible = ImGui.BeginChild(id, size, ImGuiChildFlags.Border);
        if (background != null) ImGui.PopStyleColor();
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

    #region Frame

    private void DrawMenuNav()
    {
        var st = Settings.StyleSettings;
        var drawList = ImGui.GetWindowDrawList();

        ImGui.SetWindowFontScale(1.2f);
        MenuColoredText(MenuTitleColor, "i16xaNe.Ninja");
        ImGui.SetWindowFontScale(1f);
        MenuRule();

        var pages = MenuPages;
        const float rowHeight = 32f;
        for (var i = 0; i < pages.Length; i++)
        {
            var page = pages[i];
            var selected = i == _menuPage;
            var position = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;

            ImGui.PushStyleColor(ImGuiCol.Header, ToU32(new Color(26, 21, 14)));
            ImGui.PushStyleColor(ImGuiCol.HeaderHovered, ToU32(new Color(32, 26, 17)));
            ImGui.PushStyleColor(ImGuiCol.HeaderActive, ToU32(new Color(40, 31, 18)));
            if (ImGui.Selectable($"##nav_{page.Id}", selected, ImGuiSelectableFlags.None, new Vector2(width, rowHeight))) _menuPage = i;
            var hovered = ImGui.IsItemHovered();
            ImGui.PopStyleColor(3);

            if (selected) drawList.AddRectFilled(position, position + new Vector2(3, rowHeight), ToU32(st.GoldAccentColor));
            var dot = position + new Vector2(16, rowHeight / 2f);
            MenuDiamond(drawList, dot, 8, selected ? st.GoldAccentColor.Value : hovered ? st.PanelBorderColor.Value : MenuChipBorderColor);
            var text = T(page.English, page.Russian);
            var textHeight = ImGui.CalcTextSize(text).Y;
            var textColor = selected ? st.ValuableTextColor.Value : hovered ? st.SemiValuableTextColor.Value : st.NormalTextColor.Value;
            drawList.AddText(position + new Vector2(30, MathF.Round((rowHeight - textHeight) / 2f)), ToU32(textColor), text);
        }

        // where the prices stand, at the bottom
        var line = ImGui.GetTextLineHeightWithSpacing();
        var bottom = ImGui.GetWindowHeight() - ImGui.GetStyle().WindowPadding.Y - line * 2 - 4;
        if (ImGui.GetCursorPosY() < bottom) ImGui.SetCursorPosY(bottom);
        MenuRule();
        ImGui.PushTextWrapPos(0);
        MenuColoredText(MenuFaintColor, Settings.DataSourceSettings.EffectiveLeague ?? "");
        MenuColoredText(MenuFaintColor, PriceStatus());
        ImGui.PopTextWrapPos();
    }

    private string PriceStatus()
    {
        if (_updating != 0) return T("prices are loading...", "цены загружаются...");
        if (CollectedData == null) return T("no prices loaded", "цены не загружены");
        return _divineValue > 0
            ? $"{T("1 divine =", "1 бошечка =")} {FormatCompact(_divineValue, 1)} {T("chaos", "хаоса")}"
            : T("prices loaded", "цены загружены");
    }

    private void DrawMenuPage(MenuPage page)
    {
        ImGui.SetWindowFontScale(1.3f);
        MenuColoredText(MenuTitleColor, T(page.English, page.Russian));
        ImGui.SetWindowFontScale(1f);
        ImGui.PushTextWrapPos(0);
        MenuColoredText(MenuMutedColor, T(page.HintEnglish, page.HintRussian));
        ImGui.PopTextWrapPos();
        ImGui.Dummy(new Vector2(1, 8));

        page.Simple();
        if (page.Details == null) return;

        ImGui.Dummy(new Vector2(1, 10));
        ImGui.PushStyleColor(ImGuiCol.Text, ToU32(MenuTitleColor));
        var open = ImGui.CollapsingHeader($"{T("All settings of this section", "Все настройки раздела")}###details_{page.Id}");
        ImGui.PopStyleColor();
        if (!open) return;
        ImGui.Spacing();
        page.Details();
    }

    #endregion

    #region Widgets

    private string T(string english, string russian) => _menuRussian ? russian : english;

    private void MenuRule()
    {
        var position = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(position + new Vector2(0, 3), position + new Vector2(ImGui.GetContentRegionAvail().X, 3), ToU32(MenuRuleColor));
        ImGui.Dummy(new Vector2(1, 7));
    }

    private static void MenuDiamond(ImDrawListPtr drawList, Vector2 center, float size, Color color)
    {
        var r = size / 2f;
        drawList.AddQuadFilled(center with { Y = center.Y - r }, center with { X = center.X + r }, center with { Y = center.Y + r }, center with { X = center.X - r },
            ToU32(color));
    }

    private void PlayPreview(string path)
    {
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
        ImGui.PushStyleColor(ImGuiCol.Text, ToU32(MenuMutedColor));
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
        if (!ImGui.IsItemHovered()) return;
        if (!ImGui.BeginTooltip()) return;
        ImGui.PushTextWrapPos(380);
        ImGui.TextUnformatted(T(english, russian ?? english));
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private static void MenuColoredText(Color color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, ToU32(color));
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    private void MenuToggle(string id, ToggleNode node, string english, string russian, string helpEnglish = null, string helpRussian = null)
    {
        var value = node.Value;
        if (ImGui.Checkbox($"{T(english, russian)}##{id}", ref value)) node.Value = value;
        MenuHelp(helpEnglish, helpRussian);
    }

    /// <summary>A slider for a short range, a drag field (double click to type) for a long one.</summary>
    private void MenuInt(string id, RangeNode<int> node, string english, string russian, string helpEnglish = null, string helpRussian = null)
    {
        var value = node.Value;
        var label = $"{T(english, russian)}##{id}";
        ImGui.SetNextItemWidth(MenuItemWidth);
        var changed = node.Max - node.Min > 400
            ? ImGui.DragInt(label, ref value, Math.Max(1f, (node.Max - node.Min) / 2500f), node.Min, node.Max)
            : ImGui.SliderInt(label, ref value, node.Min, node.Max);
        if (changed) node.Value = Math.Clamp(value, node.Min, node.Max);
        MenuHelp(helpEnglish, helpRussian);
    }

    private void MenuFloat(string id, RangeNode<float> node, string english, string russian, string helpEnglish = null, string helpRussian = null)
    {
        var value = node.Value;
        var label = $"{T(english, russian)}##{id}";
        ImGui.SetNextItemWidth(MenuItemWidth);
        var changed = node.Max - node.Min > 400
            ? ImGui.DragFloat(label, ref value, Math.Max(1f, (node.Max - node.Min) / 2500f), node.Min, node.Max, "%.0f")
            : ImGui.SliderFloat(label, ref value, node.Min, node.Max, "%.2f");
        if (changed) node.Value = Math.Clamp(value, node.Min, node.Max);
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

    private bool MenuCombo(string id, ListNode node, string english, string russian, Func<string, string> display = null) =>
        ComboBox($"{T(english, russian)}##{id}", node, display);

    private void MenuText(string id, TextNode node, string english, string russian)
    {
        var value = node.Value ?? "";
        ImGui.SetNextItemWidth(MenuItemWidth);
        if (ImGui.InputText($"{T(english, russian)}##{id}", ref value, 200)) node.Value = value;
    }

    #endregion

    #region Rows

    /// <summary>The caption of a row; the control goes to its right, at the same place in every row.</summary>
    private void RowLabel(string english, string russian)
    {
        var text = T(english, russian);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(text);
        // a caption longer than the column pushes its control right instead of running under it
        ImGui.SameLine(MathF.Max(RowLabelWidth, ImGui.CalcTextSize(text).X + ImGui.GetStyle().WindowPadding.X + 12));
    }

    private void RowEnd() => MenuRule();

    /// <param name="extra">More controls on the same row, after the switch: the number the switch is about</param>
    private void RowSwitch(string id, ToggleNode node, string english, string russian, string helpEnglish = null, string helpRussian = null, Action extra = null)
    {
        RowLabel(english, russian);
        var value = node.Value;
        if (Switch(id, ref value)) node.Value = value;
        if (extra != null) RowExtra(extra);
        MenuHelp(helpEnglish, helpRussian);
        RowEnd();
    }

    /// <summary>Controls that follow on the same row, or on the next one under the controls when the row is full.</summary>
    private static void RowExtra(Action extra, float width = 170)
    {
        ImGui.SameLine(0, 10);
        if (ImGui.GetContentRegionAvail().X < width)
        {
            ImGui.NewLine();
            ImGui.SetCursorPosX(RowLabelWidth);
        }

        extra();
    }

    /// <summary>A number of chaos typed by the player: drag it, or double click to type.</summary>
    private void ChaosInput(string id, RangeNode<int> node) => IntInput(id, node, "chaos and more", "хаоса и дороже");

    /// <summary>A whole number in a row, with what it counts after it.</summary>
    private void IntInput(string id, RangeNode<int> node, string suffixEnglish, string suffixRussian)
    {
        var value = node.Value;
        ImGui.SetNextItemWidth(84);
        if (ImGui.InputInt($"##{id}", ref value, 0, 0)) node.Value = Math.Clamp(value, node.Min, node.Max);
        InputHint();
        ImGui.SameLine();
        ImGui.TextDisabled(T(suffixEnglish, suffixRussian));
    }

    /// <summary>A fractional number in a row, with what it counts after it.</summary>
    private void FloatInput(string id, RangeNode<float> node, float speed, string format, string suffixEnglish, string suffixRussian)
    {
        var value = node.Value;
        ImGui.SetNextItemWidth(84);
        if (ImGui.InputFloat($"##{id}", ref value, 0, 0, format)) node.Value = Math.Clamp(value, node.Min, node.Max);
        InputHint();
        ImGui.SameLine();
        ImGui.TextDisabled(T(suffixEnglish, suffixRussian));
    }

    private void InputHint()
    {
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(T("Click and type a number", "Щёлкните и введите число"));
    }

    /// <summary>An on/off switch: a golden track with the knob on the right when on.</summary>
    private bool Switch(string id, ref bool value)
    {
        var st = Settings.StyleSettings;
        var height = ImGui.GetFrameHeight();
        var size = new Vector2(MathF.Round(height * 1.85f), height);
        var position = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##switch_{id}", size);
        if (clicked) value = !value;
        var hovered = ImGui.IsItemHovered();

        var drawList = ImGui.GetWindowDrawList();
        var radius = size.Y / 2f;
        var track = value ? st.GoldAccentColor.Value : new Color(42, 36, 27);
        var edge = value ? MenuTitleColor : hovered ? st.PanelBorderColor.Value : new Color(58, 51, 40);
        drawList.AddRectFilled(position, position + size, ToU32(track), radius);
        drawList.AddRect(position, position + size, ToU32(edge), radius);
        var knob = new Vector2(value ? position.X + size.X - radius : position.X + radius, position.Y + radius);
        drawList.AddCircleFilled(knob, radius - 3, ToU32(value ? new Color(26, 18, 6) : MenuFaintColor), 20);
        return clicked;
    }

    /// <summary>One answer of a choice: a flat button, golden when chosen.</summary>
    private bool Chip(string id, string label, bool selected)
    {
        var st = Settings.StyleSettings;
        ImGui.PushStyleColor(ImGuiCol.Button, ToU32(selected ? MenuChipSelectedColor : MenuChipColor));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ToU32(selected ? new Color(52, 38, 16) : new Color(30, 25, 18)));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ToU32(new Color(60, 44, 18)));
        ImGui.PushStyleColor(ImGuiCol.Text, ToU32(selected ? st.ValuableTextColor.Value : st.NormalTextColor.Value));
        ImGui.PushStyleColor(ImGuiCol.Border, ToU32(selected ? st.GoldAccentColor.Value : MenuChipBorderColor));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 0f);
        var clicked = ImGui.Button($"{label}##{id}");
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(5);
        return clicked;
    }

    /// <summary>A row of answers to pick one from; they wrap under each other when the page is narrow.</summary>
    /// <param name="extra">More controls after the answers: the number of a custom answer</param>
    private void RowChoice(string id, string english, string russian, IReadOnlyList<string> options, int selected, Action<int> pick,
        string helpEnglish = null, string helpRussian = null, Action extra = null)
    {
        RowLabel(english, russian);
        var padding = ImGui.GetStyle().FramePadding.X * 2 + 2;
        for (var i = 0; i < options.Count; i++)
        {
            if (i > 0)
            {
                ImGui.SameLine(0, 4);
                if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(options[i]).X + padding)
                {
                    ImGui.NewLine();
                    ImGui.SetCursorPosX(RowLabelWidth);
                }
            }

            if (Chip($"{id}_{i}", options[i], i == selected) && i != selected) pick(i);
        }

        if (extra != null) RowExtra(extra);
        MenuHelp(helpEnglish, helpRussian);
        RowEnd();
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
            helpEnglish, helpRussian,
            choice.IsCustom ? () => ChaosInput($"{id}_chaos", choice.Chaos) : null);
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
            helpEnglish, helpRussian,
            custom
                ? () =>
                {
                    var value = node.Value;
                    ImGui.SetNextItemWidth(130);
                    if (ImGui.SliderFloat($"##{id}_custom", ref value, node.Min, node.Max, "%.2f")) node.Value = Math.Clamp(value, node.Min, node.Max);
                }
                : null);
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
            ? () => FloatInput("divineSwitch", style.DivineSwitchThreshold, 0.05f, "%.2f", "divine and more", "бошечки и дороже")
            : null);
        RowSwitch("overlayMinOnly", overlay.ShowAboveMinValueOnly, "Hide cheap items", "Скрывать дешёвое", extra: overlay.ShowAboveMinValueOnly
            ? () => FloatInput("overlayMin", overlay.MinValueForDisplay, 0.1f, "%.1f", "chaos and cheaper", "хаоса и дешевле")
            : null);
        DrawValueLevels();
    }

    /// <summary>
    /// The three value levels: one scale for the colour of a price, the ground, the glow, the alerts and the sound.
    /// They always stay in order: raising one pushes the next up.
    /// </summary>
    private void DrawValueLevels()
    {
        var v = Settings.VisualPriceSettings;
        var st = Settings.StyleSettings;
        var levels = new[]
        {
            (Node: v.SemiValuableColorThreshold, Name: T("Notable from", "Заметное от"), Color: st.SemiValuableTextColor.Value),
            (Node: v.ValuableColorThreshold, Name: T("Valuable from", "Ценное от"), Color: st.ValuableTextColor.Value),
            (Node: v.ExtraValuableColorThreshold, Name: T("Extra valuable from", "Очень ценное от"), Color: st.ExtraValuableTextColor.Value),
        };

        RowLabel("Price colour", "Цвет цены");
        for (var i = 0; i < levels.Length; i++)
        {
            if (i > 0) ImGui.SetCursorPosX(RowLabelWidth);
            ImGui.AlignTextToFramePadding();
            MenuColoredText(levels[i].Color, levels[i].Name);
            ImGui.SameLine(RowLabelWidth + 140);
            var value = levels[i].Node.Value;
            ImGui.SetNextItemWidth(90);
            if (ImGui.InputInt($"##valueLevel{i}", ref value, 0, 0)) levels[i].Node.Value = Math.Clamp(value, 0, 100000);
            // the order is put right once the number is typed in, not at every key: typing 500 passes through 5
            if (ImGui.IsItemDeactivatedAfterEdit()) SetValueLevel(i, levels[i].Node.Value);
            ImGui.SameLine();
            ImGui.TextDisabled(T("chaos", "хаоса"));
            if (i == 0)
            {
                MenuHelp(
                    "The colour of a price and the golden frame of extra valuable items; the extra valuable level also picks the second drop sound. The ground, the glow, the alerts and the sound have their own choice on their pages.",
                    "Цвет цены и золотая рамка у очень ценного; уровень «очень ценное» также выбирает второй звук дропа. Земля, свечение, уведомления и звук настраиваются на своих страницах.");
            }
        }

        ImGui.SetCursorPosX(RowLabelWidth);
        var defaults = new VisualPriceSettings();
        if (ImGui.SmallButton($"{T("Back to", "Вернуть")} {defaults.SemiValuableColorThreshold.Value} / {defaults.ValuableColorThreshold.Value} / {defaults.ExtraValuableColorThreshold.Value}##valueLevelsReset"))
        {
            v.SemiValuableColorThreshold.Value = defaults.SemiValuableColorThreshold.Value;
            v.ValuableColorThreshold.Value = defaults.ValuableColorThreshold.Value;
            v.ExtraValuableColorThreshold.Value = defaults.ExtraValuableColorThreshold.Value;
        }

        RowEnd();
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
        var style = Settings.StyleSettings;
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
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(typeName);

            ImGui.TableNextColumn();
            var enabled = layout.Enabled;
            if (ImGui.Checkbox($"##stashEnabled{typeName}", ref enabled))
            {
                layout.Enabled = enabled;
                stash.StashTabPriceOverlayPerType[typeName] = layout;
            }

            ImGui.TableNextColumn();
            var vertical = (int)layout.Vertical;
            ImGui.SetNextItemWidth(110);
            if (ImGui.Combo($"##stashVertical{typeName}", ref vertical, verticalLabels, verticalLabels.Length))
            {
                layout.Vertical = (PriceOverlayVertical)vertical;
                stash.StashTabPriceOverlayPerType[typeName] = layout;
            }

            ImGui.TableNextColumn();
            var edge = (int)layout.Edge;
            ImGui.SetNextItemWidth(170);
            if (ImGui.Combo($"##stashEdge{typeName}", ref edge, edgeLabels, edgeLabels.Length))
            {
                layout.Edge = (PriceOverlayEdge)edge;
                stash.StashTabPriceOverlayPerType[typeName] = layout;
            }
        }

        ImGui.EndTable();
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

        RowLabel("On the screen", "На экране");
        if (ImGui.Button($"{T("Show an example for 8 seconds", "Показать пример на 8 секунд")}##alertsPreview")) StartAlertPreview();
        RowEnd();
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

        RowLabel("Valuable drop", "Ценный дроп");
        ComboBox("##soundValuable", sound.ValuableSound, SoundDisplayName);
        ImGui.SameLine();
        ListenButton("valuable", sound.ValuableSound.Value);
        RowEnd();

        RowLabel("Extra valuable drop", "Очень ценный дроп");
        ComboBox("##soundExtra", sound.ExtraValuableSound, SoundDisplayName);
        ImGui.SameLine();
        ListenButton("extra", sound.ExtraValuableSound.Value);
        MenuHelp(
            $"From {FormatCompact(LevelFloor(3), 0)} chaos, the extra valuable level on the Prices page.",
            $"От {FormatCompact(LevelFloor(3), 0)} хаоса - уровень «очень ценное» в разделе «Цены».");
        RowEnd();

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
                if (inUse) MenuColoredText(Settings.StyleSettings.ValuableTextColor, SoundDisplayName(name));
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

        RowLabel("Moved panels", "Сдвинутые панели");
        ImGui.BeginDisabled(style.PanelOffsets.Count == 0);
        if (ImGui.Button($"{T("Put all panels back", "Вернуть все на место")}##resetPanels")) style.PanelOffsets.Clear();
        ImGui.EndDisabled();
        RowEnd();
    }

    private void DrawPanelsDetails()
    {
        var stash = Settings.StashValueSettings;
        var inventory = Settings.InventoryValueSettings;
        var hover = Settings.HoveredItemSettings;
        var trade = Settings.TradeWindowSettings;
        var league = Settings.LeagueSpecificSettings;

        MenuSection("Tab value panel", "Панель ценности вкладки");
        MenuInt("stashX", stash.PositionX, "Position X", "Позиция X", "Drag left or right, double click to type a number.", "Тяните влево-вправо, двойной щелчок - ввести число.");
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

        string[] languages = [StyleSettings.LanguageAuto, StyleSettings.LanguageRussian, StyleSettings.LanguageEnglish];
        RowChoice("language", "Language", "Язык", [T("Auto", "Авто"), "Русский", "English"],
            Array.IndexOf(languages, style.Language.Value), i => style.Language.Value = languages[i],
            "Of the menu and the captions. Auto picks Russian when Windows or the game client is in Russian and the ExileApi font has Cyrillic letters.",
            "Меню и подписей. «Авто» включает русский, если Windows или клиент игры на русском и в шрифте ExileApi есть кириллица.");
        if (RussianWanted() && !FontHasCyrillic())
        {
            // always in English: this is the case when Russian letters cannot be drawn
            MenuColoredText(style.LossColor,
                "The ExileApi font has no Cyrillic letters, so Russian text would be shown as ????. To fix: ExileApi settings > Core > Fonts > glyph range > Cyrillic, then Apply.");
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

        RowLabel("League", "Лига");
        ImGui.BeginDisabled(data.UseCustomLeague);
        if (ComboBox("##league", data.League)) StartDataReload(data.EffectiveLeague, false);
        ImGui.EndDisabled();
        RowEnd();

        RowSwitch("syncLeague", data.SyncCurrentLeague, "Follow the league of the character", "Брать лигу текущего персонажа");

        RowLabel("Prices", "Цены");
        if (ImGui.Button($"{T("Reload prices", "Обновить цены")}##reloadPrices")) StartDataReload(data.EffectiveLeague, true);
        ImGui.SameLine();
        if (CollectedData == null && _updating == 0) MenuColoredText(Settings.StyleSettings.LossColor, PriceStatus());
        else ImGui.TextDisabled(PriceStatus());
        RowEnd();

        RowSwitch("autoReload", data.AutoReload, "Reload automatically", "Обновлять автоматически", extra: data.AutoReload
            ? () => IntInput("reloadPeriod", data.ReloadPeriod, "minutes apart", "минут между обновлениями")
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
                    valuation.UserTouchedValuationDisabledByItemType[type.ToString()] = !priced;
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
