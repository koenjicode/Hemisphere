using System.Runtime.InteropServices;
using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;
using PolarisStructs.Unreal.CoreUObject;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Host-wide hooks behind <see cref="INavBar"/>, on the game's button help manager (one native singleton shared by
/// every screen).
/// <list type="bullet">
/// <item>Screens fill the manager with <c>{icon, text id}</c> entries; it sorts them and redraws its widget
/// (<c>OnClearHelp</c>, then <c>OnAddHelp(icon tag, text id)</c> per entry). After every redraw, plugin entries whose
/// check passes are sent to the widget the same way, so the game's own lists are never touched.</item>
/// <item>The manager has no screen id, so the context for those checks is tracked from how the bar was filled: a
/// preset by name or id, a list built by a known screen (only the main menu so far), or something else. Pushed and
/// popped states carry their context with them.</item>
/// <item>The entries drawn by the last redraw are kept for <see cref="IsShown"/>.</item>
/// <item>Entry text uses text ids <c>HEMI_NAV_&lt;id&gt;</c>, resolved through <see cref="MainMenuHooks"/>' text
/// lookup hook.</item>
/// </list>
/// Everything here runs on the game thread. Layouts are from static analysis of the game build with PE timestamp
/// 1794591136.
/// </summary>
internal sealed unsafe class NavBarHooks
{
    private const string TextIdPrefix = "HEMI_NAV_";

    // Button help manager.
    private const int EntriesOffset = 0x348; // std::vector<Entry>: the current entries
    private const int WidgetOffset = 0x3A0;  // TWeakObjectPtr<UPolarisUMGButtonHelp>
    private const int WidgetStateOffset = 0x3A8; // int: 0 = never shown, 1 = shown or fading in, 2 = faded out
    private const int SetEntriesListSlot = 0x58; // vtable, C varargs: (manager, count, icon, text id, icon, text id, ...)
    private const int DecideIcon = 1;
    private const int CancelIcon = 2;
    private const int SetVisibleSlot = 0x28; // vtable: (manager, visible): plays the widget's in or out animation

    // Entry (0x28 bytes): int icon, then an MSVC std::string text id.
    private const int EntrySize = 0x28;
    private const int EntryText = 0x08;
    private const int StringSize = 0x10;     // relative to the string
    private const int StringCapacity = 0x18; // > 15 means the characters are on the heap

    private static readonly Dictionary<NavBarIcon, string> IconTags = new()
    {
        [NavBarIcon.Decide] = "{gui_decide}",
        [NavBarIcon.Cancel] = "{gui_cancel}",
        [NavBarIcon.DecideOrCancel] = "{gui_decide}/{gui_cancel}",
        [NavBarIcon.Use] = "{gui_use}",
        [NavBarIcon.Detail] = "{gui_detail}",
        [NavBarIcon.UseOrDetail] = "{gui_use}/{gui_detail}",
        [NavBarIcon.LeftOrRightBumper] = "{gui_lb}/{gui_rb}",
        [NavBarIcon.LeftAndRightBumper] = "{gui_lb}+{gui_rb}",
        [NavBarIcon.LeftBumper] = "{gui_lb}",
        [NavBarIcon.RightBumper] = "{gui_rb}",
        [NavBarIcon.LeftTrigger] = "{gui_lt}",
        [NavBarIcon.RightTrigger] = "{gui_rt}",
        [NavBarIcon.LeftOrRightTrigger] = "{gui_lt}/{gui_rt}",
        [NavBarIcon.Menu] = "{gui_menu}",
        [NavBarIcon.View] = "{gui_view}",
        [NavBarIcon.ViewAndDecide] = "{gui_view}+{gui_decide}",
        [NavBarIcon.ViewAndCancel] = "{gui_view}+{gui_cancel}",
        [NavBarIcon.ViewAndUse] = "{gui_view}+{gui_use}",
        [NavBarIcon.ViewAndDetail] = "{gui_view}+{gui_detail}",
        [NavBarIcon.ViewAndLeftBumper] = "{gui_view}+{gui_lb}",
        [NavBarIcon.ViewAndRightBumper] = "{gui_view}+{gui_rb}",
        [NavBarIcon.ViewAndMenu] = "{gui_view}+{gui_menu}",
        [NavBarIcon.ViewAndLeftStick] = "{gui_view}+{btn_LS}",
        [NavBarIcon.ViewAndRightStick] = "{gui_view}+{btn_RS}",
        [NavBarIcon.Up] = "{gui_up}",
        [NavBarIcon.Down] = "{gui_down}",
        [NavBarIcon.Left] = "{gui_left}",
        [NavBarIcon.Right] = "{gui_right}",
        [NavBarIcon.UpDown] = "{gui_up_down}",
        [NavBarIcon.LeftRight] = "{gui_left_right}",
        [NavBarIcon.AllDirections] = "{gui_all}",
        [NavBarIcon.LeftStick] = "{btn_LS}",
        [NavBarIcon.RightStick] = "{btn_RS}",
        [NavBarIcon.LeftStickButton] = "{gui_lsb}",
        [NavBarIcon.RightStickButton] = "{gui_rsb}",
        [NavBarIcon.ViewAndLeftTrigger] = "{gui_view}+{gui_lt}",
        [NavBarIcon.LeftOrRightStickButton] = "{gui_lsb}/{gui_rsb}",
        [NavBarIcon.ViewAndRightTrigger] = "{gui_view}+{gui_rt}",
    };

