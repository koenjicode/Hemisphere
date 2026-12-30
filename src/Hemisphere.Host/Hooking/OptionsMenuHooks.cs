using System.Runtime.InteropServices;
using System.Text;
using Hemisphere.Data;
using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;
using Hemisphere.UI;
using Hemisphere.Utility;
using PolarisStructs.Tekken.Data;
using PolarisStructs.Unreal.Core;
using PolarisStructs.Unreal.CoreUObject;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Host-wide side of <see cref="IOptionsMenu"/>: plugin rows on the game's Options pages.
/// <list type="bullet">
/// <item>Every settings page is a native page window (one class) drawing into one widget class,
/// <c>UPolarisUMGOptionSettings</c>. <c>OptionsPage_Build</c> copies the page's rows from table 0x42 into the window's
/// row list (+0x158, 0x68 bytes a row) and adds each one to the widget with <c>AddOptionItem</c>, in the same order.</item>
/// <item>The screen behind a page (one native class per page) knows its rows by position: it keeps its own cursor, moves
/// it with the pad over a fixed number of rows, and sets values and greys rows out by position. So plugin rows exist only
/// in the widget. The window and the screen keep counting game rows, and every call that crosses between window and
/// widget is translated: game position to widget position on the way in (<c>Select</c>, <c>SetValue</c>,
/// <c>SetInvalidFlag</c>), widget position to game position on the way out (the decide, cursor and value change
/// callbacks, which the widget calls for mouse input).</item>
/// <item>Hidden game rows are not added to the widget. When the screen's cursor lands on one, the next menu pad read gets
/// the same direction again, so the cursor goes on to the next row.</item>
/// <item>Pad input on plugin rows: the screen never moves its cursor there, so Hemisphere does. Menu pad reads go through
/// <see cref="ModalHooks.MenuPadFilter"/>: when the screen's cursor is next to plugin rows and the player moves towards
/// them, or while the cursor is on one, the directions and decide are taken out of what the screen reads and Hemisphere
/// moves the widget's cursor itself. Leaving the plugin rows calls the screen's own cursor handler with the game row (as a
/// mouse hover does), so the screen's cursor follows.</item>
/// <item>Hooks only record what happened; widget calls and plugin handlers run on the next engine tick, outside the
/// game's fibers.</item>
/// </list>
/// Layouts are from static analysis of the 3.03 build, checked against the build with PE timestamp 1794591136.
/// </summary>
internal sealed unsafe partial class OptionsMenuHooks
{
    private const string TextIdPrefix = "HEMI_OPT_";
    private const int OptionsTableId = 0x42;
    private const uint RestoreDefaultRowId = 0xB1F00A39;

    // Page window.
    private const int PagePageId = 0x08;        // uint: page id in table 0x42
    private const int PageUsesOtherSource = 0x0C; // bool: rows come from somewhere else than the table lookup
    private const int PageDecideHandler = 0x50; // std::function impl pointer, called (impl, const int* index)
    private const int PageSelectHandler = 0x90;
    private const int ValueChangeSound = 0x111; // what the Options screens play on left/right (and on cursor moves)
    private const int DecideSound = 0x2AAB;     // the UI select sound the game's dialogs play on a pick (3.03 +5E8380B)
    private const int PageRows = 0x158;         // std::vector of table rows (OptionsItemRow, 0x68 bytes)
    private const int RowSize = 0x68;
    private const int StdFunctionCall = 0x10;   // vtable slot of std::function's impl: call(impl, args...)

    // UPolarisUMGOptionSettings::FOptionItemDesc.
    [StructLayout(LayoutKind.Explicit, Size = 0x30)]
    private struct OptionItemDesc
    {
        [FieldOffset(0x00)] public FName Type;
        [FieldOffset(0x08)] public FString Menu;
        [FieldOffset(0x18)] public FString ValueText;
        [FieldOffset(0x28)] public int Value;
        [FieldOffset(0x2C)] public byte TextIdValue;
    }

    [Function(CallingConventions.Microsoft)]
    public delegate void BuildFn(nint pageImpl);

    [Function(CallingConventions.Microsoft)]
    public delegate nint DestroyFn(nint page, uint flags);

    [Function(CallingConventions.Microsoft)]
    public delegate void PageIndexFn(nint page, int index);

    [Function(CallingConventions.Microsoft)]
    public delegate void AddItemFn(nint widget, nint desc, int valueCount);

    [Function(CallingConventions.Microsoft)]
    public delegate void SetValueFn(nint widget, int index, nint desc);

    [Function(CallingConventions.Microsoft)]
    public delegate void SelectFn(nint widget, int index);

    [Function(CallingConventions.Microsoft)]
    public delegate void SetInvalidFn(nint widget, int index, byte invalid);

    [Function(CallingConventions.Microsoft)]
    public delegate nint ForwardFn(nint closure, int* index);

    [Function(CallingConventions.Microsoft)]
    public delegate nint AllowFn(nint closure, int* index, int* step);

    [Function(CallingConventions.Microsoft)]
    public delegate void SoundScreenUpdateFn(nint screen, nint context, nint moved, nint changed, nint decided, nint closed);

    // Pad manager: the menu slot's pressed bits (slot 3 of 0xC4 bytes from +0x3B0, pressed at +8 in a slot).
    private const int MenuPressedBits = 0x3B8 + 3 * 0xC4;

    /// <summary>A plugin row, host side.</summary>
    internal sealed class Row
    {
        public required int Id { get; init; }
        public required string PageKey { get; init; }
        public required OptionRowOptions Options { get; init; }
        public required IPluginLog Log { get; init; }

        /// <summary>The plugin folder that added the row (null for Hemisphere's own rows), so its rows on an open page can
        /// be disabled when that plugin unloads.</summary>
        public string? Owner { get; init; }

        public int Value { get; set; }
        public bool Enabled { get; set; } = true;

        /// <summary>For a list row, the entries from the last <see cref="OptionListOptions.GetValues"/>.</summary>
        public IReadOnlyList<HemisphereText> ListValues { get; set; } = [];
        public bool Removed { get; set; }

        /// <summary>Lowest value: 1 for a gauge of 10 steps (shown 1 to 10, as the game's), else 0.</summary>
        public int MinValue => Options is OptionGaugeOptions { Steps: 10 } ? 1 : 0;

        public int MaxValue => MinValue + Math.Max(1, ValueCount) - 1;

