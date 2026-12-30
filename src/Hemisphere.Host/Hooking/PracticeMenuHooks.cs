using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Host-wide hooks behind <see cref="IPracticeMenu"/>, for the menu class of normal Practice.
/// <list type="bullet">
/// <item>The menu's left column is an array of rows, with a second array that has the item list of each row. One function,
/// the builder, fills both again and again while the menu is open. They have next to no room left, so the menu's code is
/// pointed at larger copies (<see cref="FindSites"/>). The builder keeps filling the game's own; after each run they are
/// copied to ours, with the plugin rows before Return to Main Menu.</item>
/// <item>Choosing a row without items, or an item, calls the menu's dispatcher. That one waits for dialogs in the menu's
/// fiber, and the game cancels such a wait with a C++ exception, so managed code must not be on the stack. A native function
/// takes its place in the vtable (<see cref="WriteDispatcher"/>). It jumps to the original for the game's rows. For a plugin
/// row it opens the game's list of options when the item is a selection, notes the choice, and waits in the fiber until the
/// handlers are done.</item>
/// <item>The next engine tick runs the handlers, outside the fiber. When they are done, the lists they changed take the place
/// of the old ones (<see cref="PracticeMenuLists"/>), and the native function has the menu read them again, as the game does
/// when the player changes Training Mode.</item>
/// <item>While a plugin screen is open from a handler, the native function can run an Options page in the menu's fiber
/// (<see cref="StartPage"/>), as the game does for Sound Options.</item>
/// <item>The game draws the rows once, when the menu opens, and its loop keeps their number in its stack frame. The loop also
/// calls a menu function that does nothing, once per frame and never while something waits in the fiber. A small native function
/// takes its place (<see cref="WriteIdle"/>): when entries of plugins have changed, it has the rows drawn again
/// (<see cref="OnRefresh"/>) and gives the loop the new numbers.</item>
/// <item>The game sets the value text of its own items by their IDs. <see cref="OnBuildItems"/> does it for plugin items.</item>
/// <item>Before the game confirms Return to Main Menu it plays the menu's window out, and back in when the player backs out.
/// Modals that open while handlers run do the same.</item>
/// <item>Rows, items and options only carry text IDs, resolved through <see cref="MainMenuHooks.AddTextSource"/>.</item>
/// </list>
/// The managed hooks run inside the menu's fiber, where managed code must not throw: they only copy memory, write fields and
/// call menu functions that do not wait. They and the engine tick all run on the game thread.
/// Layouts are from static analysis of the game build with PE timestamp 1794591136, and checked against 1796739071.
/// </summary>
internal sealed unsafe class PracticeMenuHooks
{
    /// <summary>First ID handed to plugin entries and sub entries. The game's are below 0x100, and the field is a signed short.</summary>
    private const int FirstItemId = 0x4000;

    private const string TextIdPrefix = "HEMI_PRACTICE_";
    private const string DescriptionIdPrefix = "HEMI_PRACTICE_DESC_";
    private const string OptionTextIdPrefix = "HEMI_PRACTICE_OPTION_";
    private const string OptionDescriptionIdPrefix = "HEMI_PRACTICE_OPTION_DESC_";

    private const int GameRowCapacity = 21; // with the end row; the game has an item list for each of the others
    private const int MaxEntries = 45; // 44 for plugins and Hemisphere's own
    private const int RowCapacity = GameRowCapacity + MaxEntries;

    private const short ReturnToMainMenuId = 0x13;

    // Missing when the game only shows its short list of rows, which looks like a shared or online Practice; that menu is
    // left alone. Otherwise the game always adds this row.
    private const short FullMenuId = 9;

    private const int LayerOffset = 0x50;      // int: 0 = the cursor is in the left column, 1 = among the items
    private const int RowCursorOffset = 0x54;  // int
    private const int ItemCursorOffset = 0x58; // int
    private const int DrawnItemsOffset = 0xA0; // std::vector of items for the widget
    private const int DrawnItemSize = 0x90;
    private const int DrawnItemIsDefaultOffset = 0x88; // bool: the value is blue

    // Vtable of the menu, through its constructor at +5F9F880, and the slots used here.
    private const string MenuVtable =
        "E8 ?? ?? ?? ?? 48 8D 05 ?? ?? ?? ?? 48 89 03 33 C0 48 89 83 20 02 00 00 48 89 83 28 02 00 00 48 89 83 30 02 00 00 " +
        "48 89 83 38 02 00 00 48 89 83 40 02 00 00 48 89 83 48 02 00 00 48 8B C3";
    private const int VtRun = 0x20;        // +5F720A0: the menu's loop
    private const int VtOpen = 0x68;       // +5F98130: called when the menu opens, before the builder
    private const int VtIdle = 0x128;      // does nothing; the loop calls it once per frame
    private const int VtItemCount = 0x140; // +5F7CCE0: int (menu, int row), runs the builder first
    private const int VtBuild = 0x148;     // +5F73630
    private const int VtDispatch = 0x150;  // +5F88E30
    private const int VtCheckItem = 0x158; // +5F80D30
    private const int VtHelp = 0x160;      // +5F98A30: bottom bar help, after every cursor move
    private const int VtDrawItems = 0x170; // +5FB19C0: void (menu, int row), also moves the widget's cursor to the row
    private const int VtDrawRows = 0x190;  // +5FB2D40: void (menu, int row), clears the widget's rows and adds them again
    private const int VtSetItemCursor = 0x198; // +5FB0C40: void (menu, int item, int itemCount)
    private const int VtMoveItem = 0x220;  // +5F6FCA0
    private const int VtSetLayer = 0x2C8;   // +5FB0780: void (menu, int), moves the widget's focus
    private const int VtSetItemText = 0x310; // +5F91B40: see SetItemTextCode
    private const int VtPlayDecide = 0x368;  // +5FAEF00: void (menu, int index)
    private const int VtWaitDecide = 0x370;  // +5FB42A0: void (menu, fiber), waits in the fiber
    private const int VtShowWindow = 0x2E8; // +5FB3570: void (menu, bool), plays the window's in or out animation

    // The start of +5FB3570, which gets the widget from the weak pointer at +0x238 and does nothing when it is gone.
    private static ReadOnlySpan<byte> ShowWindowCode =>
        [0x48, 0x89, 0x5C, 0x24, 0x08, 0x57, 0x48, 0x83, 0xEC, 0x20, 0x48, 0x8D, 0x99, 0x38, 0x02, 0x00, 0x00, 0x0F, 0xB6, 0xFA];

    // The start of +5F91B40: void (menu, int item, int kind, not used, const std::string* textId, ..). It keeps the text ID in the
    // drawn item; kind 2 is the value.
    private static ReadOnlySpan<byte> SetItemTextCode => [0x4C, 0x63, 0xCA, 0x85, 0xD2, 0x0F, 0x88];
    private const int ValueText = 2;

    // The dispatcher's first call (+5F89242) of +5F6ADC0: bool (menu, fiber, options, int item, int count, int* selected, int,
    // bool, bool). It shows the options next to the item, waits in the fiber, and returns whether the player picked one. Not to
    // be confused with the menu's slot 2B8h, which stores the choice in a setting of the game.
    private const int DispatchShowOptions = 0x409;
    private static ReadOnlySpan<byte> ShowOptionsCall => [0x4D, 0x8B, 0xC7, 0x48, 0x8B, 0xD6, 0x48, 0x8B, 0xCF, 0xE8];
    private static ReadOnlySpan<byte> ShowOptionsCode =>
        [0x40, 0x55, 0x53, 0x56, 0x57, 0x41, 0x54, 0x41, 0x55, 0x41, 0x56, 0x41, 0x57, 0x48, 0x8D, 0xAC, 0x24, 0x68, 0xFF, 0xFF, 0xFF];