    [Function(CallingConventions.Microsoft)]
    public delegate void ManagerFn(nint manager);

    [Function(CallingConventions.Microsoft)]
    public delegate void SetEntriesFn(nint manager, nint entries);

    [Function(CallingConventions.Microsoft)]
    public delegate void SetByIdFn(nint manager, uint id);

    [Function(CallingConventions.Microsoft)]
    public delegate void SetByNameFn(nint manager, nint name);

    [Function(CallingConventions.Microsoft)]
    public delegate void AddEntryFn(nint manager, int icon, nint textId);

    [Function(CallingConventions.Microsoft)]
    public delegate void ScreenFn(nint controller);

    private readonly Lock _gate = new();
    private readonly SortedDictionary<int, NavBarEntry> _entries = [];
    private int _nextId = 1;

    private Hook<ManagerFn>? _refresh;
    private Hook<SetEntriesFn>? _setEntries;
    private Hook<SetByIdFn>? _setById;
    private Hook<SetByNameFn>? _setByName;
    private Hook<AddEntryFn>? _addEntry;
    private Hook<ManagerFn>? _pushState;
    private Hook<ManagerFn>? _popState;
    private Hook<ScreenFn>? _mainMenuUpdate;
    private delegate* unmanaged<nint, FString*, FString*, void> _onAddHelp;
    private delegate* unmanaged<nint, nint> _weakGet;
    private nint _manager; // address of the manager pointer variable (optional)

    // The manager and entries of the last redraw.
    private nint _lastManager;
    private NavBarEntry[] _shown = [];

    // Context tracking (game thread only).
    private record struct Context(NavBarScreen Screen, string? PresetName, uint? PresetId);

    private Context _context;
    private readonly Stack<Context> _pushed = [];
    private NavBarScreen _currentScreen; // set while a known screen's button help function runs
    private string? _pendingName;        // set while SetByName runs
    private uint? _pendingId;            // set while SetById runs
    private int _setDepth;               // > 0 while SetEntries runs

    /// <summary>True when entries can be shown on this game version.</summary>
    public bool IsInstalled { get; private set; }

