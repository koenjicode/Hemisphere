using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;
using PolarisStructs.Unreal.Core;
using PolarisStructs.Unreal.CoreUObject;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// List rows (<see cref="OptionListOptions"/>): a <c>sub_window</c> row whose value is picked from the page widget's popup list,
/// as Graphics Settings does for Resolution (3.03: open +5EC3780, while open +5EC64F0). Here the steps run from the tick
/// through the page widget's Blueprint functions (<c>ClearSubWindowItem</c>, <c>AddSubWindowItem</c>, <c>OpenSubWindow</c>,
/// <c>SelectSubWindowOption</c>, <c>DecideSubWindowOption</c>, <c>CloseSubWindow</c>, and <c>SubWindowOpened</c> /
/// <c>SubWindowClosed</c> to wait for the animations), with the game's sounds, while the page's screen is held still.
/// Mouse hovers and picks in the popup come through the page's two popup callbacks, which are hooked.
/// </summary>
internal sealed unsafe partial class OptionsMenuHooks
{
    private const int ListAnimationTicks = 120; // longest wait for the popup's open or close animation

    private enum ListPhase
    {
        Opening,
        Open,
        Closing,
    }

    /// <summary>The popup list of a list row, while it is on screen. Game thread.</summary>
    private sealed class ListPopup
    {
        public required Session Session { get; init; }
        public required Row Row { get; init; }
        public required int WidgetIndex { get; init; }
        public required int Count { get; init; }
        public int Cursor { get; set; }
        public int Picked { get; set; } = -1;
        public ListPhase Phase { get; set; }
        public long PhaseTick { get; set; }
        public nint Fiber { get; init; }
    }

    private ListPopup? _list;
    private uint _listHeldBefore;
    private Hook<ForwardFn>? _subDecideForward;
    private Hook<ForwardFn>? _subSelectForward;

    private void InstallLists(GameAddresses addresses)
    {
        if (!addresses.TryGet(GameAddress.OptionsPageSubDecideForward, out var decide)
            || !addresses.TryGet(GameAddress.OptionsPageSubSelectForward, out var select))
        {
            Logger.Warning("No popup list callbacks on this game version: list rows in the Options menu work with the pad only.");
            return;
        }

        _subDecideForward = new Hook<ForwardFn>(decide, OnSubDecideForward);
        _subSelectForward = new Hook<ForwardFn>(select, OnSubSelectForward);
        _subDecideForward.Enable();
        _subSelectForward.Enable();
    }

    /// <summary>Calls the list row's <see cref="OptionListOptions.GetValues"/> and keeps its entries; the value becomes the
    /// given <see cref="OptionListValues.Selected"/>, else stays (within the entries). False when the plugin gave nothing.</summary>
    private static bool ReadListValues(Row row, IPluginLog log)
    {
        if (row.Options is not OptionListOptions list)
        {
            return false;
        }

        OptionListValues? values;
        try
        {
            values = list.GetValues();
        }
        catch (Exception ex)
        {
            log.Error($"Options list '{list.Label}' GetValues failed.", ex);
            return false;
        }

        if (values?.Values is not { Count: > 0 } entries)
        {
            log.Warning($"Options list '{list.Label}' GetValues gave no entries.");
            return false;
        }

        row.ListValues = [.. entries];
        row.Value = Math.Clamp(values.Selected ?? row.Value, 0, entries.Count - 1);
        return true;
    }

    /// <summary>After the page is built: the entries and current value, read again, shown on the row.</summary>
    private void RefreshList(Session session, Row row, int widgetIndex)
    {
        if (!IsOpen(session) || row.Removed)
        {
            return;
        }

        lock (_gate)
        {
            if (!ReadListValues(row, row.Log))
            {
                return;
            }
        }

        ShowValue(session, row, widgetIndex);
    }

    /// <summary>The row was chosen: reads the entries, fills the popup and opens it on the current entry.</summary>
    private void OpenList(Session session, Row row, int widgetIndex)
    {
        if (!IsOpen(session) || _list is not null || session.Busy || row.Removed || !row.Enabled || _widgets is null)
        {
            return;
        }

        lock (_gate)
        {
            if (!ReadListValues(row, row.Log))
            {
                return;
            }
        }

        ShowValue(session, row, widgetIndex); // the entries may have changed since the page was built

        var widget = (UObject*)session.Widget;
        MusicPlayer.PlaySoundEffect(DecideSound);
        _widgets.Call(widget, "ClearSubWindowItem", null);
        foreach (var entry in row.ListValues)
        {
            AddListEntry(widget, entry.Resolve() ?? "");
        }

        var index = widgetIndex;
        _widgets.Call(widget, "OpenSubWindow", &index);

        var fiber = session.Fiber;
        if (fiber != 0)
        {
            _modal!.Block(fiber); // the screen stays still while the list is open, as Graphics Settings' does
        }

        _list = new ListPopup
        {
            Session = session,
            Row = row,
            WidgetIndex = widgetIndex,
            Count = row.ListValues.Count,
            Cursor = row.Value,
            Phase = ListPhase.Opening,
            PhaseTick = _tick,
            Fiber = fiber,
        };
    }

    private void AddListEntry(UObject* widget, string text)
    {
        var chars = Marshal.StringToHGlobalUni(text);
        try
        {
            var parameter = new FString();
            parameter.Chars.Data = (char*)chars;
            parameter.Chars.Num = text.Length + 1;
            parameter.Chars.Max = text.Length + 1;
            _widgets!.Call(widget, "AddSubWindowItem", &parameter);
        }
        finally
        {
            Marshal.FreeHGlobal(chars);
        }
    }

