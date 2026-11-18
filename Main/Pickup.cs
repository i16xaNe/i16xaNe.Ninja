using ExileCore;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using ExileCore.Shared.Helpers;
using ExileCore.Shared.Nodes;
using Hexa.NET.ImGui;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using RectangleF = SharpDX.RectangleF;

namespace i16xaNe.Ninja;

/// <summary>
/// A key that picks up the items on the ground worth at least a chosen price, nearest first: the cursor is put on the
/// item's label and clicked once the game shows the label targeted, then the next item, until nothing worth it is left.
/// </summary>
/// <remarks>
/// Driven from Render, a step per frame: nothing here waits or sleeps, so the overlay keeps its frame rate while it works.
/// The left button is never left pressed: it is let go on the next frame, and on every way out (a stop, an error, a new area).
/// </remarks>
public partial class Main
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", EntryPoint = "SetCursorPos")]
    private static extern bool NativeSetCursorPos(int x, int y);

    [DllImport("user32.dll", EntryPoint = "GetCursorPos")]
    private static extern bool NativeGetCursorPos(out CursorPoint point);

    private enum PickupStep
    {
        Choose,
        Aim,
        Press,
        Wait,
    }

    /// <summary>Pixels: a label this close to the window edge is not clicked (the game's own interface sits there).</summary>
    private const int PickupEdgeMargin = 36;

    /// <summary>After the cursor is put on a label the game needs a frame or two to show it targeted.</summary>
    private const int PickupAimSettleMs = 30;

    /// <summary>A label that never shows targeted is covered by something (a window of the overlay, another label).</summary>
    private const int PickupAimTimeoutMs = 300;

    private const int PickupMaxMisses = 3;

    /// <summary>Still lying there this long after the first click: out of reach, not ours, or only part of the stack fit.</summary>
    private const int PickupGiveUpMs = 5000;

    /// <summary>One press never clicks for longer than this.</summary>
    private const int PickupMaxRunMs = 60_000;

    /// <summary>The cursor is this far from where it was put: the player took the mouse, and the pickup gives it back.</summary>
    private const int PickupHandMovedPx = 40;

    /// <summary>Render was not called for this long (the overlay was hidden, the game left the foreground): the run is over.</summary>
    private const int PickupStaleMs = 1000;

    /// <summary>Press mode: switched on and off by the key.</summary>
    private bool _pickupWanted;

    /// <summary>Hold mode: stopped by Esc or by the mouse, until the key is let go.</summary>
    private bool _pickupBlockedUntilRelease;

    private bool _pickupRunning;
    private PickupStep _pickupStep;
    private long _pickupStepAt;
    private long _pickupAimStartedAt;
    private long _pickupStartedAt;
    private long _pickupLastUpdateAt;

    /// <summary>The ground entity being picked up.</summary>
    private uint _pickupTarget;

    /// <summary>Where the cursor was put, in the game window's own coordinates (those of the labels).</summary>
    private Vector2 _pickupAimClient;

    /// <summary>Where the cursor was put as Windows reports it back (scaling may round it): compared with where it is now.</summary>
    private CursorPoint _pickupCursorPut;

    private bool _pickupCursorPutKnown;
    private CursorPoint _pickupCursorBefore;
    private bool _pickupCursorBeforeKnown;
    private bool _pickupMovedCursor;
    private bool _pickupMouseDown;
    private int _pickupLeft;
    private bool _pickupRussian;

    /// <summary>Items clicked in this area, by ground entity: when the first click went to them, and how often they could not be aimed at.</summary>
    private readonly Dictionary<uint, (long FirstClickAt, int Misses)> _pickupTries = new();

    /// <summary>Items given up on in this area: not tried again until the next one.</summary>
    private readonly HashSet<uint> _pickupSkipped = [];

    /// <summary>Inventory sizes of item kinds, by metadata path.</summary>
    private readonly Dictionary<string, (int Width, int Height)> _pickupItemSizes = new();

    /// <summary>Hotkeys are only seen by ExileApi once they are registered: at the start and whenever one is changed.</summary>
    private static void RegisterHotkey(HotkeyNodeV2 node)
    {
        if (node?.Value is { } value) Input.RegisterKey(value);
    }

    private void RegisterHotkeys()
    {
        var pickup = Settings.PickupSettings.Hotkey;
        var clear = Settings.DropAlertSettings.ClearHotkey;
        var inspect = Settings.DebugSettings.InspectHoverHotkey;
        foreach (var node in new[] { pickup, clear, inspect })
        {
            RegisterHotkey(node);
            node.OnValueChanged += () => RegisterHotkey(node);
        }

        // what stops a running pickup
        Input.RegisterKey(Keys.Escape);
    }

    private void UpdatePickup()
    {
        try
        {
            StepPickup();
        }
        catch
        {
            // whatever failed, the button is let go and the run ends
            _pickupWanted = false;
            StopPickup(false);
            throw;
        }
    }

    private void StepPickup()
    {
        var settings = Settings.PickupSettings;
        var hold = settings.HoldToPick.Value;
        var now = Environment.TickCount64;

        // a run left over from before a pause of the overlay does not go on by itself
        if (_pickupRunning && now - _pickupLastUpdateAt > PickupStaleMs)
        {
            _pickupWanted = false;
            StopPickup(false);
        }

        _pickupLastUpdateAt = now;

        bool wanted;
        if (hold)
        {
            _pickupWanted = false;
            var pressed = settings.Hotkey.IsPressed();
            if (!pressed) _pickupBlockedUntilRelease = false;
            wanted = pressed && !_pickupBlockedUntilRelease;
        }
        else
        {
            _pickupBlockedUntilRelease = false;
            if (settings.Hotkey.PressedOnce()) _pickupWanted = !_pickupWanted;
            wanted = _pickupWanted;
        }

        if (!wanted)
        {
            if (_pickupRunning) StopPickup(true);
            return;
        }

        if (!_pickupRunning)
        {
            if (!GameController.Window.IsForeground() || CollectedData == null)
            {
                _pickupWanted = false;
                return;
            }

            StartPickup(now);
        }

        if (Input.IsKeyDown(Keys.Escape) || !GameController.Window.IsForeground() || CollectedData == null ||
            !hold && now - _pickupStartedAt > PickupMaxRunMs)
        {
            InterruptPickup(false);
            return;
        }

        if (CursorTakenByHand())
        {
            // the mouse is the player's again: the cursor stays where they took it
            InterruptPickup(true);
            return;
        }

        switch (_pickupStep)
        {
            case PickupStep.Choose:
            {
                if (now < _pickupStepAt) break;
                // an item held on the cursor would be dropped by the click: nothing is clicked while one is
                var target = CursorIsFree() ? ChoosePickupTarget(out _pickupLeft) : null;
                if (target == null)
                {
                    if (hold)
                    {
                        // held: look again in a moment, something may drop
                        _pickupStepAt = now + 100;
                    }
                    else
                    {
                        _pickupWanted = false;
                        StopPickup(true);
                    }

                    break;
                }

                _pickupTarget = target.WorldEntity.Id;
                _pickupAimStartedAt = now;
                AimAt(target.ClientRect!.Value, now);
                _pickupStep = PickupStep.Aim;
                break;
            }
            case PickupStep.Aim:
            {
                if (FindPickupEntry(_pickupTarget) is not { ClientRect: { } rect } target)
                {
                    // gone: picked up after an earlier click, or out of view
                    NextPickup(now);
                    break;
                }

                if (!rect.Contains(_pickupAimClient.X, _pickupAimClient.Y))
                {
                    // the label moved (the character walks, other labels came and went): the cursor follows it
                    if (now - _pickupAimStartedAt > PickupAimTimeoutMs) MissPickup(now);
                    else AimAt(rect, now);
                    break;
                }

                if (now - _pickupStepAt < PickupAimSettleMs) break;
                // over a window of the overlay the click would go to the window, not to the game
                if (IsPickupTargeted(target.WorldEntity) && !ImGui.GetIO().WantCaptureMouse && CursorIsFree())
                {
                    Input.LeftDown();
                    _pickupMouseDown = true;
                    _pickupStep = PickupStep.Press;
                    _pickupStepAt = now;
                }
                else if (now - _pickupAimStartedAt > PickupAimTimeoutMs)
                {
                    MissPickup(now);
                }

                break;
            }
            case PickupStep.Press:
            {
                // the button is held for one frame: a press and release in the same instant is not always seen by the game
                Input.LeftUp();
                _pickupMouseDown = false;
                var tries = _pickupTries.GetValueOrDefault(_pickupTarget);
                if (tries.FirstClickAt == 0) _pickupTries[_pickupTarget] = (now, tries.Misses);
                _pickupStep = PickupStep.Wait;
                _pickupStepAt = now;
                break;
            }
            case PickupStep.Wait:
            {
                // the next item as soon as this one is gone; a far one is clicked again while the character walks to it
                var stillThere = FindPickupEntry(_pickupTarget) != null;
                if (stillThere && now - _pickupStepAt < settings.ClickDelayMs.Value) break;
                if (stillThere && _pickupTries.TryGetValue(_pickupTarget, out var tries) && now - tries.FirstClickAt > PickupGiveUpMs)
                {
                    _pickupSkipped.Add(_pickupTarget);
                }

                NextPickup(now);
                break;
            }
        }

        if (_pickupRunning) DrawPickupStatus(hold);
    }

    private void StartPickup(long now)
    {
        _pickupRunning = true;
        _pickupStep = PickupStep.Choose;
        _pickupStepAt = 0;
        _pickupStartedAt = now;
        _pickupMovedCursor = false;
        _pickupCursorPutKnown = false;
        _pickupCursorBeforeKnown = NativeGetCursorPos(out _pickupCursorBefore);
        _pickupLeft = 0;
        _pickupRussian = UseRussianCaptions();
    }

    /// <summary>Esc, the mouse, the game window: in press mode the run ends; held, it waits until the key is let go.</summary>
    private void InterruptPickup(bool byHand)
    {
        _pickupWanted = false;
        if (Settings.PickupSettings.HoldToPick) _pickupBlockedUntilRelease = true;
        StopPickup(!byHand);
    }

    /// <summary>Lets the button go and ends the run; safe to call at any time, running or not.</summary>
    private void StopPickup(bool putCursorBack)
    {
        if (_pickupMouseDown)
        {
            _pickupMouseDown = false;
            Input.LeftUp();
        }

        if (_pickupRunning && putCursorBack && _pickupMovedCursor && _pickupCursorBeforeKnown && Settings.PickupSettings.ReturnCursor)
        {
            NativeSetCursorPos(_pickupCursorBefore.X, _pickupCursorBefore.Y);
        }

        _pickupRunning = false;
        _pickupStep = PickupStep.Choose;
        _pickupCursorPutKnown = false;
        _pickupMovedCursor = false;
    }

    /// <summary>A new area: no run goes on into it, and the items of the last one are forgotten.</summary>
    private void ResetPickupForArea()
    {
        _pickupWanted = false;
        StopPickup(false);
        _pickupTries.Clear();
        _pickupSkipped.Clear();
    }

    private void NextPickup(long now)
    {
        _pickupStep = PickupStep.Choose;
        _pickupStepAt = now;
    }

    /// <summary>The label could not be aimed at; after a few times the item is left.</summary>
    /// <remarks>
    /// An item clicked already is not judged by misses: the character walks to it and its label runs across the screen, so a
    /// click again often misses. It is left only when it still lies there after <see cref="PickupGiveUpMs"/>.
    /// </remarks>
    private void MissPickup(long now)
    {
        var tries = _pickupTries.GetValueOrDefault(_pickupTarget);
        if (tries.FirstClickAt != 0)
        {
            if (now - tries.FirstClickAt > PickupGiveUpMs) _pickupSkipped.Add(_pickupTarget);
        }
        else
        {
            tries.Misses++;
            _pickupTries[_pickupTarget] = tries;
            if (tries.Misses >= PickupMaxMisses) _pickupSkipped.Add(_pickupTarget);
        }

        _pickupStep = PickupStep.Choose;
        _pickupStepAt = now + 50;
    }

    private void AimAt(RectangleF labelRect, long now)
    {
        var window = GameController.Window.GetWindowRectangleTimeCache;
        var center = labelRect.Center;
        _pickupAimClient = new Vector2(center.X, center.Y);
        NativeSetCursorPos((int)(window.X + center.X), (int)(window.Y + center.Y));
        // a move of nothing: the game hears of the new position at once
        Input.MouseMove();
        _pickupCursorPutKnown = NativeGetCursorPos(out _pickupCursorPut);
        _pickupMovedCursor = true;
        _pickupStepAt = now;
    }

    private bool CursorTakenByHand()
    {
        if (!_pickupCursorPutKnown || !NativeGetCursorPos(out var current)) return false;
        return Math.Abs(current.X - _pickupCursorPut.X) > PickupHandMovedPx || Math.Abs(current.Y - _pickupCursorPut.Y) > PickupHandMovedPx;
    }

    /// <summary>Nothing hangs on the cursor: a click with an item held would drop it on the ground.</summary>
    private bool CursorIsFree() =>
        ReadOrDefault(() => GameController.IngameState.IngameUi.Cursor is not { } cursor || cursor.Action == MouseActionType.Free);

    private bool IsPickupTargeted(Entity world)
    {
        if (ReadOrDefault(() => world.TryGetComponent<Targetable>(out var targetable) && targetable.isTargeted)) return true;
        return ReadOrDefault(() => GameController.IngameState.IngameUi.ItemsOnGroundLabelElement.ItemOnHover is { Address: not 0 } hovered &&
                                   hovered.Address == world.Address);
    }

    /// <summary>The label of a ground entity, if it is still on the screen.</summary>
    private ItemOnGround FindPickupEntry(uint id)
    {
        foreach (var entry in _groundItems.Value)
        {
            if (entry.Type == GroundItemProcessingType.WorldItem && entry.ClientRect != null && entry.WorldEntity?.Id == id) return entry;
        }

        return null;
    }

    /// <summary>The nearest item worth picking up, and how many there are.</summary>
    private ItemOnGround ChoosePickupTarget(out int count)
    {
        count = 0;
        if (CollectedData == null) return null;
        var player = GameController.Player;
        if (player is not { IsValid: true }) return null;

        var settings = Settings.PickupSettings;
        var playerGrid = player.GridPosNum;
        var threshold = Threshold(settings.From);
        var range = settings.Range.Value;
        var window = GameController.Window.GetWindowRectangleTimeCache;
        var clickable = new RectangleF(PickupEdgeMargin, PickupEdgeMargin, window.Width - 2 * PickupEdgeMargin, window.Height - 2 * PickupEdgeMargin);
        var (leftPanel, rightPanel) = SidePanelRects();

        PickupInventory inventory = null;
        var inventoryRead = false;
        ItemOnGround best = null;
        var bestDistance = float.MaxValue;
        foreach (var entry in _groundItems.Value)
        {
            if (entry.Type != GroundItemProcessingType.WorldItem || entry.ClientRect is not { } rect || entry.WorldEntity is not { } world) continue;
            if (entry.Item.PriceData.MaxChaosValue < threshold) continue;
            if (_pickupSkipped.Contains(world.Id)) continue;

            var center = rect.Center;
            if (!clickable.Contains(center.X, center.Y) || leftPanel.Contains(center.X, center.Y) || rightPanel.Contains(center.X, center.Y)) continue;

            var distance = Vector2.Distance(playerGrid, world.GridPosNum);
            if (distance > range) continue;

            // the inventory is read only when there is something to pick up
            if (!inventoryRead)
            {
                inventory = ReadPickupInventory();
                inventoryRead = true;
            }

            if (inventory != null && !inventory.Fits(entry.Item, PickupItemSize(entry.Item))) continue;

            count++;
            if (distance < bestDistance)
            {
                best = entry;
                bestDistance = distance;
            }
        }

        return best;
    }

    private (int Width, int Height) PickupItemSize(CustomItem item)
    {
        var path = item.Path ?? "";
        if (_pickupItemSizes.TryGetValue(path, out var size)) return size;
        var baseType = ReadOrDefault(() => GameController.Files.BaseItemTypes.Translate(path));
        if (baseType == null) return (1, 1);
        size = (Math.Max(1, baseType.Width), Math.Max(1, baseType.Height));
        _pickupItemSizes[path] = size;
        return size;
    }

    /// <summary>The main inventory as cells taken or free; null when it cannot be read (then every item counts as fitting).</summary>
    private PickupInventory ReadPickupInventory()
    {
        try
        {
            var inventory = GameController.IngameState.ServerData.GetPlayerInventoryBySlot(InventorySlotE.MainInventory1);
            if (inventory == null) return null;
            int columns = inventory.Columns, rows = inventory.Rows;
            if (columns is <= 0 or > 64 || rows is <= 0 or > 64) return null;

            var slots = inventory.InventorySlotItems;
            var taken = new bool[columns, rows];
            foreach (var slot in slots)
            {
                if (slot == null) continue;
                for (var x = Math.Max(0, slot.PosX); x < Math.Min(columns, slot.PosX + slot.SizeX); x++)
                for (var y = Math.Max(0, slot.PosY); y < Math.Min(rows, slot.PosY + slot.SizeY); y++)
                {
                    taken[x, y] = true;
                }
            }

            return new PickupInventory(taken, columns, rows, slots);
        }
        catch
        {
            return null;
        }
    }

    private sealed class PickupInventory(bool[,] taken, int columns, int rows, IList<ServerInventory.InventSlotItem> slots)
    {
        public bool Fits(CustomItem item, (int Width, int Height) size) =>
            HasRoom(size.Width, size.Height) || item.CurrencyInfo.MaxStackSize > 1 && CanStackInto(item.Path);

        private bool HasRoom(int width, int height)
        {
            for (var x = 0; x + width <= columns; x++)
            for (var y = 0; y + height <= rows; y++)
            {
                if (IsFree(x, y, width, height)) return true;
            }

            return false;
        }

        private bool IsFree(int left, int top, int width, int height)
        {
            for (var x = left; x < left + width; x++)
            for (var y = top; y < top + height; y++)
            {
                if (taken[x, y]) return false;
            }

            return true;
        }

        /// <summary>A stack of the same kind with room left (read only when no cell is free).</summary>
        private bool CanStackInto(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                foreach (var slot in slots)
                {
                    if (slot?.Item is not { } entity || entity.Path != path) continue;
                    if (entity.TryGetComponent<Stack>(out var stack) && stack.Info != null && stack.Size < stack.Info.MaxStackSize) return true;
                }
            }
            catch
            {
                // an inventory read half way: the item is left for the next look
            }

            return false;
        }
    }

    /// <summary>A small line at the top of the screen while the pickup works, with how to stop it.</summary>
    private void DrawPickupStatus(bool hold)
    {
        var text = _pickupRussian
            ? hold ? $"Подбор: {_pickupLeft}" : $"Подбор: {_pickupLeft}, Esc - стоп"
            : hold ? $"Picking up: {_pickupLeft}" : $"Picking up: {_pickupLeft}, Esc to stop";
        var window = GameController.Window.GetWindowRectangleTimeCache;
        var drawList = ImGui.GetForegroundDrawList();
        var size = ImGui.CalcTextSize(text);
        var pos = new Vector2(MathF.Round((window.Width - size.X) / 2), 10);
        var style = Settings.StyleSettings;
        drawList.AddRectFilled(pos - new Vector2(10, 4), pos + size + new Vector2(10, 4), style.PanelBackgroundColor.Value.ToImgui(), 3);
        drawList.AddRect(pos - new Vector2(10, 4), pos + size + new Vector2(10, 4), style.PanelBorderColor.Value.ToImgui(), 3);
        drawList.AddText(pos, style.ValuableTextColor.Value.ToImgui(), text);
    }
}
