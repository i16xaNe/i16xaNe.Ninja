using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using Hexa.NET.ImGui;
using i16xaNe.Ninja.Enums;
using i16xaNe.Ninja.Settings;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Color = SharpDX.Color;
using RectangleF = SharpDX.RectangleF;

namespace i16xaNe.Ninja;

/// <summary>
/// Valuable drops: a banner at the top of the screen that stays until the item is picked up, a glow around the most valuable
/// item on the ground, and the drop sound.
/// </summary>
public partial class Main
{
    private sealed class DropAlert
    {
        public string Name;
        public double MinChaos;
        public double MaxChaos;
        public bool AllowDivines;
        public ItemTypes ItemType;
        public Vector3 Position;
        public Vector2 Grid;

        /// <summary>The item left the game's view range while the player was away from it: it is still there, just not seen.</summary>
        public bool Far;
    }

    /// <summary>Grid units. Picking an item up means standing next to it; an item removed from farther away just went out of range.</summary>
    private const float PickupDistance = 35f;

    private readonly object _dropAlertLock = new();
    private readonly Dictionary<uint, DropAlert> _dropAlerts = new();
    private DropAlert[] _visibleDropAlerts;
    private (double Threshold, bool[] Rules) _visibleDropAlertFilter;

    /// <summary>Ground items of this area whose banner is done: picked up, or cleared with the key.</summary>
    private HashSet<uint> _dismissedDrops = [];

    /// <summary>
    /// The played sounds and done banners of the last few area instances, by the instance: a portal to the hideout and back
    /// into the same map adds every item still lying there again, and they must not all sound and show again.
    /// </summary>
    private readonly Dictionary<uint, (HashSet<uint> Played, HashSet<uint> Dismissed)> _areaDropMemory = new();
    private readonly List<uint> _areaDropOrder = [];
    private uint _dropArea;
    private const int RememberedAreas = 8;

    /// <summary>Drops read the moment they appeared (EntityAdded, maybe on another thread), by their ground entity, for their label.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, (long World, CustomItem Item)> _spawnedItems = new();

    /// <summary>An item removed closer than this (grid units) was picked up by someone; farther away it may only have left the view.</summary>
    private const float GoneDistance = 60f;

    // wrapped to an hour in double first: as a float the tick count loses its milliseconds after a few days of uptime and the pulse stutters
    private static float Pulse(float hertz) => 0.5f + 0.5f * (float)Math.Sin(Environment.TickCount64 % 3_600_000 / 1000.0 * Math.Tau * hertz);

    #region Tracking

    private void TrackDropAlert(CustomItem item, Entity worldEntity)
    {
        var settings = Settings.DropAlertSettings;
        if (!settings.Enabled || worldEntity is not { IsValid: true }) return;

        lock (_dropAlertLock)
        {
            if (!HasCurrentPrice(item)) return;
            var id = worldEntity.Id;
            if (_dismissedDrops.Contains(id)) return;
            if (item.PriceData.MaxChaosValue < Threshold(settings.From))
            {
                if (_dropAlerts.Remove(id)) _visibleDropAlerts = null;
                return;
            }

            if (_dropAlerts.TryGetValue(id, out var known) && known.MinChaos == item.PriceData.MinChaosValue &&
                known.MaxChaos == item.PriceData.MaxChaosValue)
            {
                known.Far = false;
                return;
            }

            _dropAlerts[id] = new DropAlert
            {
                Name = DropName(item),
                MinChaos = item.PriceData.MinChaosValue,
                MaxChaos = item.PriceData.MaxChaosValue,
                AllowDivines = !IsDivineOrb(item),
                ItemType = item.ItemType,
                Position = worldEntity.PosNum,
                Grid = worldEntity.GridPosNum,
            };
            _visibleDropAlerts = null;
        }
    }

    private bool HasCurrentPrice(CustomItem item)
    {
        var (data, rules) = PriceSource;
        return data != null && ReferenceEquals(item.PricedWith, data) && item.PricedUnder == rules;
    }