        public int ValueCount => Options switch
        {
            OptionSelectionOptions s => s.Values.Count,
            OptionGaugeOptions g => g.Steps,
            OptionListOptions => ListValues.Count,
            _ => 1,
        };

        public int DefaultValue => Options switch
        {
            OptionSelectionOptions s => s.DefaultValue,
            OptionGaugeOptions g => g.DefaultValue,
            OptionListOptions l => l.DefaultValue,
            _ => 0,
        };

        public bool HasValue => Options is not OptionButtonOptions;
    }

    /// <summary>A hidden game row.</summary>
    internal sealed record Hidden(string PageKey, string RowKey);

    /// <summary>One widget row: a game row (by its position among the game's rows) or a plugin row.</summary>
    private readonly record struct Slot(int GameIndex, Row? Row);

    /// <summary>An Options page window on screen.</summary>
    private sealed class Session
    {
        public required nint Page { get; init; }
        public required string TitleKey { get; init; }

        /// <summary>For a plugin page (opened from the top list), the page; its rows are all plugin rows.</summary>
        public PluginPage? PluginPage { get; init; }

        /// <summary>A plugin page has been shown its first row, button help and Opened event.</summary>
        public bool PluginPageStarted { get; set; }
        public nint Widget { get; set; }
        public List<Row> Rows { get; } = [];
        public List<Hidden> Hides { get; } = [];
        public List<Slot> Slots { get; } = [];
        public List<int> GameToWidget { get; } = []; // -1 for hidden game rows
        public HashSet<Row> Placed { get; } = [];
        public int LastGameIndex { get; set; } = -1;
        public bool InZone { get; set; }
        public int ZoneIndex { get; set; } = -1;
        public bool Busy { get; set; }
        public bool Started { get; set; } // the screen has placed its cursor once
        public nint Fiber { get; set; } // the screen's, seen when it moves the cursor; 0 until then
        public long RestorePressedTick { get; set; } = -1;

        public bool HasPluginRows => Rows.Count != 0;

        public int WidgetIndexOf(int gameIndex) =>
            gameIndex >= 0 && gameIndex < GameToWidget.Count ? GameToWidget[gameIndex] : gameIndex;

        public Slot? SlotAt(int widgetIndex) =>
            widgetIndex >= 0 && widgetIndex < Slots.Count ? Slots[widgetIndex] : null;
    }

    private readonly Lock _gate = new();
    private List<Row> _rows = [];
    private List<Hidden> _hides = [];
    private readonly Dictionary<int, HemisphereText?> _texts = []; // HEMI_OPT_<n>: label 2*id, description 2*id+1
    private int _nextRowId = 1;

    // Game thread only.
    private readonly Dictionary<nint, Session> _byPage = [];
    private readonly Dictionary<nint, Session> _byWidget = [];
    private readonly List<Session> _stack = [];
    private Session? _building;
    private readonly Queue<Action> _actions = new();
    private long _tick;
    private long _decidedTick = -1;
    private uint _strip;
    private uint _inject;
    private uint _pendingInject;
    private uint _lastDirection = (uint)PadButtons.Down;
    private bool _loggedStep;

    private Hook<BuildFn>? _build;
    private Hook<DestroyFn>? _destroy;
    private Hook<AddItemFn>? _addItem;
    private Hook<SetValueFn>? _setValue;
    private Hook<SelectFn>? _select;
    private Hook<SetInvalidFn>? _setInvalid;
    private Hook<ForwardFn>? _decideForward;
    private Hook<ForwardFn>? _selectForward;
    private Hook<AllowFn>? _allowForward;
    private Hook<SoundScreenUpdateFn>? _soundScreenUpdate;
    private nint _padManager; // address of the pad manager pointer variable
    private delegate* unmanaged<nint, int, void> _pageSelect;
    private nint _descriptionBar; // address of the bar's pointer variable
    private PadReader? _pad;
    private ModalHooks? _modal;
    private WidgetStore? _widgets;
    private Framework.Framework? _framework;
    private FName _typeSelect, _typeVolume, _typeVolume10, _typeButton, _typeSubWindow;
    private bool _namesMade;

    public bool IsInstalled { get; private set; }

    /// <summary>An Options page closed, by its title key. Raised on the game thread, on the update after the game
    /// destroyed the page.</summary>
    public event Action<string>? PageClosed;

    public void Install(GameAddresses addresses, MainMenuHooks text, ModalHooks modal, PadReader pad, WidgetStore widgets, NavBarHooks navBar, Framework.Framework framework)
    {
        _navBar = navBar;
        string[] needed =
        [
            GameAddress.OptionsPageBuild, GameAddress.OptionsPageDestroy, GameAddress.OptionsPageSelect,
            GameAddress.OptionsWidgetAddItem, GameAddress.OptionsWidgetSetValue, GameAddress.OptionsWidgetSelect,
            GameAddress.OptionsWidgetSetInvalid, GameAddress.OptionsPageDecideForward, GameAddress.OptionsPageSelectForward,
            GameAddress.OptionsPageAllowForward, GameAddress.OptionsDescriptionBar,
        ];
        foreach (var name in needed)
        {
            if (!addresses.TryGet(name, out _))
            {
                Logger.Warning($"No {name} on this game version: IOptionsMenu will not add rows to the Options menu.");
                return;
            }
        }

        if (!modal.IsMenuPadHooked || !pad.IsInstalled)
        {
            Logger.Warning("No menu pad hooks: IOptionsMenu will not add rows to the Options menu.");
            return;
        }

        _pad = pad;
        _modal = modal;
        _framework = framework;
        _pageSelect = (delegate* unmanaged<nint, int, void>)addresses[GameAddress.OptionsPageSelect];
        _descriptionBar = addresses[GameAddress.OptionsDescriptionBar];
        text.AddTextSource(TextIdPrefix, ResolveText);

        _build = new Hook<BuildFn>(addresses[GameAddress.OptionsPageBuild], OnBuild);
        _destroy = new Hook<DestroyFn>(addresses[GameAddress.OptionsPageDestroy], OnDestroy);
        _addItem = new Hook<AddItemFn>(addresses[GameAddress.OptionsWidgetAddItem], OnAddItem);
        _setValue = new Hook<SetValueFn>(addresses[GameAddress.OptionsWidgetSetValue], OnSetValue);
        _select = new Hook<SelectFn>(addresses[GameAddress.OptionsWidgetSelect], OnSelect);
        _setInvalid = new Hook<SetInvalidFn>(addresses[GameAddress.OptionsWidgetSetInvalid], OnSetInvalid);
        _decideForward = new Hook<ForwardFn>(addresses[GameAddress.OptionsPageDecideForward], OnDecideForward);
        _selectForward = new Hook<ForwardFn>(addresses[GameAddress.OptionsPageSelectForward], OnSelectForward);
        _allowForward = new Hook<AllowFn>(addresses[GameAddress.OptionsPageAllowForward], OnAllowForward);
        _build.Enable();
        _destroy.Enable();
        _addItem.Enable();
        _setValue.Enable();
        _select.Enable();
        _setInvalid.Enable();
        _decideForward.Enable();
        _selectForward.Enable();
        _allowForward.Enable();

        // The Sound Settings screens read the pad themselves, past the menu pad reads that FilterMenuPad sees.
        if (addresses.TryGet(GameAddress.OptionsSoundScreenUpdate, out var soundScreenUpdate)
            && addresses.TryGet(GameAddress.PadManager, out var padManager))
        {
            _padManager = padManager;
            _soundScreenUpdate = new Hook<SoundScreenUpdateFn>(soundScreenUpdate, OnSoundScreenUpdate);
            _soundScreenUpdate.Enable();
        }
        else
        {
            Logger.Warning($"No {GameAddress.OptionsSoundScreenUpdate} on this game version: plugin rows on Sound Settings "
                + "can only be reached with the mouse, and modals do not hold that page.");
        }

        _widgets = widgets;
        InstallLists(addresses);
        modal.MenuPadFilter = FilterMenuPad;
        modal.HideMenu = HideTopPage;
        framework.Update += OnUpdate;
        IsInstalled = true;
        InstallPages(addresses);
    }

