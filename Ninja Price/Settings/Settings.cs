using ExileCore.Shared.Attributes;
using ExileCore.Shared.Enums;
using ExileCore.Shared.Interfaces;
using ExileCore.Shared.Nodes;
using ImGuiNET;
using Newtonsoft.Json;
using Ninja_Price.Enums;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Ninja_Price.Settings;

public class Settings : ISettings
{
    public DataSourceSettings DataSourceSettings { get; set; } = new();
    public DebugSettings DebugSettings { get; set; } = new();
    public StashValueSettings StashValueSettings { get; set; } = new();
    public InventoryValueSettings InventoryValueSettings { get; set; } = new();
    public GroundItemSettings GroundItemSettings { get; set; } = new();
    public DropAlertSettings DropAlertSettings { get; set; } = new();
    public UniqueIdentificationSettings UniqueIdentificationSettings { get; set; } = new();
    public TradeWindowSettings TradeWindowSettings { get; set; } = new();
    public HoveredItemSettings HoveredItemSettings { get; set; } = new();
    public PriceOverlaySettings PriceOverlaySettings { get; set; } = new();
    public LeagueSpecificSettings LeagueSpecificSettings { get; set; } = new();
    public VisualPriceSettings VisualPriceSettings { get; set; } = new();
    public StyleSettings StyleSettings { get; set; } = new();
    public SoundNotificationSettings SoundNotificationSettings { get; set; } = new();
    public ValuationDisablingSettings ValuationDisablingSettings { get; set; } = new();
    public ToggleNode Enable { get; set; } = new(true);
}

[Submenu(CollapsedByDefault = true)]
public class DebugSettings
{
    public ToggleNode EnableDebugLogging { get; set; } = new(false);
    public HotkeyNode InspectHoverHotkey { get; set; } = new(Keys.None);

    [JsonIgnore]
    public ButtonNode ResetInspectedItem { get; set; } = new();
}

[Submenu(CollapsedByDefault = true)]
public class DataSourceSettings
{
    [IgnoreMenu]
    public DateTime LastUpdateTime { get; set; } = DateTime.Now;

    public RangeNode<int> ItemUpdatePeriodMs { get; set; } = new(250, 1, 2000);

    public ListNode League { get; set; } = new();

    public ToggleNode UseCustomLeague { get; set; } = new(false);

    [Menu(null, "To be used at your own discretion for any reasons. Press Reload Prices after editing.")]
    public TextNode CustomLeagueName { get; set; } = new("");

    public ToggleNode SyncCurrentLeague { get; set; } = new(true);

    [JsonIgnore]
    public string EffectiveLeague =>
        UseCustomLeague && !string.IsNullOrWhiteSpace(CustomLeagueName.Value)
            ? CustomLeagueName.Value.Trim()
            : League.Value;

    [JsonIgnore]
    public ButtonNode ReloadPrices { get; set; } = new();

    public ToggleNode AutoReload { get; set; } = new();

    [Menu(null, "Minutes")]
    public RangeNode<int> ReloadPeriod { get; set; } = new(15, 1, 60);
}

[Submenu(CollapsedByDefault = true)]
public class LeagueSpecificSettings
{
    public ToggleNode ShowMercenaryInventoryPrices { get; set; } = new(true);
    public ToggleNode ShowRitualWindowPrices { get; set; } = new(true);
    public ToggleNode ShowTrappedStashPrices { get; set; } = new(true);
    public ToggleNode ShowVillageRewardWindowPrices { get; set; } = new(true);
    public ToggleNode ShowPurchaseWindowPrices { get; set; } = new(true);
    public ToggleNode ShowSanctumRewardPrices { get; set; } = new(true);
    public ToggleNode ShowVillageUniqueDisenchantValueWindow { get; set; } = new(false);

    public ToggleNode ShowExpeditionVendorOverlay { get; set; } = new(false);
    public ToggleNode ShowUltimatumOverlay { get; set; } = new(true);

    [Menu(null, "Show the total value of the offered items under the item grid of ritual, vendor and similar windows")]
    public ToggleNode ShowWindowTotals { get; set; } = new(true);