    public void Install(GameAddresses addresses, MainMenuHooks text)
    {
        if (!addresses.TryGet(GameAddress.ButtonHelpRefresh, out var refresh)
            || !addresses.TryGet(GameAddress.ButtonHelpWidgetOnAddHelp, out var onAddHelp)
            || !addresses.TryGet(GameAddress.WeakObjectPtrGet, out var weakGet))
        {
            Logger.Warning("No navigation bar hooks: INavBar entries will not appear.");
            return;
        }

        _onAddHelp = (delegate* unmanaged<nint, FString*, FString*, void>)onAddHelp;
        _weakGet = (delegate* unmanaged<nint, nint>)weakGet;
        _refresh = Enable(new Hook<ManagerFn>(refresh, OnRefresh));
        text.AddTextSource(TextIdPrefix, ResolveText);
        IsInstalled = true;

        // Context: each is optional; without them ShowWhen sees less.
        if (addresses.TryGet(GameAddress.ButtonHelpSetEntries, out var setEntries)
            && addresses.TryGet(GameAddress.ButtonHelpAddEntry, out var addEntry))
        {
            _setEntries = Enable(new Hook<SetEntriesFn>(setEntries, OnSetEntries));
            _addEntry = Enable(new Hook<AddEntryFn>(addEntry, OnAddEntry));
        }

        if (addresses.TryGet(GameAddress.ButtonHelpSetById, out var setById))
        {
            _setById = Enable(new Hook<SetByIdFn>(setById, OnSetById));
        }

        if (addresses.TryGet(GameAddress.ButtonHelpSetByName, out var setByName))
        {
            _setByName = Enable(new Hook<SetByNameFn>(setByName, OnSetByName));
        }

        if (addresses.TryGet(GameAddress.ButtonHelpPushState, out var pushState)
            && addresses.TryGet(GameAddress.ButtonHelpPopState, out var popState))
        {
            _pushState = Enable(new Hook<ManagerFn>(pushState, OnPushState));
            _popState = Enable(new Hook<ManagerFn>(popState, OnPopState));
        }

        if (addresses.TryGet(GameAddress.ButtonHelpManager, out var manager))
        {
            _manager = manager;
        }

        if (addresses.TryGet(GameAddress.MainMenuUpdateButtonHelp, out var mainMenuUpdate))
        {
            _mainMenuUpdate = Enable(new Hook<ScreenFn>(mainMenuUpdate, OnMainMenuUpdate));
        }

        Logger.Info("Navigation bar hooks installed.");
    }

    private static Hook<T> Enable<T>(Hook<T> hook) where T : Delegate
    {
        hook.Enable();
        return hook;
    }

    public int AllocateId()
    {
        lock (_gate)
        {
            return _nextId++;
        }
    }

    public void Add(NavBarEntry entry)
    {
        lock (_gate)
        {
            _entries[entry.Id] = entry;
        }
    }

    /// <summary>True when <paramref name="entry"/> was drawn by the last redraw and the bar is visible.</summary>
    public bool IsShown(NavBarEntry entry)
    {
        var manager = _lastManager;
        return manager != 0
            && *(int*)(manager + WidgetStateOffset) == 1
            && Array.IndexOf(_shown, entry) >= 0;
    }

    public void Remove(NavBarEntry entry)
    {
        lock (_gate)
        {
            _entries.Remove(entry.Id);
        }
    }

    /// <summary>Shows one of the game's presets until <see cref="PopPreset"/>. Game thread only.</summary>
    /// <returns>False when the bar can't be changed on this game version.</returns>
    public bool PushPreset(string name)
    {
        if (_setByName is null || !Push())
        {
            return false;
        }

        var manager = *(nint*)_manager;
        var text = Marshal.StringToHGlobalAnsi(name);
        try
        {
            OnSetByName(manager, text);
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }

        return true;
    }

    /// <summary>The same with a preset whose name is not known.</summary>
    public bool PushPreset(uint id)
    {
        if (_setById is null || !Push())
        {
            return false;
        }

        OnSetById(*(nint*)_manager, id);
        return true;
    }

    /// <summary>As <see cref="PushPreset(string)"/>, with <see cref="ShowConfirmAndBack"/>.</summary>
    public bool PushConfirmAndBack()
    {
        if (!Push())
        {
            return false;
        }

        ShowConfirmAndBack();
        return true;
    }