    // ---- Registry (any thread) ----

    public Row AddRow(string pageKey, OptionRowOptions options, IPluginLog log, string? owner = null)
    {
        lock (_gate)
        {
            var row = new Row
            {
                Id = _nextRowId++,
                PageKey = pageKey,
                Options = options,
                Log = log,
                Owner = owner,
                Value = options switch
                {
                    OptionSelectionOptions s => Math.Clamp(s.Value, 0, s.Values.Count - 1),
                    OptionGaugeOptions g => Math.Clamp(g.Value, g.Steps == 10 ? 1 : 0, g.Steps == 10 ? 10 : g.Steps - 1),
                    _ => 0,
                },
            };
            if (options is OptionListOptions list)
            {
                row.Value = list.Value;
                ReadListValues(row, log);
            }

            _texts[row.Id * 2] = options.Label;
            _texts[row.Id * 2 + 1] = options.Description;
            _rows = [.. _rows, row];
            return row;
        }
    }

    public void RemoveRow(Row row)
    {
        lock (_gate)
        {
            row.Removed = true;
            _rows = _rows.Where(r => r != row).ToList();
        }
    }

    /// <summary>Raised on the game thread when a plugin unloads (hot reload) while an open page has its rows: the plugin
    /// folder and the page screen's fiber. Those rows stay on screen, greyed out and skipped, until the page is reopened.</summary>
    public event Action<string, nint>? PluginRowsDisabled;

    /// <summary>Called when <paramref name="owner"/>'s Options service is disposed (the plugin unloads), after its rows are
    /// removed: greys out its rows on every open page.</summary>
    public void OwnerUnloaded(string owner)
    {
        if (_framework is null)
        {
            return;
        }

        if (_framework.IsGameThread)
        {
            DisableRowsOf(owner);
        }
        else
        {
            _ = _framework.RunOnGameThread(() => DisableRowsOf(owner));
        }
    }

    private void DisableRowsOf(string owner)
    {
        foreach (var session in _stack.ToArray())
        {
            if (!IsOpen(session))
            {
                continue;
            }

            var found = false;
            for (var i = 0; i < session.Slots.Count; i++)
            {
                if (session.Slots[i].Row is { Removed: true } row && row.Owner == owner)
                {
                    _setInvalid!.Original(session.Widget, i, 1);
                    found = true;
                }
            }

            if (found)
            {
                Logger.Info($"Options page {session.TitleKey}: rows of plugins/{owner} disabled until the page is reopened.");
                PluginRowsDisabled?.Invoke(owner, session.Fiber);
            }
        }
    }

    /// <summary>How many rows of <paramref name="owner"/> are registered.</summary>
    public int CountRows(string owner)
    {
        lock (_gate)
        {
            return _rows.Count(r => r.Owner == owner);
        }
    }

    public Hidden AddHide(string pageKey, string rowKey)
    {
        lock (_gate)
        {
            var hidden = new Hidden(pageKey, rowKey);
            _hides = [.. _hides, hidden];
            return hidden;
        }
    }

    public void RemoveHide(Hidden hidden)
    {
        lock (_gate)
        {
            _hides = _hides.Where(h => !ReferenceEquals(h, hidden)).ToList();
        }
    }

    /// <summary>Greys a row out or back in; shows on the next tick when its page is open.</summary>
    public void SetEnabled(Row row, bool enabled)
    {
        lock (_gate)
        {
            if (row.Enabled == enabled)
            {
                return;
            }

            row.Enabled = enabled;
        }

        _framework?.RunOnGameThread(() => ShowEnabled(row));
    }

    /// <summary>Sets a row's value from the plugin; shows on the next tick when its page is open.</summary>
    public void SetValue(Row row, int value)
    {
        lock (_gate)
        {
            row.Value = Math.Clamp(value, row.MinValue, row.MaxValue);
        }

        _framework?.RunOnGameThread(() => ShowValue(row));
    }

    private string? ResolveText(int id)
    {
        HemisphereText? text;
        lock (_gate)
        {
            if (!_texts.TryGetValue(id, out text))
            {
                return null;
            }
        }

        return text.Resolve() ?? "";
    }

    private static string LabelKey(Row row) => TextIdPrefix + (row.Id * 2);

    private static string DescriptionKey(Row row) => TextIdPrefix + (row.Id * 2 + 1);

    // ---- Page build ----

    private void OnBuild(nint pageImpl)
    {
        Session? session = null;
        try
        {
            session = BeginBuild(pageImpl);
        }
        catch (Exception ex)
        {
            Logger.Error("Preparing an Options page failed.", ex);
        }

        // A plugin page builds from Hemisphere's record; its rows go in below, like rows at the end of a game page.
        if (!BuildPluginPage(pageImpl, session))
        {
            _building = session;
            try
            {
                _build!.Original(pageImpl);
            }
            finally
            {
                _building = null;
            }
        }

        if (session is null)
        {
            return;
        }

        try
        {
            EndBuild(session);
        }
        catch (Exception ex)
        {
            Logger.Error("Adding plugin rows to an Options page failed.", ex);
        }
    }