    /// <summary>
    /// The name as the game's own label on the ground shows it: an unidentified unique by its base ("Jagged Maul"),
    /// never by the guesses of what it may be.
    /// </summary>
    private static string DropName(CustomItem item)
    {
        var stack = item.CurrencyInfo.StackSize > 1 ? $" x{item.CurrencyInfo.StackSize}" : "";
        var name = !item.IsIdentified && item.Rarity == ItemRarity.Unique ? ToLocalName(item.BaseName) : item.ToString();
        return name + stack;
    }

    public override void EntityRemoved(Entity entity)
    {
        base.EntityRemoved(entity);
        if (entity == null) return;
        lock (_dropAlertLock)
        {
            if (!_dropAlerts.ContainsKey(entity.Id)) return;
        }

        // the game is read outside the lock: the render thread takes it every frame while banners are up
        var player = GameController.Player;
        Vector2? playerGrid = player is { IsValid: true } ? player.GridPosNum : null;
        lock (_dropAlertLock)
        {
            if (!_dropAlerts.TryGetValue(entity.Id, out var alert)) return;
            var distance = playerGrid is { } grid ? Vector2.Distance(grid, alert.Grid) : float.MaxValue;
            // picked up by the player (standing next to it) or by a party member while it was well inside the view: gone.
            // Only an item removed near the edge of the view may still be lying there, unseen
            if (distance <= GoneDistance)
            {
                // a label still on screen for a frame must not start the banner again
                _dropAlerts.Remove(entity.Id);
                _visibleDropAlerts = null;
                _dismissedDrops.Add(entity.Id);
            }
            else
            {
                alert.Far = true;
            }
        }
    }

    public override void EntityAdded(Entity entity)
    {
        base.EntityAdded(entity);
        if (entity == null) return;
        lock (_dropAlertLock)
        {
            if (_dropAlerts.TryGetValue(entity.Id, out var alert)) alert.Far = false;
        }

        // a drop is caught the moment it appears in the game, whether its label is on the screen or not
        if (entity.Path?.StartsWith("Metadata/MiscellaneousObjects/WorldItem", StringComparison.Ordinal) == true) DropSpawned(entity);
    }

    private void DropSpawned(Entity world)
    {
        if (CollectedData == null || !Settings.SoundNotificationSettings.Enabled && !Settings.DropAlertSettings.Enabled) return;
        try
        {
            if (!world.TryGetComponent<WorldItem>(out var worldItem) || worldItem.ItemEntity is not { IsValid: true } itemEntity) return;
            var item = new CustomItem(itemEntity, null);
            if (item.ReadFailed) return;
            GetValue(item);
            OnDropSeen(item, world);
            // its label, when it shows, takes this item instead of reading it from the game again. Only a stackable item
            // (currency, fragments, cards...): its price does not hang on mods, which may not be read yet the moment an item
            // appears. Kept with the address of its ground entity, which the label must have too
            if (item.CurrencyInfo.MaxStackSize > 0)
            {
                if (_spawnedItems.Count > 2000) _spawnedItems.Clear();
                _spawnedItems[world.Id] = (world.Address, item);
            }
        }
        catch (Exception ex)
        {
            if (Settings.DebugSettings.EnableDebugLogging) LogError($"Unable to price a new drop: {ex.Message}");
        }
    }

    /// <summary>
    /// A drop was seen, from its label or from the game adding it. Starts its banner and plays its sound once per area.
    /// Played sounds are kept by the ground entity: the item inside it has no Id of its own the game keeps apart,
    /// so keying by it let one drop silence the next.
    /// </summary>
    private void OnDropSeen(CustomItem item, Entity world)
    {
        if (world is not { IsValid: true } || !HasCurrentPrice(item)) return;
        TrackDropAlert(item, world);
        if (!Settings.SoundNotificationSettings.Enabled) return;

        lock (_dropAlertLock)
        {
            if (_soundPlayedTracker.Contains(world.Id)) return;
        }

        // not worth a sound: not remembered, so a later look with a better known price can still play it
        var file = DropSoundFile(item);
        if (file == null) return;

        lock (_dropAlertLock)
        {
            if (!_soundPlayedTracker.Add(world.Id)) return;
        }

        PlaySoundFile(file);
    }

    private void ForgetPlayedDrops()
    {
        lock (_dropAlertLock) _soundPlayedTracker.Clear();
    }