    // The other functions that read the arrays: +5F98500, +5F916D0, +5F92BB0 and +5F8FD60.
    private const string DrawRows =
        "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D 6C 24 A0 48 81 EC 60 01 00 00 " +
        "48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 45 50 4C 8B F9 48 89 4C 24 58 4C 8D B1 E8 00 00 00";
    private const string SelectItem =
        "4C 8B DC 55 57 48 83 EC 68 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 44 24 48 80 B9 80 00 00 00 00";
    private const string BuildItems =
        "48 89 5C 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 A0 FE FF FF 48 81 EC 60 02 00 00 " +
        "48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 85 50 01 00 00 48 63 FA";
    private const string ShowDescription =
        "4C 8B C9 48 8B 0D ?? ?? ?? ?? 48 85 C9 74 58 85 D2 74 31 83 FA 01 75 4F 4D 63 41 54";

    // Where the menu's loop has `lea rax, [rows + 10h]`, and the item count function `lea rdx, [itemLists]`. The builder has
    // `lea rsi, [rows]` and `lea r15, [itemLists]` too, but game updates move them around in it.
    private const int RunRows = 0x34C;
    private const int CountItemLists = 0x12;
    private const int BuilderSize = 0x1F00; // a little less than the shortest seen

    // Where the loop gets the number of items (r15d), and of rows ([rbp - 24h]), and its call of VtIdle at the end.
    private const int RunItemCount = 0x2A5;
    private static ReadOnlySpan<byte> RunItemCountCode =>
        [0xFF, 0x90, 0x40, 0x01, 0x00, 0x00, 0x8B, 0x53, 0x58, 0x33, 0xFF, 0x44, 0x8B, 0xF8];
    private const int RunRowCount = 0x345;
    private static ReadOnlySpan<byte> RunRowCountCode => [0x8B, 0xCF, 0x89, 0x4D, 0xDC, 0x74, 0x15, 0x48, 0x8D, 0x05];
    private const int RunRowCountEnd = 0x35C;
    private static ReadOnlySpan<byte> RunRowCountEndCode => [0x75, 0xF5, 0x89, 0x4D, 0xDC];
    private const int RunIdle = 0xE7E;
    private static ReadOnlySpan<byte> RunIdleCode =>
        [0x48, 0x8B, 0x03, 0x48, 0x8B, 0xCB, 0xFF, 0x90, 0x28, 0x01, 0x00, 0x00, 0x48, 0x8B, 0x4D, 0x30];
    private const int RunIdleReturn = RunIdle + 12;
    private static ReadOnlySpan<byte> IdleCode => [0xC2, 0x00, 0x00]; // ret 0

    private const int UnblockDelayTicks = 2; // so the press that closed a modal doesn't reach the menu

    /// <summary>What the native dispatcher reads and writes; its unwind data and code follow.</summary>
    [StructLayout(LayoutKind.Explicit, Size = DispatchFunctionTable)]
    private struct DispatchState
    {
        [FieldOffset(0x00)] public nint Rows;
        [FieldOffset(0x08)] public nint ItemLists;
        [FieldOffset(0x10)] public nint Original;
        [FieldOffset(0x18)] public nint ShowOptions;
        [FieldOffset(0x20)] public nint Wait;
        [FieldOffset(0x28)] public PracticeMenuSelectionRow* Selections;
        [FieldOffset(0x30)] public nint Fiber;       // the fiber ChosenId was chosen in
        [FieldOffset(0x38)] public int ChosenId;     // a plugin row or item, until the next engine tick
        [FieldOffset(0x3C)] public int ChosenOption; // the picked option's ID; 0 when it is not a selection
        [FieldOffset(0x40)] public int IsHeld;       // nonzero while handlers run
        [FieldOffset(0x44)] public int IsRebuild;    // 1 to have the menu read its lists again
        [FieldOffset(0x48)] public nint RunPage;     // void (fiber, uint page ID): shows an Options page until it has closed
        [FieldOffset(0x50)] public uint PageId;      // the page to run while handlers run; 0 again once it has closed
    }

    private const int DispatchFunctionTable = 0x58; // RUNTIME_FUNCTION
    private const int DispatchUnwindInfo = 0x64;
    private const int DispatchCode = 0x70;
    private const int DispatchFrameCode = 0x91;     // what the unwind data is for; the code before it leaves the stack alone
    private const int DispatchSize = 0x210;

    /// <summary>What the native function in <see cref="VtIdle"/> reads; its unwind data and code follow.</summary>
    [StructLayout(LayoutKind.Explicit, Size = IdleFunctionTable)]
    private struct IdleState
    {
        [FieldOffset(0x00)] public nint LoopReturn; // the only caller that keeps the numbers where they are expected
        [FieldOffset(0x08)] public nint Refresh;    // RefreshFn
        [FieldOffset(0x10)] public int IsStale;     // nonzero when the menu should call Refresh
    }

    private const int IdleFunctionTable = 0x14; // RUNTIME_FUNCTION
    private const int IdleUnwindInfo = 0x20;
    private const int IdleCodeStart = 0x30;
    private const int IdleFrameCode = 0x47;
    private const int IdleSize = 0x60;

    /// <summary>MSVC's <c>std::string</c>, with the text outside of it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct StdString
    {
        public nint Text;
        public nint Unused;
        public nint Length;
        public nint Capacity;
    }

    /// <summary>An instruction that contains the address of one of the arrays.</summary>
    /// <param name="Address">Address of the instruction.</param>
    /// <param name="Opcode">Its bytes before the array's address.</param>
    /// <param name="IsFromImageBase">True when the array's address is relative to the image base, which a register has;
    /// false when it is relative to the next instruction.</param>
    /// <param name="IsItemLists">True for the item lists, false for the rows.</param>
    /// <param name="Field">Offset into the array.</param>
    private sealed record Site(nint Address, byte[] Opcode, bool IsFromImageBase, bool IsItemLists, int Field)
    {
        public nint Operand => Address + Opcode.Length;
    }

    /// <summary>A menu that takes no input while handlers run.</summary>
    private sealed class Hold(nint menu, nint fiber, GameScreen screen)
    {
        public nint Menu { get; } = menu;

        public nint Fiber { get; } = fiber;

        public GameScreen Screen { get; } = screen;

        /// <summary>Its window was played out for a modal.</summary>
        public bool IsHidden { get; set; }

        /// <summary>An Options page has its fiber, which is not blocked meanwhile.</summary>
        public bool HasPage { get; set; }
    }

    [Function(CallingConventions.Microsoft)]
    public delegate void MenuFn(nint menu);

    [Function(CallingConventions.Microsoft)]
    public delegate void MenuRowFn(nint menu, int row);

    private delegate int RefreshFn(nint menu, int* rowCount, int itemCount);

    private readonly Lock _gate = new();
    private readonly SortedDictionary<int, PracticeMenuItem> _items = []; // entries and sub entries
    private readonly Dictionary<int, PracticeMenuSelection.Option> _options = [];
    private int _nextItemId = FirstItemId;
    private int _nextOptionId = 1;
    private volatile bool _isChanged;
    private bool _isFull;

    // Text IDs given to the game. It keeps the pointers in rows that can outlive the entry, so they are never freed.
    private readonly Dictionary<int, (nint Label, nint Description)> _textIds = [];
    private readonly Dictionary<int, (nint Label, nint Description)> _optionTextIds = [];
    private readonly nint _noText = Marshal.StringToHGlobalAnsi("");

    private PracticeMenuRow* _gameRows;
    private PracticeMenuRow** _gameItemLists;
    private PracticeMenuRow* _rows; // what the menu reads
    private PracticeMenuRow** _itemLists;
    private PracticeMenuRow* _emptyList; // a single end row
    private DispatchState* _dispatch;
    private IdleState* _idle; // null when the rows can't be drawn again while the menu is open
    private RefreshFn? _refresh; // keeps the delegate alive for the native function