    private Session? BeginBuild(nint pageImpl)
    {
        var page = *(nint*)pageImpl;
        if (page == 0)
        {
            return null;
        }

        var plugin = *(byte*)(page + PageUsesOtherSource) == 0 ? FindPage(*(uint*)(page + PagePageId)) : null;
        var titleKey = plugin?.Key
            ?? (*(byte*)(page + PageUsesOtherSource) == 0 ? FindTitleKey(*(uint*)(page + PagePageId)) : null);
        Forget(page);
        var session = new Session { Page = page, TitleKey = titleKey ?? "", PluginPage = plugin };
        List<Row> rows;
        List<Hidden> hides;
        lock (_gate)
        {
            rows = _rows;
            hides = _hides;
        }

        if (titleKey is not null)
        {
            session.Rows.AddRange(rows.Where(r => string.Equals(r.PageKey, titleKey, StringComparison.Ordinal)));
            session.Hides.AddRange(hides.Where(h => string.Equals(h.PageKey, titleKey, StringComparison.Ordinal)));
        }

        _byPage[page] = session;
        _stack.Add(session);
        return session;
    }

    private void EndBuild(Session session)
    {
        // Rows whose anchor is not on the page go at the end.
        foreach (var row in session.Rows)
        {
            if (!session.Placed.Contains(row))
            {
                Place(session, row);
            }
        }

        // Disabled plugin rows are greyed out with the widget's own flag, as the screens grey out theirs.
        if (session.Widget != 0)
        {
            for (var i = 0; i < session.Slots.Count; i++)
            {
                if (session.Slots[i].Row is { Enabled: false })
                {
                    _setInvalid!.Original(session.Widget, i, 1);
                }
            }
        }

        if (session.HasPluginRows || session.Hides.Count != 0)
        {
            Logger.Info($"Options page {session.TitleKey}: {session.GameToWidget.Count} game rows, "
                + $"{session.Placed.Count} plugin rows, {session.GameToWidget.Count(i => i < 0)} hidden.");
        }
    }

    private static string? FindTitleKey(uint pageId)
    {
        var manager = DataTableManager.Instance();
        if (manager == null)
        {
            return null;
        }

        var table = (OptionsTable*)manager->GetTable(OptionsTableId);
        if (table == null)
        {
            return null;
        }

        foreach (ref var page in table->Pages.As<OptionsPageRow>())
        {
            if (page.Id == pageId)
            {
                return page.TitleKey.ToString();
            }
        }

        return null;
    }