    [Menu(null, "Display chaos equivalent price for items with artifact costs")]
    [JsonProperty("ShowArtifactChaosPricesv2")]
    public ToggleNode ShowArtifactChaosPrices { get; set; } = new(false);
}

[Submenu(CollapsedByDefault = true)]
public class InventoryValueSettings
{
    [Menu(null, "Calculate value for the inventory")]
    public ToggleNode Show { get; set; } = new(true);

    [Menu(null, "Draw a price strip on every priced item in the inventory")]
    public ToggleNode ShowItemPrices { get; set; } = new(true);

    [Menu(null, "Dock the inventory total above the inventory grid. Turn off to use the fixed position below")]
    public ToggleNode DockTotalToInventory { get; set; } = new(true);

    [Menu(null, "Horizontal position of where the value should be drawn")]
    public RangeNode<int> PositionX { get; set; } = new(100, 0, 5000);

    [Menu(null, "Vertical position of where the value should be drawn")]
    public RangeNode<int> PositionY { get; set; } = new(800, 0, 5000);
}

[Submenu(CollapsedByDefault = true)]
public class TradeWindowSettings
{
    public ToggleNode Show { get; set; } = new(true);
    public RangeNode<int> OffsetX { get; set; } = new(0, -2000, 2000);
    public RangeNode<int> OffsetY { get; set; } = new(0, -2000, 2000);
}

[Submenu(CollapsedByDefault = true)]
public class HoveredItemSettings
{
    public ToggleNode Show { get; set; } = new(true);

    // new json names: the old ones kept a 0..256 range in saved settings
    [Menu(null, "Shift from the cursor, can be negative")]
    [JsonProperty("TooltipOffsetX")]
    public RangeNode<int> OffsetX { get; set; } = new(0, -1500, 1500);

    [JsonProperty("TooltipOffsetY")]
    public RangeNode<int> OffsetY { get; set; } = new(0, -1500, 1500);

    [Menu(null, "Keep the tooltip at one place of the screen instead of next to the cursor")]
    public ToggleNode FixedPosition { get; set; } = new(false);

    public RangeNode<int> FixedX { get; set; } = new(60, 0, 5000);
    public RangeNode<int> FixedY { get; set; } = new(300, 0, 5000);
    public HoveredItemSparklineSettings Sparkline { get; set; } = new();
}

[Submenu(CollapsedByDefault = true)]
public class HoveredItemSparklineSettings
{
    public ToggleNode Enabled { get; set; } = new(false);
    public RangeNode<int> Width { get; set; } = new(54, 20, 180);
    public RangeNode<int> Height { get; set; } = new(16, 8, 48);
    public RangeNode<float> BorderThickness { get; set; } = new(1f, 0.5f, 4f);
    public RangeNode<float> TrendThickness { get; set; } = new(1.5f, 0.5f, 4f);
    public RangeNode<float> Padding { get; set; } = new(1.5f, 0f, 6f);
    public ColorNode AxisColor { get; set; } = new(new Color(140, 140, 140, 204));
    public ColorNode UpTrendColor { get; set; } = new(new Color(77, 230, 77, 255));
    public ColorNode DownTrendColor { get; set; } = new(new Color(242, 89, 89, 255));
}

[Submenu(CollapsedByDefault = true)]
public class GroundItemSettings
{
    public ToggleNode PriceHeistRewards { get; set; } = new(true);
    public ToggleNode PriceItemsOnGround { get; set; } = new(true);
    public ToggleNode OnlyPriceUniquesOnGround { get; set; } = new(false);
    public ToggleNode OnlyPriceItemsAboveThreshold { get; set; } = new(false);
    public RangeNode<int> ValueThreshold { get; set; } = new(50, 0, 1000);
    [Menu(null, "Text scale of the price plaque next to a ground label. The text never grows taller than the label")]
    [JsonProperty("GroundPlaqueTextScale")]
    public RangeNode<float> GroundPriceTextScale { get; set; } = new(1, 0.5f, 3);

    [Menu(null, "A pulsing golden glow around the most valuable item on the ground")]
    public ToggleNode HighlightBestDrop { get; set; } = new(true);