    private PracticeMenuLists _prepared = PracticeMenuLists.Empty;   // the plugin rows as they are now
    private PracticeMenuLists _shownRows = PracticeMenuLists.Empty;  // has the rows in the menu, from when they were last drawn
    private PracticeMenuLists _shownItems = PracticeMenuLists.Empty; // has the items in the menu, from when handlers last changed them
    private PracticeMenuLists? _retired; // not shown anymore; the menu can have pointers into them until it is built again
    private bool _hasBuilt;              // since the last one was retired

    private Hook<MenuFn>? _open;
    private Hook<MenuFn>? _build;
    private Hook<MenuRowFn>? _buildItems;
    private Hook<MenuFn>? _help;

    private int _hoveredItem;
    private int _pendingHover;
    private nint _menu; // the menu that opened last
    private bool _hasOpened;
    private delegate* unmanaged<nint, byte, void> _showWindow;
    private delegate* unmanaged<nint, int, void> _setLayer;
    private delegate* unmanaged<nint, int, int> _countItems;
    private delegate* unmanaged<nint, void> _updateHelp;
    private delegate* unmanaged<nint, int, void> _drawItems;
    private delegate* unmanaged<nint, int, void> _drawRows;
    private delegate* unmanaged<nint, int, int, void> _setItemCursor;
    private delegate* unmanaged<nint, int, int, nint, StdString*, byte, byte, int, void> _setItemText;
    private Hold? _hold;

    private Framework.Framework? _framework;
    private ModalHooks? _modals;
    private GameOverlay? _overlay;
    private Func<GameScreen>? _screen;

    public bool IsInstalled { get; private set; }

    public void Install(SigScanner scanner, MainMenuHooks text, ModalHooks modals, GameOverlay overlay,
        Framework.Framework framework, Func<GameScreen> screen)
    {
        _framework = framework;
        _modals = modals;
        _overlay = overlay;
        _screen = screen;

        if (FindSites(scanner, out var vtable, out var buildItems, out var showOptions, out var wait, out var sites) is { } problem)
        {
            Logger.Warning($"No Practice menu on this game version ({problem}): IPracticeMenu entries will not appear.");
            return;
        }

        // The sites have 32-bit offsets, so the arrays have to be within 2 GB of the game. New memory is all zero: two empty
        // arrays, as the game's are before the builder has run.
        const int itemListsOffset = RowCapacity * 0x18;
        const int emptyListOffset = itemListsOffset + RowCapacity * 8;
        const int dispatchOffset = (emptyListOffset + 0x18 + 0xF) & ~0xF;
        var memory = GameFlowHooks.AllocateNear(scanner.ModuleBase, dispatchOffset + DispatchSize + IdleSize);
        if (memory == 0)
        {
            Logger.Warning("Could not allocate the Practice menu's rows: IPracticeMenu entries will not appear.");
            return;
        }

        _rows = (PracticeMenuRow*)memory;
        _itemLists = (PracticeMenuRow**)(memory + itemListsOffset);
        _emptyList = (PracticeMenuRow*)(memory + emptyListOffset);
        *_emptyList = new PracticeMenuRow { LabelId = _noText, DescriptionId = _noText };

        var slots = (nint*)vtable;
        _setLayer = (delegate* unmanaged<nint, int, void>)slots[VtSetLayer / 8];
        _setItemText = (delegate* unmanaged<nint, int, int, nint, StdString*, byte, byte, int, void>)slots[VtSetItemText / 8];
        _dispatch = (DispatchState*)(memory + dispatchOffset);
        *_dispatch = new DispatchState
        {
            Rows = (nint)_rows,
            ItemLists = (nint)_itemLists,
            Original = slots[VtDispatch / 8],
            ShowOptions = showOptions,
            Wait = wait,
            Selections = _shownItems.Selections,
        };
        var dispatcher = WriteDispatcher(memory + dispatchOffset);
        if (dispatcher == 0)
        {
            Logger.Warning("Could not register the Practice menu's dispatcher: IPracticeMenu entries will not appear.");
            return;
        }

        // Before the sites change: from then on the menu shows what the builder hook copies.
        _open = new Hook<MenuFn>(slots[VtOpen / 8], OnOpen);
        _build = new Hook<MenuFn>(slots[VtBuild / 8], OnBuild);
        _buildItems = new Hook<MenuRowFn>(buildItems, OnBuildItems);
        _help = new Hook<MenuFn>(slots[VtHelp / 8], OnHelp);
        _open.Enable();
        _build.Enable();
        _buildItems.Enable();
        _help.Enable();

        if (!MoveArrays(sites, scanner.ModuleBase))
        {
            Logger.Warning("Could not point the Practice menu at its new rows: IPracticeMenu entries will not appear.");
            _open.Dispose();
            _build.Dispose();
            _buildItems.Dispose();
            _help.Dispose();
            return;
        }

        if (!GameFlowHooks.WriteCode(vtable + VtDispatch, new ReadOnlySpan<byte>(&dispatcher, sizeof(nint))))
        {
            // Without plugin rows the new arrays are the same as the game's, so the menu works as it did.
            Logger.Warning("Could not replace the Practice menu's dispatcher: IPracticeMenu entries will not appear.");
            return;
        }

        InstallRefresh(slots, memory + dispatchOffset + DispatchSize);

        text.AddTextSource(TextIdPrefix, id => Find(id)?.Label.Resolve());
        text.AddTextSource(DescriptionIdPrefix, id => Find(id)?.Description.Resolve());
        text.AddTextSource(OptionTextIdPrefix, id => FindOption(id)?.Label.Resolve());
        text.AddTextSource(OptionDescriptionIdPrefix, id => FindOption(id)?.Description.Resolve());
        framework.Update += OnTick;
        var showWindow = slots[VtShowWindow / 8];
        if (scanner.Contains(showWindow) && Matches(showWindow, ShowWindowCode))
        {
            _showWindow = (delegate* unmanaged<nint, byte, void>)showWindow;
            modals.Opened += OnModalOpened;
            modals.Closed += OnModalClosed;
            overlay.Opened += OnModalOpened;
            overlay.Closed += OnModalClosed;
        }
        else
        {
            Logger.Warning("The Practice menu's window function is different: the menu will stay visible behind plugin modals.");
        }

        IsInstalled = true;
        Logger.Info("Practice menu hooks installed.");
    }

    /// <summary>Lets the menu draw its rows again while it is open. Without it, they change the next time it opens.</summary>
    private void InstallRefresh(nint* slots, nint memory)
    {
        var run = slots[VtRun / 8];
        if (!Matches(run + RunItemCount, RunItemCountCode) || !Matches(run + RunRowCount, RunRowCountCode)
            || !Matches(run + RunRowCountEnd, RunRowCountEndCode) || !Matches(run + RunIdle, RunIdleCode)
            || !Matches(slots[VtIdle / 8], IdleCode))
        {
            Logger.Warning("The Practice menu's loop is different: changed plugin entries show the next time the menu opens.");
            return;
        }

        _countItems = (delegate* unmanaged<nint, int, int>)slots[VtItemCount / 8];
        _updateHelp = (delegate* unmanaged<nint, void>)slots[VtHelp / 8];
        _drawItems = (delegate* unmanaged<nint, int, void>)slots[VtDrawItems / 8];
        _drawRows = (delegate* unmanaged<nint, int, void>)slots[VtDrawRows / 8];
        _setItemCursor = (delegate* unmanaged<nint, int, int, void>)slots[VtSetItemCursor / 8];
        _refresh = OnRefresh;
        var state = (IdleState*)memory;
        *state = new IdleState
        {
            LoopReturn = run + RunIdleReturn,
            Refresh = Marshal.GetFunctionPointerForDelegate(_refresh),
        };
        var idle = WriteIdle(memory);
        if (idle == 0 || !GameFlowHooks.WriteCode((nint)(slots + VtIdle / 8), new ReadOnlySpan<byte>(&idle, sizeof(nint))))
        {
            Logger.Warning("Could not extend the Practice menu's loop: changed plugin entries show the next time the menu opens.");
            return;
        }

        _idle = state;
    }

