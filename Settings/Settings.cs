using ExileCore.Shared.Enums;
using ExileCore.Shared.Interfaces;
using ExileCore.Shared.Nodes;
using Newtonsoft.Json;
using i16xaNe.Ninja.Enums;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace i16xaNe.Ninja.Settings;

public class Settings : ISettings
{
    public DataSourceSettings DataSourceSettings { get; set; } = new();
    public DebugSettings DebugSettings { get; set; } = new();
    public StashValueSettings StashValueSettings { get; set; } = new();
    public InventoryValueSettings InventoryValueSettings { get; set; } = new();
    public GroundItemSettings GroundItemSettings { get; set; } = new();
    public DropAlertSettings DropAlertSettings { get; set; } = new();
    public PickupSettings PickupSettings { get; set; } = new();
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

public class DebugSettings
{
    public ToggleNode EnableDebugLogging { get; set; } = new(false);
    public HotkeyNodeV2 InspectHoverHotkey { get; set; } = new(Keys.None);
}

public class DataSourceSettings
{
    public RangeNode<int> ItemUpdatePeriodMs { get; set; } = new(250, 1, 2000);

    public ListNode League { get; set; } = new();

    public ToggleNode UseCustomLeague { get; set; } = new(false);

    public TextNode CustomLeagueName { get; set; } = new("");

    public ToggleNode SyncCurrentLeague { get; set; } = new(true);

    [JsonIgnore]
    public string EffectiveLeague =>
        UseCustomLeague && !string.IsNullOrWhiteSpace(CustomLeagueName.Value)
            ? CustomLeagueName.Value.Trim()
            : League.Value;

    public ToggleNode AutoReload { get; set; } = new(true);

    public RangeNode<int> ReloadPeriod { get; set; } = new(15, 1, 60);
}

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

    public ToggleNode ShowWindowTotals { get; set; } = new(true);

    [JsonProperty("ShowArtifactChaosPricesv2")]
    public ToggleNode ShowArtifactChaosPrices { get; set; } = new(false);
}

public class InventoryValueSettings
{
    public ToggleNode Show { get; set; } = new(true);

    public ToggleNode ShowItemPrices { get; set; } = new(true);

    public ToggleNode DockTotalToInventory { get; set; } = new(true);

    public RangeNode<int> PositionX { get; set; } = new(100, 0, 5000);

    public RangeNode<int> PositionY { get; set; } = new(800, 0, 5000);
}

public class TradeWindowSettings
{
    public ToggleNode Show { get; set; } = new(true);
    public RangeNode<int> OffsetX { get; set; } = new(0, -2000, 2000);
    public RangeNode<int> OffsetY { get; set; } = new(0, -2000, 2000);
}

public class HoveredItemSettings
{
    public ToggleNode Show { get; set; } = new(true);

    // new json names: the old ones kept a 0..256 range in saved settings
    [JsonProperty("TooltipOffsetX")]
    public RangeNode<int> OffsetX { get; set; } = new(0, -1500, 1500);

    [JsonProperty("TooltipOffsetY")]
    public RangeNode<int> OffsetY { get; set; } = new(0, -1500, 1500);

    public ToggleNode FixedPosition { get; set; } = new(false);

    public RangeNode<int> FixedX { get; set; } = new(60, 0, 5000);
    public RangeNode<int> FixedY { get; set; } = new(300, 0, 5000);
    public HoveredItemSparklineSettings Sparkline { get; set; } = new();
}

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

public class GroundItemSettings
{
    public ToggleNode PriceHeistRewards { get; set; } = new(true);
    public ToggleNode PriceItemsOnGround { get; set; } = new(true);
    public ToggleNode OnlyPriceUniquesOnGround { get; set; } = new(false);
    /// <summary>From which value ground items get a price: a value level (0 every priced item .. 3 extra valuable) or a chaos value of your own.</summary>
    public LevelChoice ShowFrom { get; set; } = new(0, 50);
    [JsonProperty("GroundPlaqueTextScale")]
    public RangeNode<float> GroundPriceTextScale { get; set; } = new(1, 0.5f, 3);

    public ToggleNode HighlightBestDrop { get; set; } = new(true);

    /// <summary>From which value the most valuable drop glows: a value level (0 any priced item .. 3 extra valuable) or a chaos value of your own.</summary>
    public LevelChoice HighlightFrom { get; set; } = new(1, 10);
}

/// <summary>
/// Banners at the top of the screen for valuable drops. A banner stays until the item is picked up.
/// </summary>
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

    public ListNode Style { get; set; } = new() { Value = StyleBanner };

    public RangeNode<float> Scale { get; set; } = new(1f, 0.6f, 2.5f);

    /// <summary>From which value a drop gets a banner: a value level (1 notable .. 3 extra valuable) or a chaos value of your own. An unidentified unique counts with the most it can be.</summary>
    public LevelChoice From { get; set; } = new(2, 50);

    public RangeNode<int> MaxShown { get; set; } = new(5, 1, 12);

    public RangeNode<int> OffsetY { get; set; } = new(70, 0, 2000);

    public HotkeyNodeV2 ClearHotkey { get; set; } = new(Keys.None);
}