    private void OnAddItem(nint widget, nint desc, int valueCount)
    {
        var session = _building;
        if (session is null || widget == 0)
        {
            _addItem!.Original(widget, desc, valueCount);
            return;
        }

        bool hidden = false;
        try
        {
            if (session.Widget != widget)
            {
                session.Widget = widget;
                _byWidget[widget] = session;
            }

            // The builder appends the row to the page's list just before adding it to the widget.
            var gameIndex = (int)((*(nint*)(session.Page + PageRows + 8) - *(nint*)(session.Page + PageRows)) / RowSize) - 1;
            var item = (OptionsItemRow*)(*(nint*)(session.Page + PageRows) + (nint)gameIndex * RowSize);
            var rowKey = gameIndex >= 0 ? item->TextKey.ToString() : "";
            while (session.GameToWidget.Count < gameIndex)
            {
                session.GameToWidget.Add(-1); // not expected: every game row comes through here
            }

            foreach (var row in session.Rows)
            {
                if (!session.Placed.Contains(row) && string.Equals(row.Options.InsertBefore, rowKey, StringComparison.Ordinal))
                {
                    Place(session, row);
                }
            }

            hidden = session.Hides.Any(h => string.Equals(h.RowKey, rowKey, StringComparison.Ordinal));
            session.GameToWidget.Add(hidden ? -1 : session.Slots.Count);
            if (!hidden)
            {
                session.Slots.Add(new Slot(gameIndex, null));
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Adding an Options row failed.", ex);
        }

        if (!hidden)
        {
            _addItem!.Original(widget, desc, valueCount);
        }
    }

    private void Place(Session session, Row row)
    {
        session.Placed.Add(row);
        if (session.Widget == 0)
        {
            return; // a page with no game rows: not seen in the game's table
        }

        session.Slots.Add(new Slot(-1, row));
        MakeNames();
        var type = row.Options switch
        {
            OptionSelectionOptions => _typeSelect,
            OptionGaugeOptions { Steps: 10 } => _typeVolume10,
            OptionGaugeOptions => _typeVolume,
            OptionListOptions => _typeSubWindow,
            _ => _typeButton,
        };
        WithDesc(row, type, desc => _addItem!.Original(session.Widget, desc, row.ValueCount));
        if (row.Options is OptionListOptions)
        {
            var listIndex = session.Slots.Count - 1;
            _actions.Enqueue(() => RefreshList(session, row, listIndex)); // the plugin's GetValues, outside the game's fiber
        }
        if (row.Options is OptionSelectionOptions { Wrap: true })
        {
            var widgetIndex = session.Slots.Count - 1;
            _actions.Enqueue(() => KeepArrows(session, widgetIndex)); // the row widget is in place by the next tick
        }
    }

    /// <summary>For a <see cref="OptionSelectionOptions.Wrap"/> row: the row widget (WBP_UI_OP_Setting_Button) hides an arrow
    /// when its value reaches <c>ItemLowerLimit</c> or <c>ItemHigherLimit</c>, which <c>SetType</c> sets from the value count.
    /// Widening both limits keeps the arrows, and the widget's own <c>UpdateAllowVisibility</c> shows them again.</summary>
    private void KeepArrows(Session session, int widgetIndex)
    {
        var row = RowWidget(session, widgetIndex);
        if (row == null)
        {
            return;
        }

        // UpdateAllowVisibility hides the left arrow when OldValue <= ItemLowerLimit and the right one when
        // OldValue >= ItemHigherLimit; with these limits it never does.
        if (SetIntProperty(row, "ItemLowerLimit", int.MinValue) && SetIntProperty(row, "ItemHigherLimit", int.MaxValue))
        {
            _widgets!.Call(row, "UpdateAllowVisibility", null);
        }
    }

    /// <summary>The row widget (WBP_UI_OP_Setting_Button) at a widget index: the page's ScrollBox_List_1 holds them in order.</summary>
    private UObject* RowWidget(Session session, int widgetIndex)
    {
        if (!IsOpen(session) || _widgets is null)
        {
            return null;
        }

        try
        {
            _widgets.CheckUsable(); // sets up the widget classes the lookups below test against
        }
        catch (InvalidOperationException ex)
        {
            WarnArrows(ex.Message);
            return null;
        }

        var list = _widgets.FindPart(WidgetStore.ToRef((UObject*)session.Widget), "ScrollBox_List_1");
        if (list is not { } found || _widgets.GetChild(found, widgetIndex) is not { } row)
        {
            WarnArrows($"row {widgetIndex} {(list is null ? "has no list" : "is not in the list")}");
            return null;
        }

        return row.Object;
    }

    private void WarnArrows(string reason)
    {
        if (!_arrowsWarned)
        {
            _arrowsWarned = true;
            Logger.Warning($"Options: could not reach a wrapping row's widget: {reason}.");
        }
    }

    private bool _arrowsWarned;
    private UObject* _kismetLibrary;
    private UFunction* _setIntByName;

    /// <summary>Sets an int property by name through <c>UKismetSystemLibrary::SetIntPropertyByName</c>.</summary>
    private bool SetIntProperty(UObject* target, string property, int value)
    {
        if (_setIntByName == null)
        {
            _kismetLibrary = FUObjectArray.Instance()->FindObject("/Script/Engine.Default__KismetSystemLibrary");
            _setIntByName = _kismetLibrary == null ? null : _kismetLibrary->FindFunction("SetIntPropertyByName");
            if (_setIntByName == null)
            {
                return false;
            }
        }

        var parameters = new SetIntParams { Object = target, PropertyName = FName.FromString(property), Value = value };
        _kismetLibrary->ProcessEvent(_setIntByName, &parameters);
        return true;
    }

    // UKismetSystemLibrary::SetIntPropertyByName(UObject* Object, FName PropertyName, int32 Value)
    [StructLayout(LayoutKind.Explicit, Size = 0x18)]
    private struct SetIntParams
    {
        [FieldOffset(0x00)] public UObject* Object;
        [FieldOffset(0x08)] public FName PropertyName;
        [FieldOffset(0x10)] public int Value;
    }

    private void MakeNames()
    {
        if (_namesMade)
        {
            return;
        }

        _typeSelect = FName.FromString("select");
        _typeVolume = FName.FromString("volume");
        _typeVolume10 = FName.FromString("volume10");
        _typeButton = FName.FromString("button");
        _typeSubWindow = FName.FromString("sub_window");
        _namesMade = true;
    }

    /// <summary>Builds the widget's row description for a plugin row in native memory, for the length of one call.</summary>
    private static void WithDesc(Row row, FName type, Action<nint> call)
    {
        var label = LabelKey(row);
        var values = row.Options switch
        {
            OptionSelectionOptions selection => selection.Values,
            OptionListOptions => row.ListValues,
            _ => [],
        };
        var valueText = row.Value >= 0 && row.Value < values.Count ? values[row.Value].Resolve() ?? "" : "";
        var labelChars = Marshal.StringToHGlobalUni(label);
        var valueChars = Marshal.StringToHGlobalUni(valueText);
        var desc = (OptionItemDesc*)NativeMemory.AllocZeroed((nuint)sizeof(OptionItemDesc));
        try
        {
            desc->Type = type;
            desc->Menu.Chars.Data = (char*)labelChars;
            desc->Menu.Chars.Num = label.Length + 1;
            desc->Menu.Chars.Max = label.Length + 1;
            desc->ValueText.Chars.Data = (char*)valueChars;
            desc->ValueText.Chars.Num = valueText.Length + 1;
            desc->ValueText.Chars.Max = valueText.Length + 1;
            desc->Value = row.Value;
            desc->TextIdValue = 0;
            call((nint)desc);
        }
        finally
        {
            NativeMemory.Free(desc);
            Marshal.FreeHGlobal(valueChars);
            Marshal.FreeHGlobal(labelChars);
        }
    }

    private nint OnDestroy(nint page, uint flags)
    {
        try
        {
            // Runs inside the game's code: only note the page here, and tell plugins on the next update.
            if (Forget(page) is { TitleKey.Length: > 0 } closed)
            {
                _actions.Enqueue(() => PageClosed?.Invoke(closed.TitleKey));
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Forgetting an Options page failed.", ex);
        }

        return _destroy!.Original(page, flags);
    }

    /// <summary>Drops the page's session; returns it, or null when the page had none.</summary>
    private Session? Forget(nint page)
    {
        if (!_byPage.Remove(page, out var old))
        {
            return null;
        }

        _stack.Remove(old);
        if (old.Widget != 0 && _byWidget.TryGetValue(old.Widget, out var byWidget) && byWidget == old)
        {
            _byWidget.Remove(old.Widget);
        }

        return old;
    }

    // ---- Page to widget: game position to widget position ----

    private void OnSetValue(nint widget, int index, nint desc)
    {
        var session = widget == 0 ? null : _byWidget.GetValueOrDefault(widget);
        if (session is null)
        {
            _setValue!.Original(widget, index, desc);
            return;
        }

        var target = session.WidgetIndexOf(index);
        if (session.RestorePressedTick >= 0 && _tick - session.RestorePressedTick < 60 * 30)
        {
            session.RestorePressedTick = -1;
            _actions.Enqueue(() => RestoreDefaults(session));
        }

        if (target >= 0)
        {
            _setValue!.Original(widget, target, desc);
        }
    }

    private void OnSelect(nint widget, int index)
    {
        var session = widget == 0 ? null : _byWidget.GetValueOrDefault(widget);
        if (session is null)
        {
            _select!.Original(widget, index);
            return;
        }

        session.LastGameIndex = index;
        var fiber = _modal!.CurrentFiber;
        // Only the screen's own calls tell its fiber: Hemisphere's own Select calls (Leave) run on the main fiber.
        if (fiber != 0 && fiber != _modal.MainFiber && session.Fiber != fiber)
        {
            session.Fiber = fiber;
            if (session.HasPluginRows || session.Hides.Count != 0)
            {
                Logger.Info($"Options page {session.TitleKey}: the screen runs in fiber 0x{fiber:X}.");
            }
        }

        var target = session.WidgetIndexOf(index);
        if (target < 0)
        {
            // A hidden row: send the cursor on in the same direction.
            _pendingInject = _lastDirection;
            return;
        }

        if (!session.Started)
        {
            session.Started = true;
            if (StartsOnPluginRow(session, target) is { } first)
            {
                // Plugin rows above the screen's first row: the page opens on the topmost one, as the game's pages open on
                // their first row. The screen keeps its cursor on its own row underneath, as whenever a plugin row is chosen.
                session.InZone = true;
                session.ZoneIndex = 0;
                _select!.Original(widget, 0);
                _actions.Enqueue(() => Enter(session, first, 0)); // the description, outside the screen's fiber
                return;
            }
        }

        session.InZone = false;
        session.ZoneIndex = -1;
        _select!.Original(widget, target);
    }

    /// <summary>The topmost row, when the screen's first cursor lands on its first row and only plugin rows are above it.</summary>
    private static Row? StartsOnPluginRow(Session session, int target)
    {
        if (target <= 0 || target >= session.Slots.Count)
        {
            return null;
        }

        for (var i = 0; i < target; i++)
        {
            if (session.Slots[i].Row is not { Removed: false })
            {
                return null;
            }
        }

        return session.Slots[0].Row;
    }

    private void OnSetInvalid(nint widget, int index, byte invalid)
    {
        var session = widget == 0 ? null : _byWidget.GetValueOrDefault(widget);
        var target = session is null ? index : session.WidgetIndexOf(index);
        if (target >= 0)
        {
            _setInvalid!.Original(widget, target, invalid);
        }
    }

    // ---- Widget to page: widget position to game position (mouse input) ----

    private Session? SessionOfClosure(nint closure)
    {
        if (closure == 0 || _byPage.Count == 0)
        {
            return null;
        }

        var holder = *(nint*)closure;
        return holder == 0 ? null : _byPage.GetValueOrDefault(*(nint*)holder);
    }

    private nint OnDecideForward(nint closure, int* index)
    {
        var session = SessionOfClosure(closure);
        if (session is null || index == null)
        {
            return _decideForward!.Original(closure, index);
        }

        if (session.SlotAt(*index) is { Row: { } row })
        {
            var widgetIndex = *index;
            _actions.Enqueue(() => Press(session, row, widgetIndex));
            return 0;
        }

        var game = GameIndexAt(session, *index);
        if (RowIdAt(session, game) == RestoreDefaultRowId)
        {
            session.RestorePressedTick = _tick;
        }

        return _decideForward!.Original(closure, &game);
    }

    private nint OnSelectForward(nint closure, int* index)
    {
        var session = SessionOfClosure(closure);
        if (session is null || index == null)
        {
            return _selectForward!.Original(closure, index);
        }

        if (session.SlotAt(*index) is { Row: { } row })
        {
            var widgetIndex = *index;
            // The game answers a hover by moving the widget's cursor itself; do the same for plugin rows. Once only, in
            // case the widget reports its own Select as a hover too.
            if (session.InZone && session.ZoneIndex == *index)
            {
                return 0;
            }

            session.InZone = true;
            session.ZoneIndex = widgetIndex;
            _actions.Enqueue(() => Enter(session, row, widgetIndex, playSound: true));
            return 0;
        }

        session.InZone = false;
        var game = GameIndexAt(session, *index);
        return _selectForward!.Original(closure, &game);
    }

    private nint OnAllowForward(nint closure, int* index, int* step)
    {
        var session = SessionOfClosure(closure);
        if (session is null || index == null || step == null)
        {
            return _allowForward!.Original(closure, index, step);
        }

        if (session.SlotAt(*index) is { Row: { } row })
        {
            if (!_loggedStep)
            {
                _loggedStep = true;
                Logger.Info($"Options value change from the widget: row {*index}, step {*step}.");
            }

            var widgetIndex = *index;
            var delta = *step == 0 ? -1 : 1; // which arrow was clicked: 0 left, 1 right
            _actions.Enqueue(() => Change(session, row, widgetIndex, delta));
            return 0;
        }

        var game = GameIndexAt(session, *index);
        var gameStep = *step;
        return _allowForward!.Original(closure, &game, &gameStep);
    }

    private static int GameIndexAt(Session session, int widgetIndex) =>
        session.SlotAt(widgetIndex) is { Row: null } slot ? slot.GameIndex : widgetIndex;

    private static uint RowIdAt(Session session, int gameIndex)
    {
        var first = *(nint*)(session.Page + PageRows);
        var last = *(nint*)(session.Page + PageRows + 8);
        return gameIndex >= 0 && first + (nint)(gameIndex + 1) * RowSize <= last ? *(uint*)(first + (nint)gameIndex * RowSize) : 0;
    }

    // ---- Pad ----

    private Session? Top => _stack.Count == 0 ? null : _stack[^1];

    /// <summary>Takes the cursor's directions and decide out of the screen's pad reads near and on plugin rows.</summary>
    private uint FilterMenuPad(uint bits, int reader)
    {
        try
        {
            var session = Top;
            if (session is null || session.PluginPage is not null || (!session.HasPluginRows && session.Hides.Count == 0)
                || session.Fiber == 0 || _modal!.CurrentFiber != session.Fiber)
            {
                return bits;
            }

            if (_decidedTick != _tick)
            {
                _decidedTick = _tick;
                Decide(session);
            }

            bits &= ~_strip;
            if (reader is 0x20 or 0x28)
            {
                bits |= _inject;
            }

            return bits;
        }
        catch (Exception ex)
        {
            Logger.Error("Options menu pad filter failed.", ex);
            return bits;
        }
    }

    /// <summary>The Sound Settings screens' input step, which reads the menu slot's pressed bits from the pad manager directly:
    /// they get the same treatment as a menu pad read (<see cref="FilterMenuPad"/>), and nothing while a modal holds the page.
    /// The bits are put back right after.</summary>
    private void OnSoundScreenUpdate(nint screen, nint context, nint moved, nint changed, nint decided, nint closed)
    {
        var manager = _padManager == 0 ? 0 : *(nint*)_padManager;
        if (manager == 0)
        {
            _soundScreenUpdate!.Original(screen, context, moved, changed, decided, closed);
            return;
        }

        var word = (uint*)(manager + MenuPressedBits);
        var saved = *word;
        var bits = SoundScreenBits(saved);
        if (bits == saved)
        {
            _soundScreenUpdate!.Original(screen, context, moved, changed, decided, closed);
            return;
        }

        *word = bits;
        try
        {
            _soundScreenUpdate!.Original(screen, context, moved, changed, decided, closed);
        }
        finally
        {
            *word = saved;
        }
    }

    private uint SoundScreenBits(uint bits)
    {
        try
        {
            if (_modal!.IsCurrentFiberBlocked)
            {
                return 0;
            }

            var session = Top;
            if (session is null || session.TitleKey != OptionPageKey.SoundSettings
                || (!session.HasPluginRows && session.Hides.Count == 0))
            {
                return bits;
            }

            if (_decidedTick != _tick)
            {
                _decidedTick = _tick;
                Decide(session);
            }

            return (bits & ~_strip) | _inject;
        }
        catch (Exception ex)
        {
            Logger.Error("Sound Settings pad filter failed.", ex);
            return bits;
        }
    }

    private void Decide(Session session)
    {
        _strip = 0;
        _inject = _pendingInject;
        _pendingInject = 0;

        if (!session.HasPluginRows || session.Widget == 0 || session.Slots.Count == 0)
        {
            return;
        }

        var pad = _pad!.ReadNow();
        var repeat = (uint)pad.Repeated;
        var pressed = (uint)pad.Pressed;
        const uint up = (uint)PadButtons.Up, down = (uint)PadButtons.Down, left = (uint)PadButtons.Left, right = (uint)PadButtons.Right;
        var decide = (uint)_pad.Decide;
        if ((repeat & (up | down)) != 0)
        {
            _lastDirection = (repeat & up) != 0 ? up : down;
        }

        if (session.InZone)
        {
            _strip = up | down | left | right | decide;
            var at = session.ZoneIndex;
            if (session.SlotAt(at) is not { Row: { } row })
            {
                session.InZone = false;
                return;
            }

            if ((repeat & (up | down)) != 0)
            {
                var next = Step(session, at, (repeat & up) != 0 ? -1 : 1);
                if (session.Slots[next].Row is { } nextRow)
                {
                    session.ZoneIndex = next;
                    _actions.Enqueue(() => Enter(session, nextRow, next, playSound: true));
                }
                else
                {
                    session.InZone = false;
                    session.ZoneIndex = -1;
                    var game = session.Slots[next].GameIndex;
                    _actions.Enqueue(() => Leave(session, game));
                }
            }
            else if ((repeat & (left | right)) != 0 && row.HasValue && row.Options is not OptionListOptions)
            {
                var delta = (repeat & left) != 0 ? -1 : 1;
                _actions.Enqueue(() => Change(session, row, at, delta));
            }
            else if ((pressed & decide) != 0)
            {
                _actions.Enqueue(() => Press(session, row, at));
            }

            return;
        }

        var current = session.WidgetIndexOf(session.LastGameIndex);
        if (session.LastGameIndex < 0 || current < 0 || (repeat & (up | down)) == 0)
        {
            return;
        }

        var direction = (repeat & up) != 0 ? -1 : 1;
        var target = Step(session, current, direction);
        if (session.Slots[target].Row is { } targetRow)
        {
            _strip = up | down;
            session.InZone = true;
            session.ZoneIndex = target;
            _actions.Enqueue(() => Enter(session, targetRow, target, playSound: true));
        }
    }

    /// <summary>The next slot up or down, wrapping, skipping plugin rows that were removed while the page is open (their
    /// plugin unloaded); <paramref name="from"/> when nothing else is left.</summary>
    private static int Step(Session session, int from, int direction)
    {
        var count = session.Slots.Count;
        var index = from;
        for (var tried = 0; tried < count; tried++)
        {
            index = ((index + direction) % count + count) % count;
            if (session.Slots[index].Row is not { Removed: true })
            {
                return index;
            }
        }

        return from;
    }

    /// <summary>For a modal with <see cref="ModalBackdrop.HideMenu"/>: plays the slide-out of the Options page on screen (as the
    /// game does before it opens another page) and holds its pad; the returned action plays the slide-in and lets go.</summary>
    /// <summary>The widget of the Options page on top, or 0 when none is open. Game thread.</summary>
    public nint TopPageWidget => Top is { } session && IsOpen(session) ? session.Widget : 0;

    private Action? HideTopPage()
    {
        var session = Top;
        if (session is null || !IsOpen(session) || _widgets is null)
        {
            return null;
        }

        var widget = (PolarisStructs.Unreal.CoreUObject.UObject*)session.Widget;
        _widgets.Call(widget, "FrameOut", null);
        var fiber = session.Fiber;
        _modal!.Block(fiber);
        return () =>
        {
            _modal.Unblock(fiber);
            if (IsOpen(session))
            {
                _widgets.Call((PolarisStructs.Unreal.CoreUObject.UObject*)session.Widget, "FrameIn", null);
            }
        };
    }

    // ---- Actions, on the next tick ----

    private void OnUpdate(FrameworkUpdate update)
    {
        _tick++;
        while (_actions.TryDequeue(out var action))
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.Error("Options menu action failed.", ex);
            }
        }

        try
        {
            DriveList();
        }
        catch (Exception ex)
        {
            Logger.Error("Options list update failed.", ex);
            CloseListNow();
        }

        try
        {
            DrivePluginPage();
        }
        catch (Exception ex)
        {
            Logger.Error("Options plugin page update failed.", ex);
        }
    }