    /// <summary>The clear key: the banners go, and the items still lying there do not bring them back.</summary>
    private void ClearDropAlerts()
    {
        lock (_dropAlertLock)
        {
            _dismissedDrops.UnionWith(_dropAlerts.Keys);
            ResetActiveDropAlerts();
        }
    }

    // Caller holds _dropAlertLock.
    private void ResetActiveDropAlerts()
    {
        _dropAlerts.Clear();
        _visibleDropAlerts = null;
    }

    private DropAlert[] VisibleDropAlerts(double threshold)
    {
        var rules = Settings.ValuationDisablingSettings.Rules;
        var filter = (threshold, rules);
        lock (_dropAlertLock)
        {
            if (_visibleDropAlerts == null || _visibleDropAlertFilter != filter)
            {
                _visibleDropAlerts = _dropAlerts.Values
                    .Where(alert => alert.MaxChaos >= threshold && !ValuationDisablingSettings.IsValuationDisabled(rules, alert.ItemType))
                    .OrderByDescending(alert => alert.MaxChaos)
                    .ToArray();
                _visibleDropAlertFilter = filter;
            }

            return _visibleDropAlerts;
        }
    }

    /// <summary>
    /// Another area: the banners go (their items are added again if they are there), what was played and dismissed in the
    /// area left is put aside, and what is known of the area entered (back through a portal) is taken up again.
    /// </summary>
    private void SwitchDropArea(uint area)
    {
        lock (_dropAlertLock)
        {
            ResetActiveDropAlerts();
            if (_dropArea != 0)
            {
                _areaDropMemory[_dropArea] = (_soundPlayedTracker, _dismissedDrops);
                _areaDropOrder.Remove(_dropArea);
                _areaDropOrder.Add(_dropArea);
            }

            if (area != 0 && _areaDropMemory.Remove(area, out var known))
            {
                _soundPlayedTracker = known.Played;
                _dismissedDrops = known.Dismissed;
                _areaDropOrder.Remove(area);
            }
            else
            {
                _soundPlayedTracker = [];
                _dismissedDrops = [];
            }

            _dropArea = area;
            while (_areaDropOrder.Count > RememberedAreas)
            {
                _areaDropMemory.Remove(_areaDropOrder[0]);
                _areaDropOrder.RemoveAt(0);
            }
        }
    }

    #endregion

    #region Banners

    private long _alertPreviewUntil;

    /// <summary>Shows sample banners in the chosen style for a few seconds, from the settings menu.</summary>
    private void StartAlertPreview() => _alertPreviewUntil = Environment.TickCount64 + 8000;

    /// <summary>Sample drops for the preview: a jackpot, an unidentified unique, a Divine Orb stack, a cheaper stack.</summary>
    private DropAlert[] PreviewAlerts()
    {
        var divine = PreviewDivine;
        var at = ReadOrDefault(() => GameController.Player?.PosNum) ?? Vector3.Zero;
        return
        [
            new DropAlert { Name = ToLocalName("Mageblood"), MinChaos = 139 * divine, MaxChaos = 139 * divine, AllowDivines = true, Position = at + new Vector3(600, -200, 0) },
            new DropAlert { Name = ToLocalName("Jagged Maul"), MinChaos = 1, MaxChaos = 8 * divine, AllowDivines = true, Position = at + new Vector3(-400, -400, 0) },
            new DropAlert { Name = ToLocalName("Divine Orb") + " x3", MinChaos = 3 * divine, MaxChaos = 3 * divine, AllowDivines = false, Position = at + new Vector3(-500, 300, 0) },
            new DropAlert { Name = ToLocalName("Stacked Deck") + " x12", MinChaos = 42, MaxChaos = 42, AllowDivines = true, Position = at + new Vector3(300, 500, 0), Far = true },
        ];
    }