    [Menu(null, "Only when it is worth at least this much, chaos")]
    public RangeNode<int> HighlightMinValue { get; set; } = new(10, 0, 100000);
}

/// <summary>
/// Banners at the top of the screen for valuable drops. A banner stays until the item is picked up.
/// </summary>
[Submenu(CollapsedByDefault = true)]
public class DropAlertSettings
{
    public const string StyleBanner = "Banner";
    public const string StyleCard = "Card";
    public const string StyleCompact = "Compact";
    public const string StyleMinimal = "Minimal";

    public DropAlertSettings()
    {
        Style.SetListValues([StyleBanner, StyleCard, StyleCompact, StyleMinimal]);
    }

    public ToggleNode Enabled { get; set; } = new(true);

    [Menu(null, "Banner: a framed line. Card: name above a large price. Compact: a small pill. Minimal: outlined text with no background")]
    public ListNode Style { get; set; } = new() { Value = StyleBanner };

    [Menu(null, "Size of the alerts: text, icons, spacing")]
    public RangeNode<float> Scale { get; set; } = new(1f, 0.6f, 2.5f);

    [Menu(null, "Chaos. An unidentified unique counts with the most it can be worth")]
    public RangeNode<int> MinValue { get; set; } = new(50, 0, 100000);

    public RangeNode<int> MaxShown { get; set; } = new(5, 1, 12);

    [Menu(null, "Distance from the top of the screen, px")]
    public RangeNode<int> OffsetY { get; set; } = new(70, 0, 2000);

    public HotkeyNodeV2 ClearHotkey { get; set; } = new(Keys.None);
}

[Submenu(CollapsedByDefault = true)]
public class UniqueIdentificationSettings
{
    [JsonIgnore]
    public ButtonNode RebuildUniqueItemArtMappingBackup { get; set; } = new();

    [Menu(null, "Use if you want to ignore what's in game memory and rely only on your custom/builtin file")]
    public ToggleNode IgnoreGameUniqueArtMapping { get; set; } = new(false);

    public ToggleNode ShowRealUniqueNameOnGround { get; set; } = new(true);
    public ToggleNode OnlyShowRealUniqueNameForValuableUniques { get; set; } = new(false);
    public ToggleNode ShowWarningTextForUnknownUniques { get; set; } = new(true);
    public RangeNode<float> UniqueLabelSize { get; set; } = new(0.8f, 0.1f, 1);
    [JsonProperty("UniqueNameTextColor")]
    public ColorNode UniqueItemNameTextColor { get; set; } = new(new Color(227, 154, 85));

    [JsonProperty("UniqueNameBackgroundColor")]
    public ColorNode UniqueItemNameBackgroundColor { get; set; } = new(new Color(22, 13, 7, 240));

    [JsonProperty("ValuableUniqueNameTextColor")]
    public ColorNode ValuableUniqueItemNameTextColor { get; set; } = new(new Color(255, 233, 173));

    [JsonProperty("ValuableUniqueNameBackgroundColor")]
    public ColorNode ValuableUniqueItemNameBackgroundColor { get; set; } = new(new Color(74, 36, 13));
    public ContentNode<TextNode> ExcludedUniques { get; set; } = new ContentNode<TextNode> { EnableControls = true, UseFlatItems = true, ItemFactory = () => new TextNode("") };
}

[Submenu(CollapsedByDefault = true)]
public class StashValueSettings
{
    private static readonly string[] VerticalLabels = ["Top", "Bottom"];
    private static readonly string[] EdgeLabels = ["Outside", "Inside"];