    private bool IsOpen(Session session) => _byPage.TryGetValue(session.Page, out var open) && open == session && session.Widget != 0;

    /// <summary>Puts the widget's cursor on a plugin row and shows its description. <paramref name="playSound"/> plays the
    /// cursor sound, as the game's screens do when their cursor moves (not when a page opens on a row).</summary>
    private void Enter(Session session, Row row, int widgetIndex, bool playSound = false)
    {
        if (!IsOpen(session))
        {
            return;
        }

        _select!.Original(session.Widget, widgetIndex);
        ShowDescription(row);
        if (playSound)
        {
            MusicPlayer.PlaySoundEffect(ValueChangeSound); // the screens play the same sound for value changes and cursor moves
        }
    }

    private void Leave(Session session, int gameIndex)
    {
        if (!IsOpen(session))
        {
            return;
        }

        // The screen's cursor handler, as for a mouse hover, so the screen's own cursor moves there; then the page's
        // Select, which moves the widget's cursor and updates the description.
        var handler = *(nint*)(session.Page + PageSelectHandler);
        if (handler != 0)
        {
            var index = gameIndex;
            ((delegate* unmanaged<nint, int*, void>)(*(nint**)handler)[StdFunctionCall / 8])(handler, &index);
        }

        _pageSelect(session.Page, gameIndex);
    }