/// <summary>
/// A key that picks up the items on the ground worth at least a chosen price, nearest first, by clicking their labels.
/// </summary>
public class PickupSettings
{
    /// <summary>No key: the pickup is off.</summary>
    public HotkeyNodeV2 Hotkey { get; set; } = new(Keys.None);

    /// <summary>From which value an item is picked up: a value level or a chaos value of your own. An unidentified unique counts with the most it can be.</summary>
    public LevelChoice From { get; set; } = new(LevelChoice.Custom, 20);

    /// <summary>Off: one press picks up everything in reach, until nothing is left. On: items are picked up while the key is held.</summary>
    public ToggleNode HoldToPick { get; set; } = new(false);

    /// <summary>How far from the character an item may lie, in grid cells (the game's own map units).</summary>
    public RangeNode<int> Range { get; set; } = new(60, 10, 150);

    /// <summary>How long a click is given before the item is clicked again (the character may still be walking to it).</summary>
    public RangeNode<int> ClickDelayMs { get; set; } = new(250, 80, 1000);

    /// <summary>The cursor goes back to where it was when the pickup is done.</summary>
    public ToggleNode ReturnCursor { get; set; } = new(true);
}

public class UniqueIdentificationSettings
{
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

public class StashValueSettings
{
    public ToggleNode Show { get; set; } = new(true);

    public RangeNode<int> PositionX { get; set; } = new(100, 0, 5000);

    public RangeNode<int> PositionY { get; set; } = new(100, 0, 5000);

    public RangeNode<int> TopValuedItemCount { get; set; } = new(3, 0, 10);
    public ToggleNode EnableBackground { get; set; } = new(true);
    public ToggleNode IgnoreChatPanel { get; set; } = new(false);
    public Dictionary<string, StashPriceOverlayLayout> StashTabPriceOverlayPerType { get; set; } = [];

    // tabs with fixed slots read better with the price above the cell; the others have it inside, at the bottom
    private static readonly StashPriceOverlayLayout AboveCell = new() { Vertical = PriceOverlayVertical.Top, Edge = PriceOverlayEdge.Outside };
    private static readonly StashPriceOverlayLayout InsideCell = new() { Vertical = PriceOverlayVertical.Bottom, Edge = PriceOverlayEdge.Inside };

    // the divination card tab can be zoomed and scrolled, and ExileApi gives its cells where they would be without either:
    // the strips would land beside the cards and on the interface, so they are off there unless switched on by hand
    private static readonly StashPriceOverlayLayout Off = new() { Enabled = false, Vertical = PriceOverlayVertical.Bottom, Edge = PriceOverlayEdge.Inside };

    private readonly Dictionary<InventoryType, StashPriceOverlayLayout> _layoutByType = new();

    /// <summary>
    /// Where the price sits in a tab of this type. Asked every frame, so the answer is kept by type.
    /// The returned layout is shared: change it only through <see cref="SetPriceOverlayLayout"/>.
    /// </summary>
    public StashPriceOverlayLayout GetPriceOverlayLayout(InventoryType? inventoryType)
    {
        if (inventoryType is not { } type) return InsideCell;
        if (_layoutByType.TryGetValue(type, out var known)) return known;

        var layout = StashTabPriceOverlayPerType?.TryGetValue(type.ToString(), out var saved) == true && saved != null
            ? saved
            : type == InventoryType.DivinationStash
                ? Off
                : type is InventoryType.BlightStash or InventoryType.CurrencyStash or InventoryType.FragmentStash or InventoryType.DelveStash
                or InventoryType.DeliriumStash or InventoryType.UltimatumStash or InventoryType.BreachStash
                ? AboveCell
                : InsideCell;
        _layoutByType[type] = layout;
        return layout;
    }

    public void SetPriceOverlayLayout(InventoryType type, StashPriceOverlayLayout layout)
    {
        (StashTabPriceOverlayPerType ??= [])[type.ToString()] = layout;
        _layoutByType[type] = layout;
    }
}

public class ValuationDisablingSettings
{
    private Dictionary<string, bool> _touched = [];
    private bool[] _disabled;

    /// <summary>Only what the player switched by hand; every other type follows the default: priced, except plain base types.</summary>
    [JsonProperty("ValuationDisabledByItemType")]
    public Dictionary<string, bool> UserTouchedValuationDisabledByItemType
    {
        get => _touched;
        set
        {
            _touched = value ?? [];
            _disabled = null;
        }
    }