    public StashValueSettings()
    {
        PriceOverlayStashTabsUi = new CustomNode
        {
            DrawDelegate = () =>
            {
                if (!ImGui.TreeNode("Stash Tab Overlay Types"))
                {
                    return;
                }

                foreach (var typeName in Enum.GetNames<InventoryType>())
                {
                    var layout = EffectivePriceOverlayLayout(typeName);
                    var enabled = layout.Enabled;
                    if (ImGui.Checkbox($"##stash_overlay_{typeName}", ref enabled))
                    {
                        layout.Enabled = enabled;
                        StashTabPriceOverlayPerType[typeName] = layout;
                    }

                    ImGui.SameLine();

                    var v = (int)layout.Vertical;
                    ImGui.SetNextItemWidth(90);
                    if (ImGui.Combo($"##stash_overlay_v_{typeName}", ref v, VerticalLabels, VerticalLabels.Length))
                    {
                        layout.Vertical = (PriceOverlayVertical)v;
                        StashTabPriceOverlayPerType[typeName] = layout;
                    }

                    ImGui.SameLine();
                    var e = (int)layout.Edge;
                    ImGui.SetNextItemWidth(90);
                    if (ImGui.Combo($"##stash_overlay_e_{typeName}", ref e, EdgeLabels, EdgeLabels.Length))
                    {
                        layout.Edge = (PriceOverlayEdge)e;
                        StashTabPriceOverlayPerType[typeName] = layout;
                    }

                    ImGui.SameLine();
                    ImGui.TextUnformatted(typeName);
                }

                ImGui.TreePop();
            }
        };
    }


    [Menu(null, "Calculate value for the current visible stash tab")]
    public ToggleNode Show { get; set; } = new(true);

    [Menu(null, "Horizontal position of where the value should be drawn")]
    public RangeNode<int> PositionX { get; set; } = new(100, 0, 5000);

    [Menu(null, "Vertical position of where the value should be drawn")]
    public RangeNode<int> PositionY { get; set; } = new(100, 0, 5000);

    public RangeNode<int> TopValuedItemCount { get; set; } = new(3, 0, 10);
    public ToggleNode EnableBackground { get; set; } = new(true);
    public ToggleNode IgnoreChatPanel { get; set; } = new(false);
    public Dictionary<string, StashPriceOverlayLayout> StashTabPriceOverlayPerType { get; set; } = [];

    private StashPriceOverlayLayout GetDefaultLayout(string type)
    {
        if (type is nameof(InventoryType.BlightStash)
            or nameof(InventoryType.CurrencyStash)
            or nameof(InventoryType.FragmentStash)
            or nameof(InventoryType.DelveStash)
            or nameof(InventoryType.DeliriumStash)
            or nameof(InventoryType.UltimatumStash))
        {
            return new StashPriceOverlayLayout { Vertical = PriceOverlayVertical.Top, Edge = PriceOverlayEdge.Outside };
        }

        return new StashPriceOverlayLayout { Vertical = PriceOverlayVertical.Bottom, Edge = PriceOverlayEdge.Inside };
    }

    private StashPriceOverlayLayout EffectivePriceOverlayLayout(string typeName)
    {
        return StashTabPriceOverlayPerType.TryGetValue(typeName, out var layout) && layout != null ? layout : GetDefaultLayout(typeName);
    }

    public StashPriceOverlayLayout GetPriceOverlayLayout(InventoryType? inventoryType)
    {
        if (inventoryType == null)
        {
            return GetDefaultLayout(null);
        }

        var key = inventoryType.Value.ToString();
        return EffectivePriceOverlayLayout(key);
    }

    [JsonIgnore]
    [Menu(null, CollapsedByDefault = true)]
    public CustomNode PriceOverlayStashTabsUi { get; set; }

}

[Submenu(CollapsedByDefault = true)]
public class ValuationDisablingSettings
{
    private static readonly Dictionary<string, bool> DefaultValuationDisabledByItemType = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(ItemTypes.BaseType)] = true
    };

    private static bool DefaultValuationDisabledFor(string typeName) =>
        DefaultValuationDisabledByItemType.TryGetValue(typeName, out var on) && on;

    public ValuationDisablingSettings()
    {
        ItemTypesValuationUi = new CustomNode
        {
            DrawDelegate = () =>
            {
                if (!ImGui.TreeNode("Item types"))
                {
                    return;
                }

                foreach (var type in Enum.GetValues(typeof(ItemTypes)).Cast<ItemTypes>().Where(t => t != ItemTypes.None))
                {
                    var name = type.ToString();
                    var disabled = EffectiveValuationDisabled(name);
                    if (ImGui.Checkbox($"##valuation_off_{name}", ref disabled))
                    {
                        UserTouchedValuationDisabledByItemType[name] = disabled;
                    }

                    ImGui.SameLine();
                    ImGui.TextUnformatted(name);
                }

                ImGui.TreePop();
            }
        };
    }

    [JsonProperty("ValuationDisabledByItemType")]
    public Dictionary<string, bool> UserTouchedValuationDisabledByItemType { get; set; } = [];

    private bool EffectiveValuationDisabled(string typeName) =>
        UserTouchedValuationDisabledByItemType != null && UserTouchedValuationDisabledByItemType.TryGetValue(typeName, out var o) ? o : DefaultValuationDisabledFor(typeName);

    public bool IsValuationDisabled(ItemTypes type) =>
        type != ItemTypes.None && EffectiveValuationDisabled(type.ToString());

    [JsonIgnore]
    [Menu(null, CollapsedByDefault = true)]
    public CustomNode ItemTypesValuationUi { get; set; }
}