    private void DrawDropAlerts()
    {
        var settings = Settings.DropAlertSettings;
        var preview = Environment.TickCount64 < _alertPreviewUntil;
        if (!settings.Enabled && !preview) return;
        if (settings.ClearHotkey.PressedOnce()) ClearDropAlerts();

        var alerts = preview ? PreviewAlerts() : VisibleDropAlerts(Threshold(settings.From));
        if (alerts.Length == 0) return;

        Vector2? playerScreen = null;
        try
        {
            if (GameController.Player is { IsValid: true } player) playerScreen = GameController.IngameState.Camera.WorldToScreen(player.PosNum);
        }
        catch
        {
            // no arrows then
        }

        _alertScale = Math.Clamp(settings.Scale.Value, 0.5f, 3f);
        var style = settings.Style.Value;
        var gap = S(style switch
        {
            DropAlertSettings.StyleCard => 7f,
            DropAlertSettings.StyleCompact => 3f,
            DropAlertSettings.StyleMinimal => 1f,
            _ => 5f,
        });
        var centerX = ImGui.GetIO().DisplaySize.X / 2f;
        var y = (float)settings.OffsetY.Value;
        var shown = Math.Min(alerts.Length, settings.MaxShown.Value);
        for (var i = 0; i < shown; i++)
        {
            var banner = style switch
            {
                DropAlertSettings.StyleCard => DrawAlertCard(centerX, y, alerts[i], i == 0, playerScreen),
                DropAlertSettings.StyleCompact => DrawAlertCompact(centerX, y, alerts[i], i == 0, playerScreen),
                DropAlertSettings.StyleMinimal => DrawAlertMinimal(centerX, y, alerts[i], playerScreen),
                _ => DrawDropBanner(centerX, y, alerts[i], i == 0, playerScreen),
            };
            y = banner.Bottom + gap;
        }

        if (alerts.Length > shown)
        {
            var more = $"+{alerts.Length - shown}";
            using (Graphics.SetTextScale(S(0.9f)))
                Graphics.DrawText(more, new Vector2(MathF.Round(centerX), MathF.Round(y)), Settings.StyleSettings.NormalTextColor, FontAlign.Center);
        }
    }

    /// <summary>The size of the alerts, set from the settings every frame; every style multiplies its sizes by it.</summary>
    private float _alertScale = 1f;

    /// <summary>A size of an alert, grown or shrunk with the alert size setting.</summary>
    private float S(float size) => size * _alertScale;

    private RectangleF DrawDropBanner(float centerX, float top, DropAlert alert, bool isBest, Vector2? playerScreen)
    {
        var st = Settings.StyleSettings;
        var scale = S(1.12f);
        float padX = S(12), arrowArea = S(16), nameGap = S(26), markGap = S(5), partGap = S(6), arrowGap = S(8);
        var (tier, tierColor, border, fade) = AlertLook(alert);

        // banners are panels: every number has its currency icon in front, no letters, a range has one icon per end
        var segments = PriceSegments(alert.MinChaos, alert.MaxChaos, alert.AllowDivines);
        Vector2 nameSize;
        float priceWidth;
        float mark;
        using (Graphics.SetTextScale(scale))
        {
            nameSize = Graphics.MeasureText(alert.Name);
            mark = Math.Min(MarkSizeFor(nameSize.Y), nameSize.Y + S(6));
            priceWidth = SegmentsWidth(segments, mark, markGap, partGap);
        }

        var height = MathF.Round(nameSize.Y + S(12));
        var width = MathF.Round(Math.Max(S(280), padX * 2 + arrowArea + arrowGap + nameSize.X + nameGap + priceWidth));
        var rect = new RectangleF(MathF.Round(centerX - width / 2f), MathF.Round(top), width, height);

        // the most valuable drop breathes
        if (isBest && tier >= 3 && !alert.Far) DrawAlertGlow(rect, 3, 0.55f);

        if (tier == 4)
        {
            FillVertical(rect, Alpha(st.PlateTopColor, fade), Alpha(st.PlateBottomColor, fade));
        }
        else
        {
            Graphics.DrawBox(rect, Alpha(st.PanelBackgroundColor, fade));
        }

        Graphics.DrawFrame(rect, Alpha(border, fade), 1);
        Graphics.DrawFrame(new RectangleF(rect.X + PanelInset, rect.Y + PanelInset, rect.Width - PanelInset * 2, rect.Height - PanelInset * 2),
            Alpha(border, 0.3f * fade), 1);
        // a bright edge on the left in the colour of the value
        Graphics.DrawBox(new RectangleF(rect.X + 1, rect.Y + 1, MathF.Max(2, MathF.Round(S(2))), rect.Height - 2), Alpha(tierColor, 0.9f * fade));

        // where the item lies, seen from the character
        DrawDropArrow(new Vector2(rect.X + padX + arrowArea / 2f, rect.Center.Y), alert, playerScreen, Alpha(tierColor, fade));

        var textY = rect.Center.Y - nameSize.Y / 2f;
        var nameColor = Alpha(Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.75f), fade);
        var priceColor = Alpha(tierColor, fade);
        using (Graphics.SetTextScale(scale))
        {
            Graphics.DrawText(alert.Name, Snap(rect.X + padX + arrowArea + arrowGap, textY), nameColor);
            DrawSegments(segments, rect.Right - padX - priceWidth, rect.Center.Y, mark, markGap, partGap, priceColor, Alpha(st.NormalTextColor, fade));
        }