    /// <summary>Shows the select and back buttons, as the game's simple dialogs do. Game thread only.</summary>
    public void ShowConfirmAndBack()
    {
        var manager = _manager == 0 ? 0 : *(nint*)_manager;
        if (manager == 0)
        {
            return;
        }

        fixed (byte* decide = "TEXT_000_UI_COMMON_GUIDE_DECIDE_001\0"u8, cancel = "TEXT_000_UI_COMMON_GUIDE_CANCEL_001\0"u8)
        {
            ((delegate* unmanaged<nint, int, int, byte*, int, byte*, void>)(*(nint*)(*(nint*)manager + SetEntriesListSlot)))(
                manager, 2, DecideIcon, decide, CancelIcon, cancel); // copies the texts
        }
    }

    /// <summary>Remembers what the bar shows and whether it is visible, for game code that changes it, until
    /// <see cref="PopPreset"/>. Game thread only.</summary>
    /// <returns>False when the bar can't be changed on this game version.</returns>
    public bool Push()
    {
        var manager = _manager == 0 ? 0 : *(nint*)_manager;
        if (manager == 0 || _pushState is null || _popState is null)
        {
            return false;
        }

        OnPushState(manager);
        return true;
    }

    /// <summary>Goes back to what the bar showed before <see cref="PushPreset(string)"/> or <see cref="Push"/>. Game thread only.</summary>
    public void PopPreset()
    {
        var manager = *(nint*)_manager;
        if (manager != 0)
        {
            OnPopState(manager);
        }
    }