    /// <summary>Asked for every item that is priced, so the answers are kept in a table by type.</summary>
    public bool IsValuationDisabled(ItemTypes type)
    {
        var table = _disabled ??= BuildTable();
        var index = (int)type;
        return index >= 0 && index < table.Length && table[index];
    }

    public void SetValuationDisabled(ItemTypes type, bool disabled)
    {
        _touched[type.ToString()] = disabled;
        _disabled = null;
    }

    private bool[] BuildTable()
    {
        var types = Enum.GetValues<ItemTypes>();
        var table = new bool[types.Max(x => (int)x) + 1];
        foreach (var type in types)
        {
            if (type == ItemTypes.None) continue;
            table[(int)type] = _touched.TryGetValue(type.ToString(), out var disabled) ? disabled : type == ItemTypes.BaseType;
        }

        return table;
    }
}

/// <summary>
/// Where something starts: one of the value levels (0 everything, 1 notable, 2 valuable, 3 extra valuable, see
/// <see cref="VisualPriceSettings"/>), or <see cref="Custom"/> with a chaos value of the player's own.
/// </summary>
public class LevelChoice
{
    public const int Custom = 4;

    public LevelChoice()
    {
    }

    public LevelChoice(int level, int chaos)
    {
        Level = new RangeNode<int>(level, 0, Custom);
        Chaos = new RangeNode<int>(chaos, 0, 100000);
    }

    public RangeNode<int> Level { get; set; } = new(2, 0, Custom);
    public RangeNode<int> Chaos { get; set; } = new(50, 0, 100000);

    [JsonIgnore]
    public bool IsCustom => Level.Value >= Custom;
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

public class VisualPriceSettings
{
    public RangeNode<int> SignificantDigits { get; set; } = new(2, 0, 2);

    // the colours of each tier live in StyleSettings
    public RangeNode<int> SemiValuableColorThreshold { get; set; } = new(30, 0, 100000);
    public RangeNode<int> ValuableColorThreshold { get; set; } = new(50, 0, 100000);
    public RangeNode<int> ExtraValuableColorThreshold { get; set; } = new(500, 0, 100000);

    public RangeNode<float> MaximalValueForFractionalDisplay { get; set; } = new(0.2f, 0, 1);
}

/// <summary>
/// Look of the price strips, plaques and value panels. Colour thresholds stay in <see cref="VisualPriceSettings"/>.
/// </summary>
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

    public ListNode Language { get; set; } = new() { Value = LanguageAuto };

    public ListNode CurrencyMark { get; set; } = new() { Value = MarkBoth };

    public ToggleNode ShowExpensiveInDivines { get; set; } = new(true);

    public RangeNode<float> DivineSwitchThreshold { get; set; } = new(1f, 0.1f, 10f);

    public ToggleNode FrameExtraValuableItems { get; set; } = new(true);

    public ToggleNode OutlineAllPrices { get; set; } = new(true);

    public ColorNode NormalTextColor { get; set; } = new(new Color(168, 155, 126));
    public ColorNode SemiValuableTextColor { get; set; } = new(new Color(236, 228, 210));
    public ColorNode ValuableTextColor { get; set; } = new(new Color(241, 200, 104));
    public ColorNode ExtraValuableTextColor { get; set; } = new(new Color(255, 233, 173));
    public ColorNode GoldAccentColor { get; set; } = new(new Color(210, 162, 74));

    public ColorNode PlateTopColor { get; set; } = new(new Color(90, 44, 16));

    public ColorNode PlateBottomColor { get; set; } = new(new Color(36, 17, 10));

    public ColorNode StripBackgroundColor { get; set; } = new(new Color(0, 0, 0, 219));

    public ColorNode PanelBackgroundColor { get; set; } = new(new Color(8, 7, 5, 242));
    public ColorNode PanelBorderColor { get; set; } = new(new Color(91, 71, 40));

    /// <summary>Settings menu colours: from the ExileApi theme (true) or the built-in dark-and-gold look.</summary>
    public ToggleNode MenuFromTheme { get; set; } = new(true);

    /// <summary>How far each panel was dragged from its own place, by panel id.</summary>
    public Dictionary<string, PanelOffset> PanelOffsets { get; set; } = [];

    public ColorNode ProfitColor { get; set; } = new(new Color(126, 200, 120));

    public ColorNode LossColor { get; set; } = new(new Color(224, 110, 96));
}

public class SoundNotificationSettings
{
    public ToggleNode Enabled { get; set; } = new ToggleNode(true);

    public ListNode ValuableSound { get; set; } = new() { Value = "Chime" };

    public ListNode ExtraValuableSound { get; set; } = new() { Value = "Arpeggio" };

    public RangeNode<float> Volume { get; set; } = new(1, 0, 2);
    /// <summary>From which value a drop plays its sound: a value level (1 notable .. 3 extra valuable) or a chaos value of your own.</summary>
    public LevelChoice From { get; set; } = new(2, 50);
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