    /// <summary>Runs the open popup from the tick: waits for its animations, and takes the pad while it is open.</summary>
    private void DriveList()
    {
        if (_list is not { } list)
        {
            return;
        }

        if (!IsOpen(list.Session))
        {
            CloseListNow();
            return;
        }

        var widget = (UObject*)list.Session.Widget;
        var waited = _tick - list.PhaseTick;
        switch (list.Phase)
        {
            case ListPhase.Opening:
                if (_widgets!.CallBool(widget, "SubWindowOpened") || waited > ListAnimationTicks)
                {
                    list.Phase = ListPhase.Open;
                    _listHeldBefore = (uint)_pad!.ReadNow().Held;
                    list.PhaseTick = _tick;
                    SelectListEntry(list, list.Cursor, playSound: true);
                }

                return;

            case ListPhase.Closing:
                if (_widgets!.CallBool(widget, "SubWindowClosed") || waited > ListAnimationTicks)
                {
                    FinishList(list);
                }

                return;
        }

        var pad = _pad!.ReadNow();
        var repeat = (uint)pad.Repeated;
        var pressed = (uint)pad.Pressed;
        const uint up = (uint)PadButtons.Up, down = (uint)PadButtons.Down;
        var heldBefore = _listHeldBefore; // a direction already held on the tick before is a repeat, not a fresh press
        _listHeldBefore = (uint)pad.Held;
        var decide = (uint)_pad.Decide;
        var cancel = decide == (uint)PadButtons.FaceRight ? (uint)PadButtons.FaceBottom : (uint)PadButtons.FaceRight;

        if ((pressed & cancel) != 0 || _pad.IsMouseBack)
        {
            MusicPlayer.PlaySoundEffect(CancelSound);
            BeginClosingList(list);
        }
        else if ((pressed & decide) != 0)
        {
            PickListEntry(list, list.Cursor);
        }
        else if ((repeat & (up | down)) != 0 && list.Count > 1)
        {
            // Holding stops at the first and last entry; a fresh press there goes round, as the game's lists do.
            var step = (repeat & up) != 0 ? -1 : 1;
            var next = list.Cursor + step;
            if (next < 0 || next >= list.Count)
            {
                if ((heldBefore & (up | down)) != 0)
                {
                    return;
                }

                next = (next + list.Count) % list.Count;
            }

            SelectListEntry(list, next, playSound: true);
        }
    }

    private void SelectListEntry(ListPopup list, int index, bool playSound)
    {
        list.Cursor = Math.Clamp(index, 0, list.Count - 1);
        var cursor = list.Cursor;
        _widgets!.Call((UObject*)list.Session.Widget, "SelectSubWindowOption", &cursor);
        if (playSound)
        {
            MusicPlayer.PlaySoundEffect(ValueChangeSound);
        }
    }

    private void PickListEntry(ListPopup list, int index)
    {
        if (list.Phase != ListPhase.Open || index < 0 || index >= list.Count)
        {
            return;
        }

        list.Cursor = index;
        list.Picked = index;
        MusicPlayer.PlaySoundEffect(DecideSound);
        var picked = index;
        _widgets!.Call((UObject*)list.Session.Widget, "DecideSubWindowOption", &picked);
        BeginClosingList(list);
    }

    private void BeginClosingList(ListPopup list)
    {
        var row = list.WidgetIndex;
        _widgets!.Call((UObject*)list.Session.Widget, "CloseSubWindow", &row);
        list.Phase = ListPhase.Closing;
        list.PhaseTick = _tick;
    }

    /// <summary>The popup has closed: back on the row, with the picked entry as its value.</summary>
    private void FinishList(ListPopup list)
    {
        _list = null;
        if (list.Fiber != 0)
        {
            _modal!.Unblock(list.Fiber);
        }

        var session = list.Session;
        var row = list.Row;
        Enter(session, row, list.WidgetIndex, playSound: true);
        if (list.Picked < 0 || row.Removed)
        {
            return;
        }

        lock (_gate)
        {
            if (row.Value == list.Picked)
            {
                return;
            }

            row.Value = list.Picked;
        }

        ShowValue(session, row, list.WidgetIndex);
        Raise(session, row, list.Picked);
    }

    /// <summary>Drops the popup at once (its page went away, or driving it failed).</summary>
    private void CloseListNow()
    {
        if (_list is not { } list)
        {
            return;
        }

        _list = null;
        if (list.Fiber != 0)
        {
            _modal!.Unblock(list.Fiber);
        }
    }

    // ---- Mouse, from the popup's callbacks (inside the game's code: only record) ----

    private nint OnSubDecideForward(nint closure, int* index)
    {
        if (_list is { } list && index != null && SessionOfClosure(closure) == list.Session)
        {
            var picked = *index;
            _actions.Enqueue(() =>
            {
                if (_list == list)
                {
                    PickListEntry(list, picked);
                }
            });
            return 0;
        }

        return _subDecideForward!.Original(closure, index);
    }

    private nint OnSubSelectForward(nint closure, int* index)
    {
        if (_list is { } list && index != null && SessionOfClosure(closure) == list.Session)
        {
            var hovered = *index;
            if (hovered != list.Cursor)
            {
                list.Cursor = Math.Clamp(hovered, 0, list.Count - 1); // set now, so the widget's echo of the select below is ignored
                _actions.Enqueue(() =>
                {
                    if (_list == list && list.Phase == ListPhase.Open)
                    {
                        SelectListEntry(list, list.Cursor, playSound: true);
                    }
                });
            }

            return 0;
        }

        return _subSelectForward!.Original(closure, index);
    }
}