    /// <summary>
    /// Finds the menu, its functions and every read of its arrays outside the builder, and checks that each is the expected instruction with
    /// the expected address. Changes nothing. Returns what is wrong, or null.
    /// </summary>
    /// <remarks>Left alone: two reads that only test whether the first row is the end row (+5F723DE and +5F9857F), which is the
    /// same in both arrays; and +5F84AD6 and +5F8C6E0, which have the address of the item lists as the end of the table
    /// before them.</remarks>
    private string? FindSites(
        SigScanner scanner, out nint vtable, out nint buildItems, out nint showOptions, out nint wait, out Site[] sites)
    {
        sites = [];
        vtable = buildItems = showOptions = wait = 0;
        if (!scanner.TryScan(MenuVtable, out var constructor))
        {
            return "menu class not found";
        }

        vtable = scanner.ResolveRelative(constructor + 5, 3, 7);
        if (!scanner.Contains(vtable) || !scanner.Contains(vtable + VtWaitDecide))
        {
            return "menu class is outside the game";
        }

        var slots = (nint*)vtable;
        foreach (var slot in (ReadOnlySpan<int>)[VtRun, VtOpen, VtItemCount, VtBuild, VtDispatch, VtCheckItem, VtHelp, VtMoveItem,
                     VtIdle, VtDrawItems, VtDrawRows, VtSetItemCursor, VtSetLayer, VtSetItemText, VtPlayDecide, VtWaitDecide])
        {
            if (!scanner.Contains(slots[slot / 8]))
            {
                return $"menu function 0x{slot:X} is outside the game";
            }
        }

        if (!scanner.TryScan(DrawRows, out var drawRows) || !scanner.TryScan(SelectItem, out var selectItem)
            || !scanner.TryScan(BuildItems, out buildItems) || !scanner.TryScan(ShowDescription, out var showDescription))
        {
            return "menu functions not found";
        }

        var run = slots[VtRun / 8];
        var itemCount = slots[VtItemCount / 8];
        if (!Matches(run + RunRows, [0x48, 0x8D, 0x05]) || !Matches(itemCount + CountItemLists, [0x48, 0x8D, 0x15]))
        {
            return "the menu's rows not found";
        }

        var gameRows = scanner.ResolveRelative(run + RunRows, 3, 7) - 0x10;
        var gameItemLists = scanner.ResolveRelative(itemCount + CountItemLists, 3, 7);
        var build = slots[VtBuild / 8];
        if (!scanner.Contains(build + BuilderSize) || !HasLea(build, [0x48, 0x8D, 0x35], gameRows)
            || !HasLea(build, [0x4C, 0x8D, 0x3D], gameItemLists))
        {
            return "the builder is different";
        }

        if (!scanner.TryScan(GameFlowHooks.FiberWait, out wait) || !Matches(slots[VtSetItemText / 8], SetItemTextCode))
        {
            return "item functions not found";
        }

        var showOptionsCall = slots[VtDispatch / 8] + DispatchShowOptions;
        if (!Matches(showOptionsCall, ShowOptionsCall))
        {
            return "the dispatcher is different";
        }

        showOptions = scanner.ResolveRelative(showOptionsCall + ShowOptionsCall.Length - 1, 1, 5);
        if (!scanner.Contains(showOptions) || !Matches(showOptions, ShowOptionsCode))
        {
            return "the list of options is different";
        }

        _gameRows = (PracticeMenuRow*)gameRows;
        _gameItemLists = (PracticeMenuRow**)gameItemLists;

        var dispatch = slots[VtDispatch / 8];
        var checkItem = slots[VtCheckItem / 8];
        sites =
        [
            // Rows: the label is at 0, the description at 8, the ID at 10h, the disabled flag at 12h.
            new(run + RunRows, [0x48, 0x8D, 0x05], false, false, 0x10),                   // +5F723EC lea rax
            new(run + 0x54D, [0x41, 0x80, 0xBC, 0xCC], true, false, 0x12),              // +5F725ED cmp byte [r12+rcx*8], 0
            new(run + 0x56D, [0x41, 0x80, 0xBC, 0xCC], true, false, 0x12),              // +5F7260D
            new(run + 0x593, [0x41, 0x80, 0xBC, 0xCC], true, false, 0x12),              // +5F72633
            new(run + 0x627, [0x4F, 0x8B, 0x84, 0xC4], true, false, 0x08),              // +5F726C7 mov r8, [r12+r8*8]
            new(checkItem + 0x38, [0x41, 0x0F, 0xB7, 0xB4, 0xC7], true, false, 0x10),   // +5F80D68 movzx esi, [r15+rax*8]
            new(dispatch + 0xBA, [0x0F, 0xB7, 0x9C, 0xCA], true, false, 0x10),          // +5F88EEA movzx ebx, [rdx+rcx*8]
            new(showDescription + 0x5B, [0x4F, 0x8B, 0x84, 0xC3], true, false, 0x08),   // +5F8FDBB mov r8, [r11+r8*8]
            new(drawRows + 0x88, [0x48, 0x8D, 0x05], false, false, 0x10),               // +5F98588 lea rax
            new(drawRows + 0xBE, [0x48, 0x8D, 0x35], false, false, 0),                  // +5F985BE lea rsi

            // Item lists.
            new(slots[VtMoveItem / 8] + 0x46, [0x4B, 0x8B, 0x8C, 0xC1], true, true, 0), // +5F6FCE6 mov rcx, [r9+r8*8]
            new(itemCount + CountItemLists, [0x48, 0x8D, 0x15], false, true, 0),     // +5F7CCF2 lea rdx
            new(checkItem + 0x44, [0x49, 0x8B, 0xAC, 0xDF], true, true, 0),             // +5F80D74 mov rbp, [r15+rbx*8]
            new(dispatch + 0xA9, [0x48, 0x8B, 0x84, 0xDA], true, true, 0),              // +5F88ED9 mov rax, [rdx+rbx*8]
            new(showDescription + 0x2D, [0x4F, 0x8B, 0x84, 0xC3], true, true, 0),       // +5F8FD8D mov r8, [r11+r8*8]
            new(selectItem + 0x153, [0x4C, 0x8D, 0x0D], false, true, 0),                // +5F91823 lea r9
            new(buildItems + 0x7C, [0x48, 0x8B, 0xB4, 0xFE], true, true, 0),            // +5F92C2C mov rsi, [rsi+rdi*8]
            new(slots[VtHelp / 8] + 0x2D, [0x4B, 0x8B, 0x84, 0xCA], true, true, 0),     // +5F98A5D mov rax, [r10+r9*8]
        ];

        foreach (var site in sites)
        {
            if (!Matches(site.Address, site.Opcode))
            {
                return $"different code at +{site.Address - scanner.ModuleBase:X}";
            }

            var target = *(int*)site.Operand + (site.IsFromImageBase ? scanner.ModuleBase : site.Operand + sizeof(int));
            if (target != TargetOf(site, (nint)_gameRows, (nint)_gameItemLists))
            {
                return $"different address at +{site.Address - scanner.ModuleBase:X}";
            }
        }

        return null;
    }

    private static bool Matches(nint address, ReadOnlySpan<byte> code) =>
        new ReadOnlySpan<byte>((void*)address, code.Length).SequenceEqual(code);

    /// <summary>Whether the builder has this <c>lea</c> of the address.</summary>
    private static bool HasLea(nint build, ReadOnlySpan<byte> opcode, nint target)
    {
        var code = new ReadOnlySpan<byte>((void*)build, BuilderSize);
        for (var at = 0; code[at..].IndexOf(opcode) is >= 0 and var next; at++)
        {
            at += next;
            var end = at + opcode.Length + sizeof(int);
            if (end <= code.Length && build + end + *(int*)(build + at + opcode.Length) == target)
            {
                return true;
            }
        }

        return false;
    }

