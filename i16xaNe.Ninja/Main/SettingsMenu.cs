using ExileCore.Shared.Enums;
using ExileCore.Shared.Helpers;
using ExileCore.Shared.Nodes;
using ImGuiNET;
using i16xaNe.Ninja.Enums;
using i16xaNe.Ninja.Settings;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Color = SharpDX.Color;

namespace i16xaNe.Ninja;

/// <summary>
/// The settings menu of the plugin: tabs instead of one long list of collapsed sections, every caption in English and Russian.
/// </summary>
public partial class Main
{
    private const float MenuItemWidth = 230f;
    private static readonly string[] VerticalLabelsEn = ["Top", "Bottom"];
    private static readonly string[] VerticalLabelsRu = ["Сверху", "Снизу"];
    private static readonly string[] EdgeLabelsEn = ["Outside the cell", "Inside the cell"];
    private static readonly string[] EdgeLabelsRu = ["Снаружи ячейки", "Внутри ячейки"];

    private bool _menuRussian;

    public override void DrawSettings()
    {
        _menuRussian = UseRussianCaptions();
        if (!ImGui.BeginTabBar("##ninjaPriceSettings")) return;

        MenuTab("general", "General", "Общее", DrawGeneralTab);
        MenuTab("prices", "Item prices", "Цены на предметах", DrawItemPricesTab);
        MenuTab("stash", "Stash", "Стеш", DrawStashTab);
        MenuTab("inventory", "Inventory", "Инвентарь", DrawInventoryTab);
        MenuTab("ground", "Ground", "На земле", DrawGroundTab);
        MenuTab("windows", "Windows", "Окна", DrawWindowsTab);
        MenuTab("look", "Look", "Внешний вид", DrawLookTab);
        MenuTab("sound", "Sound", "Звук", DrawSoundTab);
        MenuTab("advanced", "Advanced", "Прочее", DrawAdvancedTab);

        ImGui.EndTabBar();
    }

    #region Widgets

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

    private string T(string english, string russian) => _menuRussian ? russian : english;

    private void MenuTab(string id, string english, string russian, Action draw)
    {
        // the part after ### is the identity of the tab, so it stays selected when the language changes
        if (!ImGui.BeginTabItem($"{T(english, russian)}###{id}")) return;
        ImGui.Spacing();
        draw();
        ImGui.EndTabItem();
    }

    private void MenuSection(string english, string russian)
    {
        ImGui.Spacing();
        ImGui.SeparatorText(T(english, russian));
    }

