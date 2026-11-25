using ExileCore.PoEMemory;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.Elements;
using ExileCore.PoEMemory.MemoryObjects;
using Hexa.NET.ImGui;
using i16xaNe.Ninja.Enums;
using i16xaNe.Ninja.Settings;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using RectangleF = SharpDX.RectangleF;

namespace i16xaNe.Ninja;

public partial class Main
{
    private bool? _memoryVaultArea;
    private (long Hover, (CollectiveApiData Data, bool[] Rules) Source, long At, Element Tooltip, CustomItem Item) _vaultHover;

    private bool InMemoryVault()
    {
        if (_memoryVaultArea is { } cached) return cached;
        var id = ReadOrDefault(() => GameController.Area.CurrentArea?.Area?.Id);
        if (string.IsNullOrEmpty(id)) return false;
        return (_memoryVaultArea = IsMemoryVault(id)).Value;
    }

    private static bool IsMemoryVault(string id) =>
        id?.StartsWith("MapWorldsMemoryVault", StringComparison.OrdinalIgnoreCase) == true;

    private void GetHoveredVaultReward()
    {
        if (ImGui.GetIO().WantCaptureMouse || HoveredItem is { PriceData.MaxChaosValue: > 0 }) return;
        var state = GameController.IngameState;
        var hover = ReadOrDefault(() => state.UIHover) ?? ReadOrDefault(() => state.UIHoverElement);
        var hoverAddress = hover?.Address ?? 0;
        var source = PriceSource;
        if (source.Data == null) return;

        var now = Environment.TickCount64;
        if (_vaultHover.Hover == hoverAddress && _vaultHover.Source == source && now - _vaultHover.At < 200)
        {
            if (_vaultHover.Item == null) return;
            if (VaultTooltipBounds(_vaultHover.Tooltip) is { } bounds)
            {
                HoveredItem = _vaultHover.Item;
                HoveredItemTooltipRect = bounds;
                return;
            }
        }

        var ground = ReadOrDefault(() => state.IngameUi.ItemOnGroundTooltip);
        Element[] candidates =
        [
            ReadOrDefault(() => ground?.ItemFrame),
            ReadOrDefault(() => ground?.Tooltip),
            ReadOrDefault(() => state.UIHoverTooltip),
            ReadOrDefault(() => hover?.Tooltip),
            ReadOrDefault(() => ground?.TooltipUI),
            ground,
        ];

        var seen = new HashSet<long>();
        foreach (var tooltip in candidates)
        {
            if (tooltip is not { Address: not 0 } || !seen.Add(tooltip.Address) || VaultTooltipBounds(tooltip) is not { } rect) continue;
            var item = ReadVaultReward(tooltip, hover, source.Data, source.Rules);
            if (item == null) continue;

            _vaultHover = (hoverAddress, source, now, tooltip, item);
            HoveredItem = item;
            HoveredItemTooltipRect = rect;
            return;
        }

        _vaultHover = (hoverAddress, source, now, null, null);
    }

    private static RectangleF? VaultTooltipBounds(Element tooltip)
    {
        if (tooltip is not { Address: not 0 } || !ReadOrDefault(() => tooltip.IsVisible)) return null;
        var rect = ReadOrDefault(() => tooltip.GetClientRectCache);
        var display = ImGui.GetIO().DisplaySize;
        // A Reliquary tooltip can be nearly as wide as the viewport.
        return rect.Width > 0 && rect.Height > 0 && rect.Width <= display.X + 2 && rect.Height <= display.Y + 2 ? rect : null;
    }

    private CustomItem ReadVaultReward(Element tooltip, Element hover, CollectiveApiData data, bool[] rules)
    {
        Entity[] candidates =
        [
            ReadOrDefault(() => tooltip.Entity),
            ReadOrDefault(() => hover?.AsObject<HoverItemIcon>().Item),
            ReadOrDefault(() => hover?.Entity),
        ];
        foreach (var candidate in candidates)
        {
            var entity = ReadOrDefault(() => VaultItemEntity(candidate));
            if (entity is not { IsValid: true, Address: not 0 } ||
                ReadOrDefault(() => GameController.Files.BaseItemTypes.Translate(entity.Path)) == null) continue;

            var item = new CustomItem(entity, null);
            if (item.ReadFailed || item.ItemType == ItemTypes.None) continue;
            GetValue(item);
            if (item.PriceData.MaxChaosValue > 0) return item;
        }

        var lines = new List<string>();
        if (ReadOrDefault(() => tooltip.AsObject<TooltipItemFrameElement>().CopyText) is { Length: > 0 } copyText)
        {
            AppendVaultText(lines, copyText);
            if (PriceVaultText(lines, data, rules) is { } copied) return copied;
            lines.Clear();
        }

        var budget = 180;
        ReadVaultTooltipTree(tooltip, lines, 0, ref budget);
        return PriceVaultText(lines, data, rules);
    }