    private static nint TargetOf(Site site, nint rows, nint itemLists) => (site.IsItemLists ? itemLists : rows) + site.Field;

    /// <summary>Points every site at the new arrays, or none.</summary>
    private bool MoveArrays(Site[] sites, nint imageBase)
    {
        var operands = new int[sites.Length];
        for (var i = 0; i < sites.Length; i++)
        {
            var from = sites[i].IsFromImageBase ? imageBase : sites[i].Operand + sizeof(int);
            var offset = TargetOf(sites[i], (nint)_rows, (nint)_itemLists) - from;
            if (offset != (int)offset)
            {
                return false;
            }

            operands[i] = (int)offset;
        }

        var originals = Array.ConvertAll(sites, static s => *(int*)s.Operand);
        for (var i = 0; i < sites.Length; i++)
        {
            if (WriteOperand(sites[i], operands[i]))
            {
                continue;
            }

            while (--i >= 0)
            {
                WriteOperand(sites[i], originals[i]);
            }

            return false;
        }

        return true;
    }

    private static bool WriteOperand(Site site, int value) =>
        GameFlowHooks.WriteCode(site.Operand, new ReadOnlySpan<byte>(&value, sizeof(int)));

    /// <summary>
    /// Writes the function that takes the dispatcher's place: <c>bool (menu, fiber, int row, int item, bool* rebuild,
    /// bool* valuesChanged)</c>, true to close the menu. Returns its address, or 0 when it can't be used. The part for the game's
    /// rows uses no stack and is gone from it when the original runs. The part for plugin rows waits in the fiber, so a C++
    /// exception can pass through it, for which it has unwind data.
    /// </summary>
    private static nint WriteDispatcher(nint address)
    {
        // Offsets are from the start of DispatchState.
        ReadOnlySpan<byte> code =
        [
            0x49, 0x63, 0xC0,                                            // 70 movsxd rax, r8d
            0x48, 0x8D, 0x04, 0x40,                                      // 73 lea rax, [rax + rax*2]
            0x4C, 0x8B, 0x15, 0x82, 0xFF, 0xFF, 0xFF,                    // 77 mov r10, [Rows]
            0x41, 0x0F, 0xBF, 0x44, 0xC2, 0x10,                          // 7E movsx eax, word [r10 + rax*8 + 10h]
            0x3D, 0x00, 0x40, 0x00, 0x00,                                // 84 cmp eax, 4000h
            0x7D, 0x06,                                                  // 89 jge ours
            0xFF, 0x25, 0x7F, 0xFF, 0xFF, 0xFF,                          // 8B jmp [Original]
            0x53,                                                        // 91 ours: push rbx
            0x56,                                                        // 92 push rsi
            0x57,                                                        // 93 push rdi
            0x48, 0x83, 0xEC, 0x60,                                      // 94 sub rsp, 60h
            0x48, 0x8B, 0xD9,                                            // 98 mov rbx, rcx
            0x48, 0x8B, 0xF2,                                            // 9B mov rsi, rdx
            0x8B, 0xF8,                                                  // 9E mov edi, eax
            0x48, 0x8B, 0x8C, 0x24, 0xA0, 0x00, 0x00, 0x00,              // A0 mov rcx, [rsp + A0h]
            0xC6, 0x01, 0x00,                                            // A8 mov byte [rcx], 0
            0x48, 0x8B, 0x8C, 0x24, 0xA8, 0x00, 0x00, 0x00,              // AB mov rcx, [rsp + A8h]
            0xC6, 0x01, 0x00,                                            // B3 mov byte [rcx], 0
            0xC7, 0x05, 0x84, 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00,  // B6 mov dword [IsRebuild], 0
            0x83, 0x3D, 0x79, 0xFF, 0xFF, 0xFF, 0x00,                    // C0 cmp dword [IsHeld], 0
            0x0F, 0x85, 0x2D, 0x01, 0x00, 0x00,                          // C7 jne return
            0x4D, 0x63, 0xC0,                                            // CD movsxd r8, r8d
            0x4C, 0x8B, 0x15, 0x31, 0xFF, 0xFF, 0xFF,                    // D0 mov r10, [ItemLists]
            0x4F, 0x8B, 0x14, 0xC2,                                      // D7 mov r10, [r10 + r8*8]
            0x33, 0xC0,                                                  // DB xor eax, eax
            0x66, 0x41, 0x83, 0x7A, 0x10, 0x00,                          // DD cmp word [r10 + 10h], 0
            0x0F, 0x84, 0xA8, 0x00, 0x00, 0x00,                          // E3 je choose
            0x49, 0x63, 0xC1,                                            // E9 movsxd rax, r9d
            0x48, 0x8D, 0x04, 0x40,                                      // EC lea rax, [rax + rax*2]
            0x4D, 0x8D, 0x14, 0xC2,                                      // F0 lea r10, [r10 + rax*8]
            0x41, 0x80, 0x7A, 0x12, 0x00,                                // F4 cmp byte [r10 + 12h], 0
            0x0F, 0x85, 0xFB, 0x00, 0x00, 0x00,                          // F9 jne return
            0x41, 0x0F, 0xBF, 0x7A, 0x10,                                // FF movsx edi, word [r10 + 10h]
            0x49, 0x63, 0x42, 0x14,                                      // 104 movsxd rax, dword [r10 + 14h]
            0x85, 0xC0,                                                  // 108 test eax, eax
            0x0F, 0x88, 0xEA, 0x00, 0x00, 0x00,                          // 10A js return
            0x74, 0x5F,                                                  // 110 je action
            0x48, 0xC1, 0xE0, 0x04,                                      // 112 shl rax, 4
            0x48, 0x03, 0x05, 0x0B, 0xFF, 0xFF, 0xFF,                    // 116 add rax, [Selections]
            0x4C, 0x8B, 0x00,                                            // 11D mov r8, [rax]
            0x4C, 0x89, 0x44, 0x24, 0x50,                                // 120 mov [rsp + 50h], r8
            0x8B, 0x48, 0x08,                                            // 125 mov ecx, dword [rax + 8]
            0x89, 0x4C, 0x24, 0x20,                                      // 128 mov dword [rsp + 20h], ecx
            0x8B, 0x48, 0x0C,                                            // 12C mov ecx, dword [rax + Ch]
            0x89, 0x4C, 0x24, 0x48,                                      // 12F mov dword [rsp + 48h], ecx
            0x48, 0x8D, 0x4C, 0x24, 0x48,                                // 133 lea rcx, [rsp + 48h]
            0x48, 0x89, 0x4C, 0x24, 0x28,                                // 138 mov [rsp + 28h], rcx
            0x89, 0x7C, 0x24, 0x30,                                      // 13D mov dword [rsp + 30h], edi
            0xC6, 0x44, 0x24, 0x38, 0x00,                                // 141 mov byte [rsp + 38h], 0
            0xC6, 0x44, 0x24, 0x40, 0x00,                                // 146 mov byte [rsp + 40h], 0
            0x48, 0x8B, 0xD6,                                            // 14B mov rdx, rsi
            0x48, 0x8B, 0xCB,                                            // 14E mov rcx, rbx
            0xFF, 0x15, 0xC1, 0xFE, 0xFF, 0xFF,                          // 151 call [ShowOptions]
            0x84, 0xC0,                                                  // 157 test al, al
            0x0F, 0x84, 0x9B, 0x00, 0x00, 0x00,                          // 159 je return
            0x48, 0x63, 0x44, 0x24, 0x48,                                // 15F movsxd rax, dword [rsp + 48h]
            0x48, 0xC1, 0xE0, 0x05,                                      // 164 shl rax, 5
            0x48, 0x03, 0x44, 0x24, 0x50,                                // 168 add rax, [rsp + 50h]
            0x8B, 0x00,                                                  // 16D mov eax, dword [rax]
            0xEB, 0x20,                                                  // 16F jmp choose
            0x48, 0x8B, 0x03,                                            // 171 action: mov rax, [rbx]
            0x41, 0x8B, 0xD1,                                            // 174 mov edx, r9d
            0x48, 0x8B, 0xCB,                                            // 177 mov rcx, rbx
            0xFF, 0x90, 0x68, 0x03, 0x00, 0x00,                          // 17A call [rax + 368h]
            0x48, 0x8B, 0x03,                                            // 180 mov rax, [rbx]
            0x48, 0x8B, 0xD6,                                            // 183 mov rdx, rsi
            0x48, 0x8B, 0xCB,                                            // 186 mov rcx, rbx
            0xFF, 0x90, 0x70, 0x03, 0x00, 0x00,                          // 189 call [rax + 370h]
            0x33, 0xC0,                                                  // 18F xor eax, eax
            0x89, 0x05, 0xA5, 0xFE, 0xFF, 0xFF,                          // 191 choose: mov dword [ChosenOption], eax
            0x65, 0x48, 0x8B, 0x04, 0x25, 0x20, 0x00, 0x00, 0x00,        // 197 mov rax, qword gs:[20h]
            0x48, 0x89, 0x05, 0x89, 0xFE, 0xFF, 0xFF,                    // 1A0 mov [Fiber], rax
            0x89, 0x3D, 0x8B, 0xFE, 0xFF, 0xFF,                          // 1A7 mov dword [ChosenId], edi
            0x48, 0x8B, 0xCE,                                            // 1AD wait: mov rcx, rsi
            0xBA, 0x01, 0x00, 0x00, 0x00,                                // 1B0 mov edx, 1
            0xFF, 0x15, 0x65, 0xFE, 0xFF, 0xFF,                          // 1B5 call [Wait]
            0x8B, 0x15, 0x8F, 0xFE, 0xFF, 0xFF,                          // 1BB mov edx, dword [PageId]
            0x85, 0xD2,                                                  // 1C1 test edx, edx
            0x74, 0x13,                                                  // 1C3 je no page
            0x48, 0x8B, 0xCE,                                            // 1C5 mov rcx, rsi
            0xFF, 0x15, 0x7A, 0xFE, 0xFF, 0xFF,                          // 1C8 call [RunPage]
            0xC7, 0x05, 0x78, 0xFE, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00,  // 1CE mov dword [PageId], 0
            0x83, 0x3D, 0x59, 0xFE, 0xFF, 0xFF, 0x00,                    // 1D8 no page: cmp dword [ChosenId], 0
            0x75, 0xCC,                                                  // 1DF jne wait
            0x83, 0x3D, 0x58, 0xFE, 0xFF, 0xFF, 0x00,                    // 1E1 cmp dword [IsHeld], 0
            0x75, 0xC3,                                                  // 1E8 jne wait
            0x8B, 0x05, 0x54, 0xFE, 0xFF, 0xFF,                          // 1EA mov eax, dword [IsRebuild]
            0x48, 0x8B, 0x8C, 0x24, 0xA0, 0x00, 0x00, 0x00,              // 1F0 mov rcx, [rsp + A0h]
            0x88, 0x01,                                                  // 1F8 mov byte [rcx], al
            0x33, 0xC0,                                                  // 1FA return: xor eax, eax
            0x48, 0x83, 0xC4, 0x60,                                      // 1FC add rsp, 60h
            0x5F,                                                        // 200 pop rdi
            0x5E,                                                        // 201 pop rsi
            0x5B,                                                        // 202 pop rbx
            0xC3,                                                        // 203 ret
        ];
        ReadOnlySpan<byte> unwind =
        [
            0x01, 0x07, 0x04, 0x00, // version 1, 7 bytes of prolog, 4 codes
            0x07, 0xB2,             // sub rsp, 60h
            0x03, 0x70,             // push rdi
            0x02, 0x60,             // push rsi
            0x01, 0x30,             // push rbx
        ];

        code.CopyTo(new Span<byte>((void*)(address + DispatchCode), code.Length));
        unwind.CopyTo(new Span<byte>((void*)(address + DispatchUnwindInfo), unwind.Length));
        var function = (uint*)(address + DispatchFunctionTable);
        function[0] = DispatchFrameCode;
        function[1] = (uint)(DispatchCode + code.Length);
        function[2] = DispatchUnwindInfo;
        return GameFlowHooks.RtlAddFunctionTable((nint)function, 1, (ulong)address) ? address + DispatchCode : 0;
    }