    private void MenuNote(string english, string russian)
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 620);
        ImGui.TextDisabled(T(english, russian));
        ImGui.PopTextWrapPos();
    }

    private void MenuHelp(string english, string russian)
    {
        if (english == null) return;
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (!ImGui.IsItemHovered()) return;
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(380);
        ImGui.TextUnformatted(T(english, russian ?? english));
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private void MenuColoredText(Color color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color.ToImgui());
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
    private bool MenuCombo(string id, ListNode node, string english, string russian, Func<string, string> display = null)
    {
        var current = node.Value ?? "";
        var changed = false;
        ImGui.SetNextItemWidth(MenuItemWidth);
        if (!ImGui.BeginCombo($"{T(english, russian)}##{id}", display?.Invoke(current) ?? current)) return false;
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

    #region Tabs

    private void DrawGeneralTab()
    {
        var data = Settings.DataSourceSettings;
        var style = Settings.StyleSettings;

        MenuSection("Language", "Язык");
        MenuCombo("language", style.Language, "Menu and captions", "Меню и подписи", value => value switch
        {
            StyleSettings.LanguageRussian => "Russian / Русский",
            StyleSettings.LanguageAuto => T("Auto", "Авто"),
            _ => value,
        });
        MenuHelp(
            "Auto picks Russian when Windows or the game client is in Russian and the ExileApi font has Cyrillic letters.",
            "Авто включает русский, если Windows или клиент игры на русском и в шрифте ExileApi есть кириллица.");
        var russianWanted = style.Language.Value == StyleSettings.LanguageRussian ||
                            style.Language.Value == StyleSettings.LanguageAuto &&
                            (System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" || ClientUsesLocalNames);
        if (russianWanted && !FontHasCyrillic())
        {
            // always in English: this is the case when Russian letters cannot be drawn
            MenuNote(
                "The ExileApi font has no Cyrillic letters, so Russian text would be shown as ????. To fix: ExileApi settings > Core > Fonts > glyph range > Cyrillic, then Apply.",
                "The ExileApi font has no Cyrillic letters, so Russian text would be shown as ????. To fix: ExileApi settings > Core > Fonts > glyph range > Cyrillic, then Apply.");
        }

        MenuSection("Price data from poe.ninja", "Данные о ценах с poe.ninja");
        ImGui.BeginDisabled(data.UseCustomLeague);
        if (MenuCombo("league", data.League, "League", "Лига"))
        {
            StartDataReload(data.EffectiveLeague, false);
        }

        ImGui.EndDisabled();
        MenuToggle("syncLeague", data.SyncCurrentLeague, "Follow the league of the character", "Брать лигу текущего персонажа");
        MenuToggle("customLeague", data.UseCustomLeague, "Use a league name typed by hand", "Задать название лиги вручную",
            "For private leagues and events that are not in the list. Press Reload prices after editing the name.",
            "Для приватных лиг и событий, которых нет в списке. После изменения названия нажмите «Обновить цены».");
        if (data.UseCustomLeague)
        {
            MenuText("customLeagueName", data.CustomLeagueName, "League name", "Название лиги");
        }

        if (ImGui.Button($"{T("Reload prices", "Обновить цены")}##reloadPrices"))
        {
            StartDataReload(data.EffectiveLeague, true);
        }

        ImGui.SameLine();
        if (_updating != 0)
        {
            ImGui.TextDisabled(T("loading...", "загружаются..."));
        }
        else if (CollectedData == null)
        {
            MenuColoredText(style.LossColor, T("no price data loaded", "цены не загружены"));
        }
        else
        {
            ImGui.TextDisabled(_divineValue > 0
                ? $"{T("loaded, 1 divine =", "загружены, 1 бошечка =")} {FormatCompact(_divineValue, 1)} {T("chaos", "хаоса")}"
                : T("loaded", "загружены"));
        }

        MenuToggle("autoReload", data.AutoReload, "Reload prices automatically", "Обновлять цены автоматически");
        if (data.AutoReload)
        {
            MenuInt("reloadPeriod", data.ReloadPeriod, "Every, minutes", "Каждые, минут");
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
            MenuColoredText(style.LossColor, $"{T("Update failed", "Не удалось обновить")}: {NameDictionaryUpdateError}");
        }

        MenuSection("Numbers", "Числа");
        MenuCombo("currencyMark", style.CurrencyMark, "Currency mark on items", "Обозначение валюты на предметах", value => value switch
        {
            StyleSettings.MarkLetter => T("Letter: 3.4D, 620C", "Буква: 3.4D, 620C"),
            StyleSettings.MarkSymbol => T("Currency icon", "Иконка валюты"),
            StyleSettings.MarkBoth => T("Icon and letter", "Иконка и буква"),
            _ => value,
        });
        MenuHelp(
            "For prices on items and on the ground. D is a price in divines, C is a price in chaos. Panels and the tooltip always show the icons. The Divine Orb and Chaos Orb icons are downloaded once from the image server of the game; until then a diamond and a disc are drawn.",
            "Для цен на предметах и на земле. D — цена в бошечках, C — цена в хаосе. В панелях и подсказке всегда иконки. Иконки бошечки и хаоса один раз скачиваются с сервера картинок игры; пока их нет, рисуются ромб и кружок.");
        MenuToggle("showInDivines", style.ShowExpensiveInDivines, "Show expensive prices in divines", "Дорогое показывать в бошечках");
        if (style.ShowExpensiveInDivines)
        {
            MenuFloat("divineSwitch", style.DivineSwitchThreshold, "Starting from, divines", "Начиная с, бошечек");
        }

        MenuInt("digits", Settings.VisualPriceSettings.SignificantDigits, "Decimal places for small prices", "Знаков после запятой у малых цен");
        MenuInt("updatePeriod", data.ItemUpdatePeriodMs, "Refresh item prices every, ms", "Пересчитывать цены предметов каждые, мс",
            "How often the stash and the inventory are read again. Lower is snappier, higher is lighter on the CPU.",
            "Как часто заново читаются стеш и инвентарь. Меньше — отзывчивее, больше — легче для процессора.");
    }

    private void DrawItemPricesTab()
    {
        var overlay = Settings.PriceOverlaySettings;
        var visual = Settings.VisualPriceSettings;
        var style = Settings.StyleSettings;

        MenuNote(
            "The price strip on items in the stash, the inventory and in league and vendor windows.",
            "Полоса с ценой на предметах в стеше, инвентаре и в окнах лигмеханик и торговцев.");
        MenuToggle("overlayShow", overlay.Show, "Show prices on items", "Показывать цены на предметах");
        MenuToggle("overlayHover", overlay.DoNotDrawWhileAnItemIsHovered, "Hide them while an item is hovered", "Скрывать, пока курсор наведён на предмет");
        MenuInt("overlayHeight", overlay.BoxHeight, "Strip height, px", "Высота полосы, пикс.",
            "The strip is never thinner than a line of text.", "Полоса не бывает тоньше строки текста.");
        MenuToggle("overlayMinOnly", overlay.ShowAboveMinValueOnly, "Hide cheap items", "Не показывать дешёвое");
        if (overlay.ShowAboveMinValueOnly)
        {
            MenuFloat("overlayMin", overlay.MinValueForDisplay, "Cheaper than, chaos", "Дешевле, хаос");
        }

        MenuToggle("overlayUnit", overlay.ShowUnitValue, "Show the price of one item instead of the whole stack", "Показывать цену за штуку, а не за стопку");
        if (overlay.ShowUnitValue)
        {
            MenuFloat("overlayUnitHint", overlay.UnitValueHintThreshold, "Red text below, chaos per item", "Красный текст ниже, хаос за штуку");
        }

        MenuSection("Value tiers", "Пороги ценности");
        MenuNote(
            "Chaos value from which a price changes its look. The colours themselves are on the Look tab.",
            "Цена в хаосе, с которой меняется вид цены. Сами цвета — на вкладке «Внешний вид».");
        MenuColoredText(style.NormalTextColor, T("Below the first tier: 12C", "Ниже первого порога: 12C"));
        MenuInt("tierSemi", visual.SemiValuableColorThreshold, "Notable from", "Заметное от");
        ImGui.SameLine();
        MenuColoredText(style.SemiValuableTextColor, "38C");
        MenuInt("tierValuable", visual.ValuableColorThreshold, "Valuable from", "Ценное от");
        ImGui.SameLine();
        MenuColoredText(style.ValuableTextColor, "144C");
        MenuInt("tierExtra", visual.ExtraValuableColorThreshold, "Extra valuable from", "Очень ценное от");
        ImGui.SameLine();
        MenuColoredText(style.ExtraValuableTextColor, "3.4D");
        MenuToggle("tierFrame", style.FrameExtraValuableItems, "Golden frame around extra valuable items", "Золотая рамка вокруг очень ценного",
            "Also frames the ground label of such an item.", "Рамка рисуется и вокруг лейбла такого предмета на земле.");
        MenuToggle("tierOutline", style.OutlineAllPrices, "Thin outline for every price", "Тонкая обводка у всех цен",
            "Faint for cheap items, stronger as the price grows. Most visible on strips above the cell (currency, fossil, Blight tabs).",
            "Едва заметная у дешёвого, ярче с ростом цены. Лучше всего видна у полос над ячейкой (вкладки валюты, ископаемых, Blight).");
    }

    private void DrawStashTab()
    {
        var stash = Settings.StashValueSettings;

        MenuSection("Tab value panel", "Панель ценности вкладки");
        MenuToggle("stashShow", stash.Show, "Show the value of the open stash tab", "Показывать ценность открытой вкладки");
        MenuInt("stashX", stash.PositionX, "Position X", "Позиция X", "Drag left or right, double click to type a number.", "Тяните влево-вправо, двойной щелчок — ввести число.");
        MenuInt("stashY", stash.PositionY, "Position Y", "Позиция Y");
        MenuInt("stashTop", stash.TopValuedItemCount, "Most valuable items listed", "Сколько самых ценных предметов показывать");
        MenuToggle("stashBackground", stash.EnableBackground, "Panel background", "Фон панели");
        MenuToggle("stashChat", stash.IgnoreChatPanel, "Keep the panel while the chat is open", "Не скрывать панель при открытом чате");

        MenuSection("Where the price sits on an item", "Где цена стоит на предмете");
        MenuNote(
            "Set per stash tab type. Tabs with fixed slots (currency, fragments) read better with the price above the cell.",
            "Настраивается для каждого типа вкладки. Во вкладках с фиксированными ячейками (валюта, фрагменты) цена лучше читается над ячейкой.");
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

    private void DrawInventoryTab()
    {
        var inventory = Settings.InventoryValueSettings;

        MenuToggle("inventoryShow", inventory.Show, "Price the inventory", "Оценивать инвентарь",
            "Turns both the prices on inventory items and the inventory total on or off.",
            "Включает и выключает и цены на предметах инвентаря, и его общую сумму.");
        ImGui.BeginDisabled(!inventory.Show);
        MenuToggle("inventoryItems", inventory.ShowItemPrices, "Prices on inventory items", "Цены на предметах инвентаря");

        MenuSection("Inventory total", "Сумма инвентаря");
        MenuToggle("inventoryDock", inventory.DockTotalToInventory, "Dock the total above the inventory grid", "Прикрепить сумму над сеткой инвентаря",
            "Turn off to place it by hand with the two fields below.", "Выключите, чтобы поставить её вручную полями ниже.");
        ImGui.BeginDisabled(inventory.DockTotalToInventory);
        MenuInt("inventoryX", inventory.PositionX, "Position X", "Позиция X");
        MenuInt("inventoryY", inventory.PositionY, "Position Y", "Позиция Y");
        ImGui.EndDisabled();
        ImGui.EndDisabled();
    }

    private void DrawGroundTab()
    {
        var ground = Settings.GroundItemSettings;
        var unique = Settings.UniqueIdentificationSettings;

        MenuSection("Prices next to ground labels", "Цены рядом с лейблами на земле");
        MenuToggle("groundShow", ground.PriceItemsOnGround, "Show prices of items on the ground", "Показывать цены предметов на земле");
        MenuToggle("groundUniques", ground.OnlyPriceUniquesOnGround, "Unique items only", "Только уникальные предметы");
        MenuToggle("groundThresholdOn", ground.OnlyPriceItemsAboveThreshold, "Hide cheap items", "Не показывать дешёвое");
        if (ground.OnlyPriceItemsAboveThreshold)
        {
            MenuInt("groundThreshold", ground.ValueThreshold, "Cheaper than, chaos", "Дешевле, хаос",
                "An unidentified unique is judged by the most expensive item it can be.",
                "Неопознанный уник оценивается по самому дорогому из возможных вариантов.");
        }

        MenuFloat("groundScale", ground.GroundPriceTextScale, "Text scale", "Размер текста",
            "The text never grows taller than the label.", "Текст не становится выше самого лейбла.");
        MenuToggle("groundHeist", ground.PriceHeistRewards, "Price Heist reward displays", "Оценивать награды на витринах Кражи");

        MenuSection("The most valuable drop", "Самый ценный дроп");
        MenuToggle("groundBest", ground.HighlightBestDrop, "Highlight the most valuable item on the ground", "Подсвечивать самый дорогой предмет на земле",
            "A pulsing golden glow around its label and a marker above it.", "Пульсирующее золотое свечение вокруг лейбла и метка над ним.");
        if (ground.HighlightBestDrop)
        {
            MenuInt("groundBestMin", ground.HighlightMinValue, "Worth at least, chaos", "Не дешевле, хаос");
        }

        var alerts = Settings.DropAlertSettings;
        MenuSection("Drop alerts", "Уведомления о дропе");
        MenuToggle("alertsOn", alerts.Enabled, "Banner at the top of the screen for a valuable drop", "Баннер вверху экрана о ценном дропе",
            "Stays until the item is picked up. An arrow shows where it lies. When you walk away from it the banner dims and waits.",
            "Висит, пока предмет не подобран. Стрелка показывает, где он лежит. Если отойти далеко, баннер тускнеет и ждёт.");
        if (alerts.Enabled)
        {
            MenuCombo("alertsStyle", alerts.Style, "Style", "Стиль", value => value switch
            {
                DropAlertSettings.StyleBanner => T("Banner: a framed line", "Баннер: строка в рамке"),
                DropAlertSettings.StyleCard => T("Card: name above a large price", "Карточка: название над крупной ценой"),
                DropAlertSettings.StyleCompact => T("Compact: a slim pill", "Компактный: узкая плашка"),
                DropAlertSettings.StyleMinimal => T("Minimal: text without a plate", "Минимальный: текст без подложки"),
                _ => value,
            });
            ImGui.SameLine();
            if (ImGui.Button($"{T("Show an example", "Показать пример")}##alertsPreview")) StartAlertPreview();
            MenuHelp(
                "Shows four sample banners for 8 seconds: an expensive drop, an unidentified unique with a range, a Divine Orb stack and a cheap stack out of range.",
                "На 8 секунд показывает четыре образца: дорогой дроп, неопознанный уник с диапазоном, стопку бошечек и дешёвую стопку вне видимости.");
            MenuFloat("alertsScale", alerts.Scale, "Size", "Размер",
                "1 is the usual size: smaller below, larger above. Text, icons, the arrow and the spacing grow together. Press Show an example to see it.",
                "1 — обычный размер: меньше — мельче, больше — крупнее. Текст, иконки, стрелка и отступы меняются вместе. Нажмите «Показать пример», чтобы увидеть.");
            ImGui.SameLine();
            if (ImGui.SmallButton($"1x##alertsScaleReset")) alerts.Scale.Value = 1f;
            MenuInt("alertsMin", alerts.MinValue, "Worth at least, chaos", "Не дешевле, хаос");
            MenuInt("alertsMax", alerts.MaxShown, "Banners at most", "Баннеров не больше");
            MenuInt("alertsY", alerts.OffsetY, "Distance from the top, px", "Отступ сверху, пикс.");
            alerts.ClearHotkey.DrawPickerButton($"{T("Key to clear the banners", "Клавиша очистки баннеров")}##alertsKey");
            ImGui.SameLine();
            if (ImGui.Button($"{T("Clear now", "Очистить сейчас")}##alertsClear")) ClearDropAlerts();
            MenuNote("Banners are also cleared when you change area.", "Баннеры также очищаются при смене локации.");
        }

        MenuSection("Unidentified uniques", "Неопознанные уники");
        MenuToggle("uniqueShow", unique.ShowRealUniqueNameOnGround, "Show what an unidentified unique can be", "Показывать, чем может быть неопознанный уник",
            "The label is replaced with the names of the uniques that share this base and art.",
            "Лейбл заменяется названиями уников с такой же базой и картинкой.");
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

    private void DrawWindowsTab()
    {
        var hover = Settings.HoveredItemSettings;
        var trade = Settings.TradeWindowSettings;
        var league = Settings.LeagueSpecificSettings;

        MenuSection("Tooltip of the hovered item", "Подсказка при наведении на предмет");
        MenuToggle("hoverShow", hover.Show, "Show the price tooltip", "Показывать подсказку с ценой");
        MenuToggle("hoverFixed", hover.FixedPosition, "Keep it at one place of the screen", "Держать на одном месте экрана",
            "Off: the tooltip follows the cursor, shifted by the offsets. On: it always stands at the position below.",
            "Выкл.: подсказка следует за курсором со сдвигом. Вкл.: всегда стоит в заданной точке экрана.");
        if (hover.FixedPosition)
        {
            MenuInt("hoverFixedX", hover.FixedX, "Position X", "Позиция X", "Drag left or right, double click to type a number.", "Тяните влево-вправо, двойной щелчок — ввести число.");
            MenuInt("hoverFixedY", hover.FixedY, "Position Y", "Позиция Y");
        }
        else
        {
            MenuInt("hoverX", hover.OffsetX, "Shift from the cursor X", "Сдвиг от курсора по X",
                "Negative moves it left, positive right. 0 and 0 is the usual place next to the cursor.",
                "Минус — влево, плюс — вправо. 0 и 0 — обычное место рядом с курсором.");
            MenuInt("hoverY", hover.OffsetY, "Shift from the cursor Y", "Сдвиг от курсора по Y",
                "Negative moves it up, positive down.", "Минус — вверх, плюс — вниз.");
        }
        MenuFloat("hoverFraction", Settings.VisualPriceSettings.MaximalValueForFractionalDisplay, "Write prices below this as 1/N", "Цены ниже этой писать как 1/N",
            "A price of 0.05 chaos reads as 1/20. Set to 0 to turn off.", "Цена 0.05 хаоса читается как 1/20. Ноль — выключить.");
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
        MenuToggle("tradeShow", trade.Show, "Show what both sides are worth", "Показывать ценность обеих сторон");
        MenuInt("tradeX", trade.OffsetX, "Panel offset X", "Сдвиг панели по X");
        MenuInt("tradeY", trade.OffsetY, "Panel offset Y", "Сдвиг панели по Y");

        MenuSection("League and vendor windows", "Окна лигмеханик и торговцев");
        MenuToggle("leagueRitual", league.ShowRitualWindowPrices, "Ritual", "Ритуал");
        MenuToggle("leagueUltimatum", league.ShowUltimatumOverlay, "Ultimatum", "Ультиматум",
            "Prices on the rewards and, from the first beaten wave on, a panel next to the window: earned so far, the next wave, the final round and what you hold if you beat the next wave.",
            "Цены на наградах и, начиная с первой пройденной волны, панель рядом с окном: сколько заработано, награда следующей волны и последнего раунда, сколько будет, если пройти следующую волну.");
        MenuToggle("leagueSanctum", league.ShowSanctumRewardPrices, "Sanctum rewards", "Награды Святилища",
            "Works with an English client only: the reward is read from its text.", "Работает только в английском клиенте: награда читается из её текста.");
        MenuToggle("leagueExpedition", league.ShowExpeditionVendorOverlay, "Expedition vendors", "Торговцы Экспедиции",
            "Works with an English client only: the vendor type is read from the window title.", "Работает только в английском клиенте: тип торговца читается из заголовка окна.");
        MenuToggle("leagueArtifacts", league.ShowArtifactChaosPrices, "Chaos price of artifact costs", "Цена в хаосе для стоимости в артефактах");
        MenuToggle("leagueMercenary", league.ShowMercenaryInventoryPrices, "Mercenary inventory", "Инвентарь наёмника");
        MenuToggle("leagueTrapped", league.ShowTrappedStashPrices, "Trapped stash", "Сундук с ловушкой");
        MenuToggle("leagueVillage", league.ShowVillageRewardWindowPrices, "Kingsmarch rewards", "Награды Кингсмарша");
        MenuToggle("leaguePurchase", league.ShowPurchaseWindowPrices, "Vendor shops", "Лавки торговцев");
        MenuToggle("leagueTotals", league.ShowWindowTotals, "Summary panel next to league and vendor windows", "Панель с суммой рядом с окнами лигмеханик и торговцев",
            "The window's name, what the offered items are worth in chaos and divines and the three most valuable of them.",
            "Название окна, сколько стоят предложенные предметы в хаосе и бошечках и три самых ценных из них.");
        MenuToggle("leagueDisenchant", league.ShowVillageUniqueDisenchantValueWindow, "Window with disenchant values of uniques", "Окно с ценностью распыления уников",
            "A separate window with a sortable table: price, dust and dust per chaos.", "Отдельное окно с таблицей: цена, пыль и пыль за хаос.");
    }

    private void DrawLookTab()
    {
        var style = Settings.StyleSettings;

        MenuSection("Price text by tier", "Текст цены по порогам");
        MenuColor("lookNormal", style.NormalTextColor, "Ordinary", "Обычное");
        MenuColor("lookSemi", style.SemiValuableTextColor, "Notable", "Заметное");
        MenuColor("lookValuable", style.ValuableTextColor, "Valuable", "Ценное");
        MenuColor("lookExtra", style.ExtraValuableTextColor, "Extra valuable", "Очень ценное");

        MenuSection("Extra valuable items", "Очень ценные предметы");
        MenuColor("lookGold", style.GoldAccentColor, "Gold: frames and ornaments", "Золото: рамки и украшения");
        MenuColor("lookPlateTop", style.PlateTopColor, "Plate behind the price, top", "Плашка под ценой, верх");
        MenuColor("lookPlateBottom", style.PlateBottomColor, "Plate behind the price, bottom", "Плашка под ценой, низ");

        MenuSection("Backgrounds", "Фоны");
        MenuColor("lookStrip", style.StripBackgroundColor, "Price strip on an item", "Полоса цены на предмете");
        MenuColor("lookPanel", style.PanelBackgroundColor, "Panels and plaques", "Панели и таблички");
        MenuColor("lookBorder", style.PanelBorderColor, "Panel border", "Рамка панелей");

        MenuSection("Trade window", "Окно обмена");
        MenuColor("lookProfit", style.ProfitColor, "You get more", "Вы получаете больше");
        MenuColor("lookLoss", style.LossColor, "You give more", "Вы отдаёте больше");

        MenuSection("Panel positions", "Положение панелей");
        MenuNote(
            "Every panel has a dotted handle in its top right corner: drag it to move the panel, double click it to put the panel back.",
            "У каждой панели в правом верхнем углу есть ручка из точек: тяните её, чтобы передвинуть панель, двойной щелчок — вернуть на место.");
        ImGui.BeginDisabled(style.PanelOffsets.Count == 0);
        if (ImGui.Button($"{T("Put all panels back", "Вернуть все панели на место")}##resetPanels")) style.PanelOffsets.Clear();
        ImGui.EndDisabled();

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

    private void DrawSoundTab()
    {
        var sound = Settings.SoundNotificationSettings;

        MenuToggle("soundOn", sound.Enabled, "Play a sound when a valuable item drops", "Звук при выпадении ценного предмета");
        if (SoundLibrary.Count == 0) ReloadSoundList();

        MenuSection("Drop sounds", "Звуки дропа");
        MenuCombo("soundValuable", sound.ValuableSound, "Valuable drop", "Ценный дроп", SoundDisplayName);
        ImGui.SameLine();
        ListenButton("valuable", sound.ValuableSound.Value);
        MenuCombo("soundExtra", sound.ExtraValuableSound, "Extra valuable drop", "Очень ценный дроп", SoundDisplayName);
        ImGui.SameLine();
        ListenButton("extra", sound.ExtraValuableSound.Value);
        MenuHelp(
            $"From {Settings.VisualPriceSettings.ExtraValuableColorThreshold.Value} chaos, the threshold of extra valuable items on the Item prices tab.",
            $"От {Settings.VisualPriceSettings.ExtraValuableColorThreshold.Value} хаоса — порог очень ценного на вкладке «Цены на предметах».");
        MenuInt("soundThreshold", sound.ValueThreshold, "Valuable from, chaos", "Ценное от, хаос");
        MenuFloat("soundVolume", sound.Volume, "Volume", "Громкость");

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
                if (inUse) ImGui.PushStyleColor(ImGuiCol.Text, Settings.StyleSettings.ValuableTextColor.Value.ToImgui());
                ImGui.TextUnformatted(SoundDisplayName(name));
                if (inUse) ImGui.PopStyleColor();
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
            "Put .wav files into the sounds folder and press Reload: they appear in the lists above. 16 bit PCM WAV plays everywhere; a short sound (under 3 seconds) with no silence at the start works best. A built-in sound edited in that folder keeps your version.",
            "Положите .wav-файлы в папку звуков и нажмите «Перечитать» — они появятся в списках выше. 16-битный PCM WAV играет везде; лучше короткий звук (до 3 секунд) без тишины в начале. Если изменить встроенный звук в этой папке, останется ваша версия.");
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

        if (RejectedSoundFiles.Count > 0)
        {
            MenuColoredText(Settings.StyleSettings.LossColor,
                $"{T("Not WAV files, skipped", "Не WAV-файлы, пропущены")}: {string.Join(", ", RejectedSoundFiles.Take(6))}{(RejectedSoundFiles.Count > 6 ? " ..." : "")}");
        }

        MenuSection("Sounds of single uniques", "Звуки отдельных уников");
        MenuNote(
            "To give a unique its own sound, put a file named after it next to the settings, for example Mageblood.wav (the English name). It plays instead of the drop sound.",
            "Чтобы дать унику свой звук, положите рядом с настройками файл с его названием, например Mageblood.wav (название английское). Он играет вместо звука дропа.");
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

    private void DrawAdvancedTab()
    {
        var valuation = Settings.ValuationDisablingSettings;
        var debug = Settings.DebugSettings;

        MenuSection("Item types to price", "Какие типы предметов оценивать");
        MenuNote(
            "BaseType is the price of a plain base by item level and influence. It is off by default, because it prices every rare item as its base.",
            "BaseType — цена обычной базы по уровню предмета и влиянию. По умолчанию выключено, потому что оценивает каждый редкий предмет как его базу.");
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