    private static Entity VaultItemEntity(Entity entity)
    {
        if (entity is not { IsValid: true, Address: not 0 }) return null;
        if (entity.TryGetComponent<HeistRewardDisplay>(out var reward)) return reward.RewardItem;
        if (entity.TryGetComponent<WorldItem>(out var world)) return world.ItemEntity;
        return entity;
    }

    private static void ReadVaultTooltipTree(Element element, List<string> lines, int depth, ref int budget)
    {
        if (element is not { Address: not 0 } || depth > 12 || --budget < 0) return;
        var text = ReadOrDefault(() => element.TextNoTags);
        if (string.IsNullOrWhiteSpace(text)) text = ReadOrDefault(() => element.Text);
        if (!string.IsNullOrWhiteSpace(text)) AppendVaultText(lines, text);
        if (ReadOrDefault(() => element.ChildCount) is <= 0 or > 128) return;
        foreach (var child in ReadOrDefault(() => element.Children) ?? [])
            ReadVaultTooltipTree(child, lines, depth + 1, ref budget);
    }

    private static readonly Regex VaultTooltipMarkup = new(@"<[^<>]*>\{|\}", RegexOptions.Compiled);

    private static void AppendVaultText(List<string> lines, string text) =>
        lines.AddRange(VaultTooltipMarkup.Replace(text, "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    private static int? VaultTooltipNumber(IReadOnlyList<string> lines, string english, string russian)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i];
            var at = trimmed.IndexOf(':');
            if (at < 0) continue;
            var field = trimmed[..at].TrimEnd();
            if (!field.Equals(english, StringComparison.OrdinalIgnoreCase) && !field.Equals(russian, StringComparison.OrdinalIgnoreCase)) continue;
            var value = trimmed[(at + 1)..].TrimStart();
            if (value.Length == 0 && i + 1 < lines.Count) value = lines[i + 1];
            var digits = value.AsSpan().TrimStart('+');
            var count = 0;
            while (count < digits.Length && char.IsAsciiDigit(digits[count])) count++;
            if (int.TryParse(digits[..count], NumberStyles.None, CultureInfo.InvariantCulture, out var number)) return number;
        }

        return null;
    }

    private static CustomItem PriceVaultText(IReadOnlyList<string> lines, CollectiveApiData data, bool[] rules)
    {
        if (VaultTooltipNumber(lines, "Level", "Уровень") is { } level)
        {
            if (ValuationDisablingSettings.IsValuationDisabled(rules, ItemTypes.SkillGem)) return null;
            var quality = VaultTooltipNumber(lines, "Quality", "Качество") ?? 0;
            var corrupted = lines.Any(line => line.Equals("Corrupted", StringComparison.OrdinalIgnoreCase) ||
                                               line.Equals("Осквернено", StringComparison.OrdinalIgnoreCase));
            foreach (var line in lines.Take(16))
            {
                var name = ToEnglishName(line);
                var listings = data.SkillGems.Named(name);
                if (!listings.Any() &&
                    data.SkillGems.ByName.FirstOrDefault(group => group.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } group)
                    listings = group;
                var quote = listings.Where(x => x.GemLevel == level && (x.GemQuality ?? 0) == quality &&
                                                (x.Corrupted ?? false) == corrupted)
                    .MinBy(x => x.ChaosValue);
                if (quote == null) continue;

                var gem = new CustomItem(quote.Name, level, quality, corrupted);
                SetPrice(gem, quote.ChaosValue.Value, quote);
                gem.PriceData.MaxChaosValue = gem.PriceData.MinChaosValue;
                return gem;
            }
        }
        else if (VaultTooltipNumber(lines, "Stack Size", "Размер стопки") is > 0 and var count)
        {
            var sources = ExchangeSources.Select(x => (x.Key, Overview: x.Value(data)))
                .Append((ItemTypes.Currency, data.Currency))
                .Append((ItemTypes.Fragment, data.Fragments))
                .ToArray();
            foreach (var line in lines.Take(16))
            {
                var name = ToEnglishName(line);
                foreach (var (type, overview) in sources)
                {
                    if (ValuationDisablingSettings.IsValuationDisabled(rules, type) || !overview.LinesByName.ContainsKey(name)) continue;
                    var item = new CustomItem { ItemType = type, BaseName = name, CurrencyInfo = { StackSize = count } };
                    if (!PriceFromExchange(item, overview, name)) continue;
                    item.PriceData.MaxChaosValue = item.PriceData.MinChaosValue;
                    return item;
                }
            }
        }

        return null;
    }
}