    /// <summary>
    /// Writes the function for <see cref="VtIdle"/>: <c>void (menu)</c>. It uses two things of its caller, the menu's loop: rbp, to
    /// get at the number of rows, and r15, which has the number of items. Returns its address, or 0 when it can't be used.
    /// </summary>
    private static nint WriteIdle(nint address)
    {
        // Offsets are from the start of IdleState.
        ReadOnlySpan<byte> code =
        [
            0x48, 0x8B, 0x04, 0x24,                          // 30 mov rax, [rsp]
            0x48, 0x3B, 0x05, 0xC5, 0xFF, 0xFF, 0xFF,        // 34 cmp rax, [LoopReturn]
            0x75, 0x09,                                      // 3B jne return
            0x83, 0x3D, 0xCC, 0xFF, 0xFF, 0xFF, 0x00,        // 3D cmp dword [IsStale], 0
            0x75, 0x01,                                      // 44 jne refresh
            0xC3,                                            // 46 return: ret
            0x48, 0x83, 0xEC, 0x28,                          // 47 refresh: sub rsp, 28h
            0x48, 0x8D, 0x55, 0xDC,                          // 4B lea rdx, [rbp - 24h]
            0x45, 0x8B, 0xC7,                                // 4F mov r8d, r15d
            0xFF, 0x15, 0xB0, 0xFF, 0xFF, 0xFF,              // 52 call [Refresh]
            0x44, 0x8B, 0xF8,                                // 58 mov r15d, eax
            0x48, 0x83, 0xC4, 0x28,                          // 5B add rsp, 28h
            0xC3,                                            // 5F ret
        ];
        ReadOnlySpan<byte> unwind =
        [
            0x01, 0x04, 0x01, 0x00, // version 1, 4 bytes of prolog, 1 code
            0x04, 0x42,             // sub rsp, 28h
        ];

        code.CopyTo(new Span<byte>((void*)(address + IdleCodeStart), code.Length));
        unwind.CopyTo(new Span<byte>((void*)(address + IdleUnwindInfo), unwind.Length));
        var function = (uint*)(address + IdleFunctionTable);
        function[0] = IdleFrameCode;
        function[1] = (uint)(IdleCodeStart + code.Length);
        function[2] = IdleUnwindInfo;
        return GameFlowHooks.RtlAddFunctionTable((nint)function, 1, (ulong)address) ? address + IdleCodeStart : 0;
    }

    /// <summary>Gives the entry or sub entry its ID. Entries are shown in the order they were added, with
    /// <see cref="PracticeMenuEntry.IsLast"/> ones after the others.</summary>
    public void Add(PracticeMenuItem item)
    {
        lock (_gate)
        {
            if (_nextItemId > short.MaxValue)
            {
                throw new InvalidOperationException("Too many Practice menu entries were added since the game started.");
            }

            item.ItemId = _nextItemId++;
            _items[item.ItemId] = item;
            _textIds[item.ItemId] = (
                Marshal.StringToHGlobalAnsi($"{TextIdPrefix}{item.ItemId}"),
                Marshal.StringToHGlobalAnsi($"{DescriptionIdPrefix}{item.ItemId}"));
            foreach (var option in (item as PracticeMenuSelection)?.Options ?? [])
            {
                option.Id = _nextOptionId++;
                _options[option.Id] = option;
                _optionTextIds[option.Id] = (
                    Marshal.StringToHGlobalAnsi($"{OptionTextIdPrefix}{option.Id}"),
                    Marshal.StringToHGlobalAnsi($"{OptionDescriptionIdPrefix}{option.Id}"));
            }
        }

        _isChanged = true;
    }