    private void ShowDescription(Row row)
    {
        var bar = *(nint*)_descriptionBar;
        if (bar == 0)
        {
            return;
        }

        var key = Encoding.UTF8.GetBytes(DescriptionKey(row) + "\0");
        fixed (byte* p = key)
        {
            ((delegate* unmanaged<nint, int, byte*, int, void>)(*(nint**)bar)[0x20 / 8])(bar, 0, p, 0);
        }
    }

    private void Change(Session session, Row row, int widgetIndex, int delta)
    {
        if (!IsOpen(session) || row.Removed || !row.Enabled)
        {
            return;
        }

        int value;
        lock (_gate)
        {
            value = row.Options is OptionSelectionOptions { Wrap: true }
                ? ((row.Value + delta) % row.ValueCount + row.ValueCount) % row.ValueCount
                : Math.Clamp(row.Value + delta, row.MinValue, row.MaxValue); // stops at the first and last value, as the game's rows do
            if (value == row.Value)
            {
                return;
            }

            row.Value = value;
        }

        MusicPlayer.PlaySoundEffect(ValueChangeSound); // the game's screens play it themselves for their own rows
        ShowValue(session, row, widgetIndex, delta);
        Raise(session, row, value);
    }

    private void Raise(Session session, Row row, int value)
    {
        _modal!.CallingScreenFiber = session.Fiber; // a modal from the handler holds the page still, as for buttons
        try
        {
            var (changed, changedAsync) = row.Options switch
            {
                OptionSelectionOptions options => (options.OnChanged, options.OnChangedAsync),
                OptionGaugeOptions options => (options.OnChanged, options.OnChangedAsync),
                OptionListOptions options => (options.OnChanged, options.OnChangedAsync),
                _ => (null, null),
            };
            changed?.Invoke(value);
            changedAsync?.Invoke(value)?.ContinueWith(task => LogFault(row, task), TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            row.Log.Error($"Options row '{row.Options.Label}' change handler failed.", ex);
        }
        finally
        {
            _modal.CallingScreenFiber = 0;
        }
    }

    private void Press(Session session, Row row, int widgetIndex)
    {
        if (row.Options is OptionListOptions)
        {
            OpenList(session, row, widgetIndex);
            return;
        }

        if (!IsOpen(session) || session.Busy || row.Removed || !row.Enabled
            || row.Options is not OptionButtonOptions button)
        {
            return;
        }

        MusicPlayer.PlaySoundEffect(DecideSound);
        Task task;
        try
        {
            _modal!.CallingScreenFiber = session.Fiber; // a modal from the handler holds the page still
            try
            {
                button.OnTriggered?.Invoke();
                task = button.OnTriggeredAsync?.Invoke() ?? Task.CompletedTask;
            }
            finally
            {
                _modal.CallingScreenFiber = 0;
            }
        }
        catch (Exception ex)
        {
            row.Log.Error($"Options row '{row.Options.Label}' handler failed.", ex);
            return;
        }

        if (task.IsCompleted)
        {
            LogFault(row, task);
            return;
        }

        session.Busy = true;
        task.ContinueWith(done =>
        {
            LogFault(row, done);
            _framework?.RunOnGameThread(() => session.Busy = false);
        }, TaskScheduler.Default);
    }

    private static void LogFault(Row row, Task task)
    {
        if (task.IsFaulted)
        {
            row.Log.Error($"Options row '{row.Options.Label}' handler failed.", task.Exception!.GetBaseException());
        }
    }

    private void RestoreDefaults(Session session)
    {
        if (!IsOpen(session))
        {
            return;
        }

        foreach (var slot in session.Slots)
        {
            if (slot.Row is not { HasValue: true, Removed: false } row)
            {
                continue;
            }

            int value;
            lock (_gate)
            {
                value = Math.Clamp(row.DefaultValue, row.MinValue, row.MaxValue);
                if (value == row.Value)
                {
                    continue;
                }

                row.Value = value;
            }

            ShowValue(row);
            Raise(session, row, value);
        }
    }

    /// <summary>Greys a row out or back in on every open page that has it.</summary>
    private void ShowEnabled(Row row)
    {
        foreach (var session in _stack)
        {
            if (!IsOpen(session))
            {
                continue;
            }

            for (var i = 0; i < session.Slots.Count; i++)
            {
                if (session.Slots[i].Row == row)
                {
                    _setInvalid!.Original(session.Widget, i, row.Enabled ? (byte)0 : (byte)1);
                }
            }
        }
    }

    /// <summary>Shows a row's value on every open page that has it.</summary>
    private void ShowValue(Row row)
    {
        foreach (var session in _stack)
        {
            for (var i = 0; i < session.Slots.Count; i++)
            {
                if (session.Slots[i].Row == row)
                {
                    ShowValue(session, row, i);
                }
            }
        }
    }

    // direction: for a change by the player, which way it went. The row widget plays the arrow animation of the side the value
    // moved to (right when OldValue < value), so when a wrapping row goes round, OldValue is first set just past the new value
    // on the side the player pressed.
    private void ShowValue(Session session, Row row, int widgetIndex, int direction = 0)
    {
        if (!IsOpen(session) || !row.HasValue)
        {
            return;
        }

        MakeNames();
        var type = row.Options switch
        {
            OptionSelectionOptions => _typeSelect,
            OptionGaugeOptions { Steps: 10 } => _typeVolume10,
            OptionListOptions => _typeSubWindow,
            _ => _typeVolume,
        };
        if (direction != 0 && row.Options is OptionSelectionOptions { Wrap: true })
        {
            var rowWidget = RowWidget(session, widgetIndex);
            if (rowWidget != null)
            {
                SetIntProperty(rowWidget, "OldValue", direction > 0 ? row.Value - 1 : row.Value + 1);
            }
        }

        WithDesc(row, type, desc => _setValue!.Original(session.Widget, widgetIndex, desc));
        if (row.Options is OptionSelectionOptions { Wrap: true })
        {
            KeepArrows(session, widgetIndex);
        }
    }
}