    /// <summary>Changes the preset without remembering the one before, for the current <see cref="Push"/>. Game thread only.</summary>
    public void ShowPreset(string name)
    {
        var manager = _manager == 0 ? 0 : *(nint*)_manager;
        if (manager == 0 || _setByName is null)
        {
            return;
        }

        var text = Marshal.StringToHGlobalAnsi(name);
        try
        {
            OnSetByName(manager, text);
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    /// <summary>Fades the bar in or out, as the game does around its own screens. The game only plays the animation when
    /// this changes something. Game thread only.</summary>
    /// <returns>True when the bar was on screen before the call.</returns>
    public bool SetVisible(bool isVisible)
    {
        var manager = _manager == 0 ? 0 : *(nint*)_manager;
        if (manager == 0)
        {
            return false;
        }

        var wasShown = *(int*)(manager + WidgetStateOffset) == 1;
        ((delegate* unmanaged<nint, byte, void>)(*(nint*)(*(nint*)manager + SetVisibleSlot)))(manager, isVisible ? (byte)1 : (byte)0);
        return wasShown;
    }

    /// <summary>Whether the bar's widget is playing an animation, such as its fade. Game thread only.</summary>
    public bool IsAnimating()
    {
        var manager = _manager == 0 ? 0 : *(nint*)_manager;
        var widget = manager == 0 || _weakGet == null ? 0 : _weakGet(manager + WidgetOffset);
        return widget != 0
            && (bool)UnrealReflection.Call((UObject*)widget, "IsAnyAnimationPlaying", [], typeof(bool))!;
    }

    private string? ResolveText(int id)
    {
        lock (_gate)
        {
            return _entries.GetValueOrDefault(id)?.Text.Resolve();
        }
    }

    private void OnSetEntries(nint manager, nint entries)
    {
        _context = new Context(
            _currentScreen,
            _pendingId is null ? null : _pendingName,
            _pendingId);
        _setDepth++;
        try
        {
            _setEntries!.Original(manager, entries);
        }
        finally
        {
            _setDepth--;
        }
    }

    private void OnAddEntry(nint manager, int icon, nint textId)
    {
        // Outside SetEntries: a screen listing its prompts directly (SetEntriesV), so no preset applies.
        if (_setDepth == 0)
        {
            _context = new Context(_currentScreen, null, null);
        }

        _addEntry!.Original(manager, icon, textId);
    }

    private void OnSetById(nint manager, uint id)
    {
        var previous = _pendingId;
        _pendingId = id;
        try
        {
            _setById!.Original(manager, id);
        }
        finally
        {
            _pendingId = previous;
        }
    }

    private void OnSetByName(nint manager, nint name)
    {
        var previous = _pendingName;
        _pendingName = name == 0 ? null : Marshal.PtrToStringAnsi(name);
        try
        {
            _setByName!.Original(manager, name);
        }
        finally
        {
            _pendingName = previous;
        }
    }

    private void OnPushState(nint manager)
    {
        _pushed.Push(_context);
        _pushState!.Original(manager);
    }

    private void OnPopState(nint manager)
    {
        _popState!.Original(manager);
        if (_pushed.TryPop(out var context))
        {
            _context = context;
        }
    }

    private void OnMainMenuUpdate(nint controller)
    {
        var previous = _currentScreen;
        _currentScreen = NavBarScreen.MainMenu;
        try
        {
            _mainMenuUpdate!.Original(controller);
        }
        finally
        {
            _currentScreen = previous;
        }
    }

    private void OnRefresh(nint manager)
    {
        _refresh!.Original(manager);

        try
        {
            AddEntries(manager);
        }
        catch (Exception ex)
        {
            Logger.Error("Adding entries to the navigation bar failed.", ex);
        }
    }

    private void AddEntries(nint manager)
    {
        NavBarEntry[] entries;
        lock (_gate)
        {
            if (_entries.Count == 0)
            {
                return;
            }

            entries = [.. _entries.Values];
        }

        _lastManager = manager;
        _shown = [];
        var widget = _weakGet(manager + WidgetOffset);
        if (widget == 0)
        {
            return;
        }

        var shown = new List<NavBarEntry>();
        var context = new NavBarContext(_context.Screen, _context.PresetName, _context.PresetId, ReadGameEntries(manager));
        foreach (var entry in entries)
        {
            if (!entry.Visible || !IconTags.TryGetValue(entry.Icon, out var tag) || !ShouldShow(entry, context))
            {
                continue;
            }

            Send(widget, tag, $"{TextIdPrefix}{entry.Id}");
            shown.Add(entry);
        }

        _shown = [.. shown];
    }

    private static bool ShouldShow(NavBarEntry entry, NavBarContext context)
    {
        var check = entry.ShowWhen;
        if (check is null)
        {
            return true;
        }

        try
        {
            return check(context);
        }
        catch (Exception ex)
        {
            entry.Log.Error($"ShowWhen check of navigation bar entry '{entry.Text}' threw.", ex);
            return false;
        }
    }

    /// <summary>Calls the widget's <c>OnAddHelp(icon, text)</c> event the way the game does; it copies both strings.</summary>
    private void Send(nint widget, string icon, string text)
    {
        fixed (char* iconChars = icon)
        fixed (char* textChars = text)
        {
            var iconString = new FString { Data = iconChars, Num = icon.Length + 1, Max = icon.Length + 1 };
            var textString = new FString { Data = textChars, Num = text.Length + 1, Max = text.Length + 1 };
            _onAddHelp(widget, &iconString, &textString);
        }
    }

    private static NavBarGameEntry[] ReadGameEntries(nint manager)
    {
        var first = *(nint*)(manager + EntriesOffset);
        var last = *(nint*)(manager + EntriesOffset + 8);
        var count = (int)((last - first) / EntrySize);
        if (first == 0 || count <= 0 || count > 256)
        {
            return [];
        }

        var result = new NavBarGameEntry[count];
        for (var i = 0; i < count; i++)
        {
            var entry = first + i * EntrySize;
            var text = entry + EntryText;
            var size = *(long*)(text + StringSize);
            var chars = *(ulong*)(text + StringCapacity) > 15 ? *(nint*)text : text;
            result[i] = new NavBarGameEntry(
                (NavBarIcon)(*(int*)entry),
                size is > 0 and < 1024 ? Marshal.PtrToStringAnsi(chars, (int)size) : "");
        }

        return result;
    }

    /// <summary>UE's FString: a TArray of UTF-16 characters, Num counting the terminator.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FString
    {
        public char* Data;
        public int Num;
        public int Max;
    }
}