        return rect;
    }

    /// <summary>The look every style shares: the value colour, the border by tier, and a quieter look for an item out of range.</summary>
    private (int Tier, Color TierColor, Color Border, float Fade) AlertLook(DropAlert alert)
    {
        var st = Settings.StyleSettings;
        var tier = GetPriceTier(alert.MaxChaos);
        var gold = st.GoldAccentColor.Value;
        return (
            tier,
            tier == 1 ? st.SemiValuableTextColor.Value : TierTextColor(tier),
            tier switch
            {
                4 => gold,
                3 => Mix(gold, Color.Black, 0.1f),
                2 => Alpha(st.SemiValuableTextColor, 0.55f),
                _ => st.PanelBorderColor.Value,
            },
            alert.Far ? 0.55f : 1f);
    }

    /// <summary>Golden frames that breathe around the most valuable alert.</summary>
    private void DrawAlertGlow(RectangleF rect, int rings, float strength)
    {
        var gold = Settings.StyleSettings.GoldAccentColor.Value;
        var pulse = Pulse(0.9f);
        for (var k = 1; k <= rings; k++)
        {
            var grow = MathF.Round(S(k * 2f));
            Graphics.DrawFrame(new RectangleF(rect.X - grow, rect.Y - grow, rect.Width + grow * 2, rect.Height + grow * 2),
                Alpha(gold, (strength - k * 0.15f) * (0.5f + 0.5f * pulse)), 1);
        }
    }

    /// <summary>
    /// Card: the name on a small line, the price large and centred below it, a bright line along the top in the colour of the value.
    /// </summary>
    private RectangleF DrawAlertCard(float centerX, float top, DropAlert alert, bool isBest, Vector2? playerScreen)
    {
        var st = Settings.StyleSettings;
        float nameScale = S(1f), priceScale = S(1.5f);
        float padX = S(16), padY = S(9), arrowArea = S(14), arrowGap = S(8), lineGap = S(3), markGap = S(6), partGap = S(8);
        var (tier, tierColor, border, fade) = AlertLook(alert);
        var segments = PriceSegments(alert.MinChaos, alert.MaxChaos, alert.AllowDivines);

        Vector2 nameSize;
        using (Graphics.SetTextScale(nameScale)) nameSize = Graphics.MeasureText(alert.Name);
        float priceHeight, priceWidth, mark;
        using (Graphics.SetTextScale(priceScale))
        {
            priceHeight = Graphics.MeasureText("0").Y;
            mark = Math.Min(MarkSizeFor(priceHeight), priceHeight + S(4));
            priceWidth = SegmentsWidth(segments, mark, markGap, partGap);
        }

        var width = MathF.Round(Math.Max(S(300), padX * 2 + Math.Max(arrowArea + arrowGap + nameSize.X, priceWidth)));
        var height = MathF.Round(padY * 2 + nameSize.Y + lineGap + Math.Max(priceHeight, mark));
        var rect = new RectangleF(MathF.Round(centerX - width / 2f), MathF.Round(top), width, height);

        if (isBest && tier >= 3 && !alert.Far) DrawAlertGlow(rect, 3, 0.6f);
        if (tier == 4)
        {
            FillVertical(rect, Alpha(st.PlateTopColor, fade), Alpha(st.PlateBottomColor, fade));
        }
        else
        {
            FillVertical(rect, Alpha(Mix(st.PanelBackgroundColor, border, 0.08f), fade), Alpha(st.PanelBackgroundColor, fade));
        }

        Graphics.DrawFrame(rect, Alpha(border, fade), 1);
        Graphics.DrawFrame(new RectangleF(rect.X + PanelInset, rect.Y + PanelInset, rect.Width - PanelInset * 2, rect.Height - PanelInset * 2),
            Alpha(border, 0.3f * fade), 1);
        // the bright line along the top
        DrawFadingLine(rect.Left + 2, rect.Right - 2, rect.Top + 1, Alpha(tierColor, fade));
        DrawFadingLine(rect.Left + S(12), rect.Right - S(12), rect.Top + 2, Alpha(tierColor, 0.5f * fade));
        if (tier >= 3)
        {
            var stud = Alpha(Mix(st.GoldAccentColor, Color.Black, 0.1f), fade);
            var studSize = MathF.Max(5, S(7));
            DrawDiamond(new Vector2(rect.Left + 0.5f, rect.Top + 0.5f), studSize, stud);
            DrawDiamond(new Vector2(rect.Right - 0.5f, rect.Top + 0.5f), studSize, stud);
            DrawDiamond(new Vector2(rect.Left + 0.5f, rect.Bottom - 0.5f), studSize, stud);
            DrawDiamond(new Vector2(rect.Right - 0.5f, rect.Bottom - 0.5f), studSize, stud);
        }

        var nameTop = rect.Top + padY;
        var nameLeft = rect.Center.X - (arrowArea + arrowGap + nameSize.X) / 2f;
        DrawDropArrow(new Vector2(nameLeft + arrowArea / 2f, nameTop + nameSize.Y / 2f), alert, playerScreen, Alpha(tierColor, fade));
        using (Graphics.SetTextScale(nameScale))
        {
            Graphics.DrawText(alert.Name, Snap(nameLeft + arrowArea + arrowGap, nameTop), Alpha(Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.6f), fade));
        }

        var priceCenterY = nameTop + nameSize.Y + lineGap + Math.Max(priceHeight, mark) / 2f;
        using (Graphics.SetTextScale(priceScale))
        {
            DrawSegments(segments, rect.Center.X - priceWidth / 2f, priceCenterY, mark, markGap, partGap, Alpha(tierColor, fade),
                Alpha(st.NormalTextColor, fade));
        }

        return rect;
    }

    /// <summary>Compact: a slim pill, the price first, then the name, the arrow at the end.</summary>
    private RectangleF DrawAlertCompact(float centerX, float top, DropAlert alert, bool isBest, Vector2? playerScreen)
    {
        var st = Settings.StyleSettings;
        var scale = S(0.95f);
        float padX = S(8), markGap = S(4), partGap = S(5), nameGap = S(9), arrowGap = S(6), arrowArea = S(12);
        var (tier, tierColor, border, fade) = AlertLook(alert);
        var segments = PriceSegments(alert.MinChaos, alert.MaxChaos, alert.AllowDivines);

        Vector2 nameSize;
        float priceWidth, mark;
        using (Graphics.SetTextScale(scale))
        {
            nameSize = Graphics.MeasureText(alert.Name);
            mark = Math.Min(MarkSizeFor(nameSize.Y), nameSize.Y + S(2));
            priceWidth = SegmentsWidth(segments, mark, markGap, partGap);
        }

        var height = MathF.Round(nameSize.Y + S(6));
        var width = MathF.Round(padX * 2 + priceWidth + nameGap + nameSize.X + arrowGap + arrowArea);
        var rect = new RectangleF(MathF.Round(centerX - width / 2f), MathF.Round(top), width, height);

        if (isBest && tier >= 3 && !alert.Far) DrawAlertGlow(rect, 2, 0.5f);
        Graphics.DrawBox(rect, Alpha(tier == 4 ? st.PlateBottomColor.Value : st.PanelBackgroundColor.Value, 0.85f * fade));
        Graphics.DrawFrame(rect, Alpha(border, 0.85f * fade), 1);
        Graphics.DrawBox(new RectangleF(rect.X + 1, rect.Y + 1, MathF.Max(2, MathF.Round(S(2))), rect.Height - 2), Alpha(tierColor, fade));

        var x = rect.Left + padX;
        using (Graphics.SetTextScale(scale))
        {
            DrawSegments(segments, x, rect.Center.Y, mark, markGap, partGap, Alpha(tierColor, fade), Alpha(st.NormalTextColor, fade));
            x += priceWidth + nameGap;
            Graphics.DrawText(alert.Name, Snap(x, rect.Center.Y - nameSize.Y / 2f), Alpha(Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.5f), fade));
            x += nameSize.X + arrowGap;
        }

        DrawDropArrow(new Vector2(x + arrowArea / 2f, rect.Center.Y), alert, playerScreen, Alpha(tierColor, 0.9f * fade));
        return rect;
    }

    /// <summary>Minimal: no plate at all, outlined text over a soft shadow, the arrow, the name and the price on one line.</summary>
    private RectangleF DrawAlertMinimal(float centerX, float top, DropAlert alert, Vector2? playerScreen)
    {
        var st = Settings.StyleSettings;
        var scale = S(1.15f);
        float markGap = S(5), partGap = S(6), gap = S(10), arrowArea = S(14), shadowReach = S(40);
        var (_, tierColor, _, fade) = AlertLook(alert);
        var segments = PriceSegments(alert.MinChaos, alert.MaxChaos, alert.AllowDivines);
        var outline = Alpha(Color.Black, 0.85f * fade);
        // the outline grows a little with the text, so large text keeps a readable edge
        var stroke = MathF.Max(1, MathF.Round(S(1)));

        Vector2 nameSize;
        float priceWidth, mark;
        using (Graphics.SetTextScale(scale))
        {
            nameSize = Graphics.MeasureText(alert.Name);
            mark = Math.Min(MarkSizeFor(nameSize.Y), nameSize.Y + S(2));
            priceWidth = SegmentsWidth(segments, mark, markGap, partGap);
        }

        var width = arrowArea + gap + nameSize.X + gap + priceWidth;
        var height = MathF.Round(nameSize.Y + S(4));
        var rect = new RectangleF(MathF.Round(centerX - width / 2f), MathF.Round(top), MathF.Round(width), height);

        // a shadow that fades out to both sides, so the text reads over any ground
        var shadow = new RectangleF(rect.Left - shadowReach, rect.Top, rect.Width + shadowReach * 2, rect.Height);
        FillHorizontal(new RectangleF(shadow.Left, shadow.Top, shadow.Width / 2f, shadow.Height), Alpha(Color.Black, 0), Alpha(Color.Black, 0.45f * fade));
        FillHorizontal(new RectangleF(shadow.Center.X, shadow.Top, shadow.Width / 2f, shadow.Height), Alpha(Color.Black, 0.45f * fade), Alpha(Color.Black, 0));

        var x = rect.Left;
        DrawDropArrow(new Vector2(x + arrowArea / 2f, rect.Center.Y), alert, playerScreen, Alpha(tierColor, fade));
        x += arrowArea + gap;
        using (Graphics.SetTextScale(scale))
        {
            var nameY = rect.Center.Y - nameSize.Y / 2f;
            foreach (var shift in new[] { new Vector2(-stroke, 0), new Vector2(stroke, 0), new Vector2(0, -stroke), new Vector2(0, stroke) })
            {
                Graphics.DrawText(alert.Name, Snap(x + shift.X, nameY + shift.Y), outline);
            }

            Graphics.DrawText(alert.Name, Snap(x, nameY), Alpha(Mix(st.NormalTextColor, st.SemiValuableTextColor, 0.8f), fade));
            x += nameSize.X + gap;
            DrawSegments(segments, x + stroke, rect.Center.Y + stroke, mark, markGap, partGap, outline, outline, skipMarks: true);
            DrawSegments(segments, x, rect.Center.Y, mark, markGap, partGap, Alpha(tierColor, fade), Alpha(st.NormalTextColor, fade));
        }

        return rect;
    }

    private void DrawDropArrow(Vector2 center, DropAlert alert, Vector2? playerScreen, Color color)
    {
        Vector2 direction;
        try
        {
            direction = playerScreen is { } from ? GameController.IngameState.Camera.WorldToScreen(alert.Position) - from : Vector2.Zero;
        }
        catch
        {
            direction = Vector2.Zero;
        }

        if (direction.LengthSquared() < 1f || float.IsNaN(direction.X))
        {
            DrawDiamond(center, S(8), color);
            return;
        }

        direction = Vector2.Normalize(direction);
        var side = new Vector2(-direction.Y, direction.X);
        Graphics.DrawConvexPolyFilled(
        [
            center + direction * S(7f),
            center - direction * S(5f) + side * S(5.5f),
            center - direction * S(2.5f),
            center - direction * S(5f) - side * S(5.5f),
        ], color);
    }

    #endregion

    #region Ground highlight

    /// <summary>The most valuable world item on the ground right now, if it is worth highlighting.</summary>
    private ItemOnGround FindBestDrop(List<ItemOnGround> items)
    {
        var settings = Settings.GroundItemSettings;
        if (!settings.HighlightBestDrop) return null;
        return items
            .Where(x => x.Type == GroundItemProcessingType.WorldItem && x.Item.PriceData.MaxChaosValue >= Threshold(settings.HighlightFrom))
            .MaxBy(x => x.Item.PriceData.MaxChaosValue);
    }

    /// <summary>A small pulsing highlight around the best drop, with a pointer above its label.</summary>
    private void DrawBestDropHighlight(RectangleF area, int tier)
    {
        var color = tier == 4 ? Settings.StyleSettings.GoldAccentColor.Value : TierTextColor(tier);
        var pulse = Pulse(1.1f);
        Graphics.DrawFrame(new RectangleF(area.X - 3, area.Y - 3, area.Width + 6, area.Height + 6), Alpha(color, 0.32f + 0.35f * pulse), 1);
        var tip = new Vector2(MathF.Round(area.Center.X), MathF.Round(area.Top - 5 - 2 * pulse));
        Graphics.DrawConvexPolyFilled(
        [
            tip,
            tip + new Vector2(-4, -5),
            tip + new Vector2(4, -5),
        ], color);
    }

    #endregion

    #region Sound

    /// <summary>
    /// The file to play for a drop: the unique's own sound when there is one, the built-in one when the drop is worth it,
    /// null when it is not worth a sound.
    /// </summary>
    private string DropSoundFile(CustomItem item)
    {
        var settings = Settings.SoundNotificationSettings;
        var worthIt = item.PriceData.MaxChaosValue >= Threshold(settings.From);
        var soundFiles = _soundFiles;
        // this runs for every label on the ground every frame, and most drops stop here: cheap, and no unique has a sound of its own
        if (!worthIt && (soundFiles.Count == 0 || !settings.PlayCustomSoundsIfBelowThreshold)) return null;

        var custom = UniqueSoundOf(item, soundFiles);
        if (custom != null) return custom;
        if (!worthIt) return null;

        var builtIn = DefaultDropSound(item);
        if (File.Exists(builtIn)) return builtIn;
        SoundFileMissing(builtIn);
        return null;
    }

    /// <summary>The sound a unique has of its own; for an unidentified one, of the first unique it may be that has one.</summary>
    private string UniqueSoundOf(CustomItem item, Dictionary<string, string> soundFiles)
    {
        if (soundFiles.Count == 0) return null;

        string file = null;
        if (item.UniqueNameCandidates.Count > 0)
        {
            foreach (var name in item.UniqueNameCandidates)
            {
                if (soundFiles.TryGetValue(name, out file)) break;
            }
        }
        else if (!string.IsNullOrEmpty(item.UniqueName))
        {
            soundFiles.TryGetValue(item.UniqueName, out file);
        }

        if (file == null || File.Exists(file)) return file;
        SoundFileMissing(file);
        return null;
    }

    private string _missingSoundLogged;

    /// <summary>
    /// A sound file that is gone (deleted, or its converted copy was removed): the folders are read again, by the render thread,
    /// which writes the built-in files back and forgets what is no longer there. Logged once per file, not every frame.
    /// </summary>
    private void SoundFileMissing(string path)
    {
        _soundReloadWanted = true;
        if (_missingSoundLogged == path) return;
        _missingSoundLogged = path;
        LogError($"Unable to find the drop sound {path}, reading the sound folders again");
    }

    /// <summary>The sound chosen for the tier of a drop: valuable or extra valuable.</summary>
    private string DefaultDropSound(CustomItem item)
    {
        // the extra valuable tier starts where prices turn into the plate, on the Item prices tab
        return ChosenSoundPath(item.PriceData.MaxChaosValue >= Settings.VisualPriceSettings.ExtraValuableColorThreshold.Value);
    }

    #endregion
}