    public void Remove(PracticeMenuItem item)
    {
        lock (_gate)
        {
            _items.Remove(item.ItemId);
            foreach (var option in (item as PracticeMenuSelection)?.Options ?? [])
            {
                _options.Remove(option.Id);
            }
        }

        _isChanged = true;
    }

    /// <summary>An entry, sub entry or option has changed.</summary>
    public void MarkChanged() => _isChanged = true;

    private PracticeMenuSelection.Option? FindOption(int id)
    {
        lock (_gate)
        {
            return _options.GetValueOrDefault(id);
        }
    }

    private PracticeMenuItem? Find(int itemId)
    {
        lock (_gate)
        {
            return _items.GetValueOrDefault(itemId);
        }
    }

    private void OnTick(FrameworkUpdate update)
    {
        PrepareLists();

        // Handlers can outlast the menu. Its fiber must not stay blocked then: the game may use it for another screen.
        if (_hold is { } hold && IsGone(hold))
        {
            Release(hold);
        }

        if (_hold is null && _hasBuilt)
        {
            while (_retired is { } lists)
            {
                _retired = lists.Next;
                lists.Free();
            }
        }

        _hasOpened = false;

        var hovered = _pendingHover;
        _pendingHover = 0;
        if (hovered != 0)
        {
            Find(hovered)?.RaiseHovered();
        }

        if (_dispatch->ChosenId != 0)
        {
            Trigger(Find(_dispatch->ChosenId));
        }
    }

    /// <summary>Runs the handlers of what the player chose, with the menu on hold until they are done.</summary>
    /// <param name="item">What was chosen; null when it was removed since.</param>
    private void Trigger(PracticeMenuItem? item)
    {
        var option = _dispatch->ChosenOption;
        var hold = new Hold(_menu, _dispatch->Fiber, _screen!());
        _hold = hold;
        _dispatch->IsHeld = 1;
        _dispatch->ChosenId = 0;
        _modals!.Block(hold.Fiber);
        var handlers = item switch
        {
            PracticeMenuEntry entry => entry.RaiseTriggered(),
            PracticeMenuAction action => action.RaiseTriggered(),
            PracticeMenuSelection selection => selection.Pick(option),
            _ => Task.CompletedTask,
        };
        handlers.ContinueWith(_ => _framework!.RunOnTick(() =>
        {
            Release(hold);
            return true;
        }, TimeSpan.Zero, UnblockDelayTicks, CancellationToken.None), TaskScheduler.Default);
    }

    private void Release(Hold hold)
    {
        if (_hold != hold)
        {
            return; // released before, because the menu was gone
        }

        if (!IsGone(hold))
        {
            PrepareLists();
            if (_prepared != _shownItems)
            {
                ShowPrepared();
                LeaveEmptyList(hold.Menu);
                _dispatch->IsRebuild = 1;
            }
        }

        _hold = null;
        _dispatch->PageId = 0; // still set when the game ended the fiber while a page was open
        _dispatch->IsHeld = 0;
        if (!hold.HasPage)
        {
            _modals!.Unblock(hold.Fiber);
        }

        ShowWindow(hold, true);
    }

    /// <summary>Lets <see cref="StartPage"/> work.</summary>
    /// <param name="runPage">Native <c>void (fiber, uint page ID)</c>, which waits in the fiber until the page has closed.</param>
    public void SetPageRunner(nint runPage)
    {
        if (IsInstalled)
        {
            _dispatch->RunPage = runPage;
        }
    }

    /// <summary>Whether <see cref="StartPage"/> can open a page now: handlers are running, and no page is open. Game thread.</summary>
    public bool CanStartPage =>
        IsInstalled && _dispatch->RunPage != 0 && _dispatch->PageId == 0 && _hold is { HasPage: false } hold && !IsGone(hold);

    /// <summary>Whether the page of <see cref="StartPage"/> is still there, or about to come. Game thread.</summary>
    public bool IsPageRunning => IsInstalled && _dispatch->PageId != 0;

    /// <summary>Opens an Options page in the menu's fiber, with the menu itself still on hold. Only when
    /// <see cref="CanStartPage"/>. Game thread.</summary>
    /// <returns>What to call once the page has closed, or was given up.</returns>
    public Action StartPage(uint pageId)
    {
        var hold = _hold!;
        hold.HasPage = true;
        _modals!.Unblock(hold.Fiber); // the page and its modals work in it
        _dispatch->PageId = pageId;
        return () =>
        {
            if (_hold == hold && hold.HasPage)
            {
                hold.HasPage = false;
                _modals.Block(hold.Fiber);
            }
        };
    }

    /// <summary>Takes back a page that the menu's fiber has not opened yet. Game thread.</summary>
    public void CancelPage() => _dispatch->PageId = 0;

    /// <summary>Has the menu show the items as they are now, from the next time it is built.</summary>
    private void ShowPrepared()
    {
        if (_shownItems != _shownRows)
        {
            Retire(_shownItems);
        }

        _shownItems = _prepared;
        _dispatch->Selections = _shownItems.Selections;
    }

    /// <summary>Can run inside the menu's fiber.</summary>
    private void Retire(PracticeMenuLists lists)
    {
        if (lists == PracticeMenuLists.Empty)
        {
            return;
        }

        lists.Next = _retired;
        _retired = lists;
        _hasBuilt = false;
    }

    /// <summary>Puts the cursor back in the left column when the handlers left nothing in the list it was in.</summary>
    private void LeaveEmptyList(nint menu)
    {
        var layer = (int*)(menu + LayerOffset);
        var row = *(int*)(menu + RowCursorOffset);
        if (*layer == 1 && row >= 0 && row < RowCapacity && _rows[row].Id >= FirstItemId
            && _shownItems.ItemsOf(_rows[row].Id) == null)
        {
            *layer = 0;
            _setLayer(menu, 0);
        }
    }

    /// <summary>The menu has closed since: it opened again, or the game went to another screen.</summary>
    private bool IsGone(Hold hold) => _hasOpened || _screen!() != hold.Screen;

    private void OnModalOpened()
    {
        if (_hold is { } hold)
        {
            ShowWindow(hold, false);
        }
    }

    private void OnModalClosed()
    {
        if (_hold is not { IsHidden: true } hold)
        {
            return;
        }

        // A little later, so the menu stays away when the handler opens another modal.
        _ = _framework!.RunOnTick(() =>
        {
            if (_hold == hold && !_modals!.IsBusy && !_overlay!.IsOpen)
            {
                ShowWindow(hold, true);
            }

            return true;
        }, TimeSpan.Zero, UnblockDelayTicks, CancellationToken.None);
    }

    private void ShowWindow(Hold hold, bool isShown)
    {
        if (hold.IsHidden != isShown || IsGone(hold))
        {
            return; // already so, or not this menu's window anymore
        }

        hold.IsHidden = !isShown;
        _showWindow(hold.Menu, isShown ? (byte)1 : (byte)0);
    }

    private void PrepareLists()
    {
        if (!_isChanged)
        {
            return;
        }

        _isChanged = false; // before reading, so a change made meanwhile is seen next time
        PracticeMenuLists lists;
        int left;
        lock (_gate)
        {
            var visible = _items.Values.OfType<PracticeMenuEntry>().Where(static e => e.Visible).OrderBy(static e => e.ItemId).ToArray();
            var last = Array.FindAll(visible, static e => e.IsLast);
            var others = Array.FindAll(visible, static e => !e.IsLast);
            left = others.Length + last.Length - MaxEntries;
            lists = PracticeMenuLists.Create(
                [.. others.Take(MaxEntries - last.Length), .. last], id => _textIds[id], id => _optionTextIds[id], _noText);
        }

        if (_prepared != _shownItems && _prepared != _shownRows)
        {
            _prepared.Free(); // the menu never had it
        }

        _prepared = lists;
        if (_idle != null)
        {
            _idle->IsStale = 1; // no effect while the menu is closed
        }

        if (left > 0 && !_isFull)
        {
            Logger.Warning($"The Practice menu has room for {MaxEntries} entries: {left} of plugins will not appear.");
        }

        _isFull = left > 0;
    }