public class PanelOffset
{
    public float X { get; set; }
    public float Y { get; set; }
}

public class StashPriceOverlayLayout
{
    public bool Enabled { get; set; } = true;
    public PriceOverlayVertical Vertical { get; set; } = PriceOverlayVertical.Top;
    public PriceOverlayEdge Edge { get; set; } = PriceOverlayEdge.Outside;
}

[Submenu(CollapsedByDefault = true)]
public class PriceOverlaySettings
{
    public ToggleNode Show { get; set; } = new(true);

    [JsonProperty("DoNotDrawWhileAnItemIsHovered2")]
    public ToggleNode DoNotDrawWhileAnItemIsHovered { get; set; } = new(false);

    public RangeNode<int> BoxHeight { get; set; } = new(15, 0, 100);
    
    public ToggleNode ShowUnitValue { get; set; } = new(false);

    public RangeNode<float> UnitValueHintThreshold { get; set; } = new(0.9f, 0, 100);

    public ToggleNode ShowAboveMinValueOnly { get; set; } = new(true);

    public RangeNode<float> MinValueForDisplay { get; set; } = new(1, 0, 15000);
}

[Submenu(CollapsedByDefault = true)]
public class VisualPriceSettings
{
    public RangeNode<int> SignificantDigits { get; set; } = new(2, 0, 2);

    // the colours of each tier live in StyleSettings
    public RangeNode<int> SemiValuableColorThreshold { get; set; } = new(30, 0, 100000);
    public RangeNode<int> ValuableColorThreshold { get; set; } = new(50, 0, 100000);
    public RangeNode<int> ExtraValuableColorThreshold { get; set; } = new(500, 0, 100000);

    [Menu(null, "Set to 0 to disable")]
    public RangeNode<float> MaximalValueForFractionalDisplay { get; set; } = new(0.2f, 0, 1);
}

/// <summary>
/// Look of the price strips, plaques and value panels. Colour thresholds stay in <see cref="VisualPriceSettings"/>.
/// </summary>
[Submenu(CollapsedByDefault = true)]
public class StyleSettings
{
    public const string LanguageAuto = "Auto";
    public const string LanguageEnglish = "English";
    public const string LanguageRussian = "Russian";

    public const string MarkLetter = "Letter";
    public const string MarkSymbol = "Symbol";
    public const string MarkBoth = "Letter and symbol";

    public StyleSettings()
    {
        Language.SetListValues([LanguageAuto, LanguageEnglish, LanguageRussian]);
        CurrencyMark.SetListValues([MarkLetter, MarkSymbol, MarkBoth]);
    }

    [Menu(null, "Language of the settings menu and of the captions on value panels. Auto uses Russian only when Windows is in Russian and the ExileApi font glyph range includes Cyrillic")]
    public ListNode Language { get; set; } = new() { Value = LanguageAuto };

    [Menu(null, "How a price tells its currency: the letter D (divine) or C (chaos), the currency icon, or both")]
    public ListNode CurrencyMark { get; set; } = new() { Value = MarkBoth };

    [Menu(null, "Print prices at or above the threshold in divines instead of chaos")]
    public ToggleNode ShowExpensiveInDivines { get; set; } = new(true);

    [Menu(null, "In divines")]
    public RangeNode<float> DivineSwitchThreshold { get; set; } = new(1f, 0.1f, 10f);