    /// <summary>Runs inside the menu's fiber. Takes the plugin rows the menu shows until it closes.</summary>
    private void OnOpen(nint menu)
    {
        ShowPreparedRows();
        _hoveredItem = 0; // the row the cursor starts on counts as hovered again
        _menu = menu;
        _hasOpened = true;
        _open!.Original(menu);
    }

    /// <summary>Has the menu show the rows and their items as they are now, from the next time it is built.</summary>
    private void ShowPreparedRows()
    {
        if (_idle != null)
        {
            _idle->IsStale = 0;
        }

        if (_prepared != _shownItems)
        {
            ShowPrepared();
        }

        if (_shownRows != _shownItems)
        {
            Retire(_shownRows);
            _shownRows = _shownItems;
        }
    }

    /// <summary>Runs inside the menu's fiber, between two frames of its loop, when plugin entries have changed. Draws them again
    /// and keeps the cursor on what it was on, or on what follows when that is gone.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="rowCount">The number of rows that the loop works with.</param>
    /// <param name="itemCount">The number of items of the current row that the loop works with.</param>
    /// <returns>The new number of items.</returns>
    private int OnRefresh(nint menu, int* rowCount, int itemCount)
    {
        var layer = (int*)(menu + LayerOffset);
        var row = (int*)(menu + RowCursorOffset);
        var item = (int*)(menu + ItemCursorOffset);
        if (_hold is not null || *layer is < 0 or > 1 || *row < 0 || *row >= RowCapacity)
        {
            return itemCount; // tried again in the next frame: the game's third column is open
        }

        Span<short> oldRows = stackalloc short[RowCapacity];
        for (var i = 0; i < RowCapacity; i++)
        {
            oldRows[i] = _rows[i].Id;
        }

        // Pointers into the old lists stay good until the next engine tick at least.
        var oldRow = *row;
        var oldItem = *item;
        var oldItems = PluginItemsAt(oldRow, out var oldItemCount);
        var isSameRows = PracticeMenuLists.HasSameRows(_shownRows, _prepared);

        ShowPreparedRows();
        OnBuild(menu);

        var count = 0;
        while (count < RowCapacity && _rows[count].Id != 0)
        {
            count++;
        }

        *row = PracticeMenuLists.Follow(oldRows, oldRow, _rows, count);
        var isSameRow = _rows[*row].Id == oldRows[oldRow];
        if (!isSameRow)
        {
            *layer = 0;
            *item = 0;
        }
        else if (oldItems != null)
        {
            var items = PluginItemsAt(*row, out var newItemCount);
            if (items == null)
            {
                *layer = 0;
                *item = 0;
            }
            else
            {
                Span<short> oldIds = stackalloc short[Math.Min(oldItemCount, 256)];
                for (var i = 0; i < oldIds.Length; i++)
                {
                    oldIds[i] = oldItems[i].Id;
                }

                *item = PracticeMenuLists.Follow(oldIds, oldItem, items, newItemCount);
            }
        }

        // In the order of the loop when the menu opens.
        *rowCount = count;
        if (!isSameRows)
        {
            _drawRows(menu, *row);
        }

        _drawItems(menu, *row);
        itemCount = _countItems(menu, *row);
        if (itemCount > 0)
        {
            _setItemCursor(menu, *item, itemCount);
        }

        _updateHelp(menu);
        _setLayer(menu, *layer); // also shows the description
        return itemCount;
    }

    /// <summary>Runs inside the menu's fiber, many times while it is open.</summary>
    private void OnBuild(nint menu)
    {
        _build!.Original(menu);

        var gameCount = 0;
        var insertAt = -1;
        var isFullMenu = false;
        for (; gameCount < GameRowCapacity - 1 && _gameRows[gameCount].Id != 0; gameCount++)
        {
            var id = _gameRows[gameCount].Id;
            isFullMenu |= id == FullMenuId;
            if (id == ReturnToMainMenuId)
            {
                insertAt = gameCount;
            }
        }

        var added = IsInstalled && isFullMenu && insertAt >= 0 ? _shownRows.Rows.Length : 0;
        var count = gameCount + added;
        for (var i = 0; i < RowCapacity; i++)
        {
            if (i >= count)
            {
                _rows[i] = *_emptyList;
                _itemLists[i] = _emptyList;
            }
            else if (added != 0 && i >= insertAt && i < insertAt + added)
            {
                _rows[i] = _shownRows.Rows[i - insertAt];
                var items = _shownItems.ItemsOf(_rows[i].Id);
                _itemLists[i] = items == null ? _emptyList : items;
            }
            else
            {
                var from = added != 0 && i >= insertAt ? i - added : i;
                _rows[i] = _gameRows[from];
                _itemLists[i] = _gameItemLists[from];
            }
        }

        // The menu keeps its cursor while it is closed, so it can be past the end when there are fewer entries now.
        var cursor = (int*)(menu + RowCursorOffset);
        if (count != 0 && *cursor >= count)
        {
            *cursor = 0;
        }

        // The same for the items, which can also change while it is open.
        var itemCursor = (int*)(menu + ItemCursorOffset);
        if (PluginItemsAt(*cursor, out var itemCount) != null && *itemCursor >= itemCount)
        {
            *itemCursor = 0;
        }

        _hasBuilt = true;
    }

    /// <summary>The items of a row, or null when it has none or is not a plugin row.</summary>
    private PracticeMenuRow* PluginItemsAt(int row, out int count)
    {
        count = 0;
        if (row < 0 || row >= RowCapacity || _rows[row].Id < FirstItemId)
        {
            return null;
        }

        var items = _itemLists[row];
        while (items[count].Id != 0)
        {
            count++;
        }

        return count == 0 ? null : items;
    }

    /// <summary>Runs inside the menu's fiber when the items of a row are about to be drawn. The game sets their labels.</summary>
    private void OnBuildItems(nint menu, int row)
    {
        _buildItems!.Original(menu, row);

        var items = PluginItemsAt(row, out var count);
        if (items == null)
        {
            return;
        }

        var drawn = *(nint*)(menu + DrawnItemsOffset);
        var drawnCount = (*(nint*)(menu + DrawnItemsOffset + sizeof(nint)) - drawn) / DrawnItemSize;
        for (var i = 0; i < count && i < drawnCount; i++)
        {
            if (items[i].Selection <= 0)
            {
                continue;
            }

            var selection = _shownItems.Selections[items[i].Selection];
            if (selection.Count == 0)
            {
                continue;
            }

            var option = selection.Options[selection.Selected];
            var length = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)option.LabelId).Length;

            // A capacity of 16 or more says that the text is outside the string.
            var text = new StdString { Text = option.LabelId, Length = length, Capacity = Math.Max(length, 0x10) };
            _setItemText(menu, i, ValueText, 0, &text, 0, 0, 0x400);
            *(byte*)(drawn + i * DrawnItemSize + DrawnItemIsDefaultOffset) = option.IsDefault;
        }
    }

    /// <summary>Runs inside the menu's fiber after every cursor move and every choice.</summary>
    private void OnHelp(nint menu)
    {
        _help!.Original(menu);

        var row = *(int*)(menu + RowCursorOffset);
        if (row < 0 || row >= RowCapacity)
        {
            return;
        }

        int id = _rows[row].Id;
        var layer = *(int*)(menu + LayerOffset);
        if (layer != 0)
        {
            var items = PluginItemsAt(row, out var count);
            var item = *(int*)(menu + ItemCursorOffset);
            if (layer != 1 || item < 0 || item >= count)
            {
                return;
            }

            id = items[item].Id;
        }

        if (id != _hoveredItem)
        {
            _hoveredItem = id;
            _pendingHover = id >= FirstItemId ? id : 0;
        }
    }
}