    [Menu(null, "Draw a golden frame around extra valuable items and their ground labels")]
    public ToggleNode FrameExtraValuableItems { get; set; } = new(true);

    [Menu(null, "A thin outline around every price strip, faint for cheap items, stronger as the price grows")]
    public ToggleNode OutlineAllPrices { get; set; } = new(true);

    public ColorNode NormalTextColor { get; set; } = new(new Color(168, 155, 126));
    public ColorNode SemiValuableTextColor { get; set; } = new(new Color(236, 228, 210));
    public ColorNode ValuableTextColor { get; set; } = new(new Color(241, 200, 104));
    public ColorNode ExtraValuableTextColor { get; set; } = new(new Color(255, 233, 173));
    public ColorNode GoldAccentColor { get; set; } = new(new Color(210, 162, 74));

    [Menu(null, "Top of the plate behind extra valuable prices")]
    public ColorNode PlateTopColor { get; set; } = new(new Color(90, 44, 16));

    [Menu(null, "Bottom of the plate behind extra valuable prices")]
    public ColorNode PlateBottomColor { get; set; } = new(new Color(36, 17, 10));

    [Menu(null, "Background of the price strip on an item")]
    public ColorNode StripBackgroundColor { get; set; } = new(new Color(0, 0, 0, 219));

    public ColorNode PanelBackgroundColor { get; set; } = new(new Color(8, 7, 5, 242));
    public ColorNode PanelBorderColor { get; set; } = new(new Color(91, 71, 40));

    /// <summary>How far each panel was dragged from its own place, by panel id.</summary>
    [IgnoreMenu]
    public Dictionary<string, PanelOffset> PanelOffsets { get; set; } = [];

    [Menu(null, "Trade window: the other side offers more than you do")]
    public ColorNode ProfitColor { get; set; } = new(new Color(126, 200, 120));

    [Menu(null, "Trade window: you offer more than the other side")]
    public ColorNode LossColor { get; set; } = new(new Color(224, 110, 96));
}

[Submenu(CollapsedByDefault = true)]
public class SoundNotificationSettings
{
    [JsonIgnore]
    public CustomNode Information { get; set; } = new CustomNode(() =>
    {
        ImGui.Text($"By default, plays {Main.Main.DefaultWav} in the plugin's config directory.\nTo customize sounds per unique, create UniqueName.wav in the same directory");
    });

    [JsonIgnore]
    public ButtonNode OpenConfigDirectory { get; set; } = new ButtonNode();

    public ToggleNode Enabled { get; set; } = new ToggleNode(true);

    public const string StyleChimes = "Chimes";
    public const string StyleClassic = "Classic";

    public SoundNotificationSettings()
    {
        SoundStyle.SetListValues([StyleChimes, StyleClassic]);
    }

    /// <summary>Replaced by the two sound choices below; a saved "Classic" is moved over to them once.</summary>
    [IgnoreMenu]
    public ListNode SoundStyle { get; set; } = new() { Value = StyleChimes };

    [Menu(null, "The sound of a drop worth the threshold below. Any .wav in the sounds folder of the plugin settings can be chosen")]
    public ListNode ValuableSound { get; set; } = new() { Value = "Chime" };

    [Menu(null, "The sound of an extra valuable drop (the threshold is on the Item prices tab)")]
    public ListNode ExtraValuableSound { get; set; } = new() { Value = "Arpeggio" };

    [JsonIgnore]
    public ButtonNode ReloadSoundList { get; set; } = new ButtonNode();

    [JsonIgnore]
    [Menu(null, "For debugging your alerts")]
    public ButtonNode ResetEntityNotificationFlags { get; set; } = new ButtonNode();

    public RangeNode<float> Volume { get; set; } = new(1, 0, 2);
    public RangeNode<int> ValueThreshold { get; set; } = new(50, 0, 100000);
    public ToggleNode PlayCustomSoundsIfBelowThreshold { get; set; } = new ToggleNode(true);
}

public enum PriceOverlayVertical
{
    Top,
    Bottom
}

public enum PriceOverlayEdge
{
    Outside,
    Inside
}