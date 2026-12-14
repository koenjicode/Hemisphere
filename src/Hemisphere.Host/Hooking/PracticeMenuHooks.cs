using System.Runtime.InteropServices;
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
/// <item>A plugin row has an empty item list, which makes it an action: choosing it calls the menu's dispatcher. That one
/// waits for dialogs in the menu's fiber, and the game cancels such a wait with a C++ exception, so managed code must not be
/// on the stack. A native function takes its place in the vtable: it notes a plugin row and reports that nothing changed,
/// and jumps to the original for every other row.</item>
/// <item>The next engine tick runs the handlers, outside the fiber. Until they are done the menu's fiber reads an empty menu
/// pad (<see cref="ModalHooks.Block"/>), and the native function ignores choices, which can also come from the mouse.</item>
/// <item>Before the game confirms Return to Main Menu it plays the menu's window out, and back in when the player backs out.
/// Modals that open while handlers run do the same.</item>
/// <item>Rows only carry text IDs, resolved through <see cref="MainMenuHooks.AddTextSource"/>.</item>
/// </list>
/// The builder, open and help hooks run inside the menu's fiber, where managed code must not throw: they only copy memory
/// and write fields. They and the engine tick all run on the game thread.
/// Layouts are from static analysis of the game build with PE timestamp 1794591136.
/// </summary>
internal sealed unsafe class PracticeMenuHooks
{
    /// <summary>First row ID handed to plugin entries. The game's are below 0x100, and the field is a signed short.</summary>
    private const int FirstRowId = 0x4000;

    private const string TextIdPrefix = "HEMI_PRACTICE_";
    private const string DescriptionIdPrefix = "HEMI_PRACTICE_DESC_";

    private const int GameRowCapacity = 21; // with the end row; the game has an item list for each of the others
    private const int MaxEntries = 44;
    private const int RowCapacity = GameRowCapacity + MaxEntries;

    private const short ReturnToMainMenuId = 0x13;

    // Missing when the game only shows its short list of rows, which looks like a shared or online Practice; that menu is
    // left alone. Otherwise the game always adds this row.
    private const short FullMenuId = 9;

    private const int LayerOffset = 0x50;     // int: 0 = the cursor is in the left column
    private const int RowCursorOffset = 0x54; // int

    // Vtable of the menu, through its constructor at +5F9F880, and the slots used here.
    private const string MenuVtable =
        "E8 ?? ?? ?? ?? 48 8D 05 ?? ?? ?? ?? 48 89 03 33 C0 48 89 83 20 02 00 00 48 89 83 28 02 00 00 48 89 83 30 02 00 00 " +
        "48 89 83 38 02 00 00 48 89 83 40 02 00 00 48 89 83 48 02 00 00 48 8B C3";
    private const int VtRun = 0x20;        // +5F720A0: the menu's loop
    private const int VtOpen = 0x68;       // +5F98130: called when the menu opens, before the builder
    private const int VtItemCount = 0x140; // +5F7CCE0
    private const int VtBuild = 0x148;     // +5F73630
    private const int VtDispatch = 0x150;  // +5F88E30
    private const int VtCheckItem = 0x158; // +5F80D30
    private const int VtHelp = 0x160;      // +5F98A30: bottom bar help, after every cursor move
    private const int VtMoveItem = 0x220;  // +5F6FCA0
    private const int VtShowWindow = 0x2E8; // +5FB3570: void (menu, bool), plays the window's in or out animation

    // The start of +5FB3570, which gets the widget from the weak pointer at +0x238 and does nothing when it is gone.
    private static ReadOnlySpan<byte> ShowWindowCode =>
        [0x48, 0x89, 0x5C, 0x24, 0x08, 0x57, 0x48, 0x83, 0xEC, 0x20, 0x48, 0x8D, 0x99, 0x38, 0x02, 0x00, 0x00, 0x0F, 0xB6, 0xFA];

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

    // `lea rsi, [rows]` and `lea r15, [itemLists]` in the builder.
    private const int BuilderRows = 0x113E;
    private const int BuilderItemLists = 0x12E0;

    private const int UnblockDelayTicks = 2; // so the press that closed a modal doesn't reach the menu

    [StructLayout(LayoutKind.Explicit, Size = 0x18)]
    private struct Row
    {
        [FieldOffset(0x00)] public nint LabelId;       // const char*
        [FieldOffset(0x08)] public nint DescriptionId; // const char*
        [FieldOffset(0x10)] public short Id;           // 0 ends the list
        [FieldOffset(0x12)] public byte Disabled;
    }

    /// <summary>What the native dispatcher reads and writes; its code follows at <see cref="DispatchCodeOffset"/>.</summary>
    [StructLayout(LayoutKind.Explicit, Size = DispatchCodeOffset)]
    private struct DispatchState
    {
        [FieldOffset(0x00)] public nint Rows;
        [FieldOffset(0x08)] public nint Original;
        [FieldOffset(0x10)] public int ChosenRow; // a plugin row, until the next engine tick
        [FieldOffset(0x14)] public int IsHeld;    // nonzero while handlers run
        [FieldOffset(0x18)] public nint Fiber;    // the fiber ChosenRow was chosen in
    }

    private const int DispatchCodeOffset = 0x30;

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
    }

    [Function(CallingConventions.Microsoft)]
    public delegate void MenuFn(nint menu);

    private readonly Lock _gate = new();
    private readonly SortedDictionary<int, PracticeMenuEntry> _entries = [];
    private int _nextRowId = FirstRowId;
    private volatile bool _isChanged;
    private bool _isFull;

    // Text IDs given to the game. It keeps the pointers in rows that can outlive the entry, so they are never freed.
    private readonly Dictionary<int, (nint Label, nint Description)> _textIds = [];

    private Row* _gameRows;
    private Row** _gameItemLists;
    private Row* _rows;         // what the menu reads
    private Row** _itemLists;
    private Row* _emptyList;    // a single end row
    private Row* _preparedRows; // the plugin rows as they are now
    private int _preparedCount;
    private Row* _openRows;     // the plugin rows as they were when the menu opened
    private int _openCount;
    private DispatchState* _dispatch;

    private Hook<MenuFn>? _open;
    private Hook<MenuFn>? _build;
    private Hook<MenuFn>? _help;

    private int _hoveredRow;
    private int _pendingHover;
    private nint _menu; // the menu that opened last
    private bool _hasOpened;
    private delegate* unmanaged<nint, byte, void> _showWindow;
    private Hold? _hold;

    private Framework.Framework? _framework;
    private ModalHooks? _modals;
    private Func<GameScreen>? _screen;

    public bool IsInstalled { get; private set; }

    public void Install(SigScanner scanner, MainMenuHooks text, ModalHooks modals, Framework.Framework framework, Func<GameScreen> screen)
    {
        _framework = framework;
        _modals = modals;
        _screen = screen;

        if (FindSites(scanner, out var vtable, out var sites) is { } problem)
        {
            Logger.Warning($"No Practice menu on this game version ({problem}): IPracticeMenu entries will not appear.");
            return;
        }

        // The sites have 32-bit offsets, so the arrays have to be within 2 GB of the game. New memory is all zero: two empty
        // arrays, as the game's are before the builder has run.
        const int itemListsOffset = RowCapacity * 0x18;
        const int emptyListOffset = itemListsOffset + RowCapacity * 8;
        const int preparedOffset = emptyListOffset + 0x18;
        const int openOffset = preparedOffset + MaxEntries * 0x18;
        const int dispatchOffset = (openOffset + MaxEntries * 0x18 + 0xF) & ~0xF;
        var memory = GameFlowHooks.AllocateNear(scanner.ModuleBase, dispatchOffset + 0x100);
        if (memory == 0)
        {
            Logger.Warning("Could not allocate the Practice menu's rows: IPracticeMenu entries will not appear.");
            return;
        }

        _rows = (Row*)memory;
        _itemLists = (Row**)(memory + itemListsOffset);
        _emptyList = (Row*)(memory + emptyListOffset);
        _preparedRows = (Row*)(memory + preparedOffset);
        _openRows = (Row*)(memory + openOffset);
        var noText = Marshal.StringToHGlobalAnsi("");
        *_emptyList = new Row { LabelId = noText, DescriptionId = noText };

        var slots = (nint*)vtable;
        var dispatcher = memory + dispatchOffset + DispatchCodeOffset;
        _dispatch = (DispatchState*)(memory + dispatchOffset);
        *_dispatch = new DispatchState { Rows = (nint)_rows, Original = slots[VtDispatch / 8] };
        WriteDispatcher(dispatcher);

        // Before the sites change: from then on the menu shows what the builder hook copies.
        _open = new Hook<MenuFn>(slots[VtOpen / 8], OnOpen);
        _build = new Hook<MenuFn>(slots[VtBuild / 8], OnBuild);
        _help = new Hook<MenuFn>(slots[VtHelp / 8], OnHelp);
        _open.Enable();
        _build.Enable();
        _help.Enable();

        if (!MoveArrays(sites, scanner.ModuleBase))
        {
            Logger.Warning("Could not point the Practice menu at its new rows: IPracticeMenu entries will not appear.");
            _open.Dispose();
            _build.Dispose();
            _help.Dispose();
            return;
        }

        if (!GameFlowHooks.WriteCode(vtable + VtDispatch, new ReadOnlySpan<byte>(&dispatcher, sizeof(nint))))
        {
            // Without plugin rows the new arrays are the same as the game's, so the menu works as it did.
            Logger.Warning("Could not replace the Practice menu's dispatcher: IPracticeMenu entries will not appear.");
            return;
        }

        text.AddTextSource(TextIdPrefix, id => Find(id)?.Label);
        text.AddTextSource(DescriptionIdPrefix, id => Find(id)?.Description);
        framework.Update += OnTick;
        var showWindow = slots[VtShowWindow / 8];
        if (scanner.Contains(showWindow) && Matches(showWindow, ShowWindowCode))
        {
            _showWindow = (delegate* unmanaged<nint, byte, void>)showWindow;
            modals.Opened += OnModalOpened;
            modals.Closed += OnModalClosed;
        }
        else
        {
            Logger.Warning("The Practice menu's window function is different: the menu will stay visible behind plugin modals.");
        }

        IsInstalled = true;
        Logger.Info("Practice menu hooks installed.");
    }

    /// <summary>
    /// Finds the menu and every read of its arrays outside the builder, and checks that each is the expected instruction with
    /// the expected address. Changes nothing. Returns what is wrong, or null.
    /// </summary>
    /// <remarks>Left alone: two reads that only test whether the first row is the end row (+5F723DE and +5F9857F), which is the
    /// same in both arrays; and +5F84AD6 and +5F8C6E0, which have the address of the item lists as the end of the table
    /// before them.</remarks>
    private string? FindSites(SigScanner scanner, out nint vtable, out Site[] sites)
    {
        sites = [];
        vtable = 0;
        if (!scanner.TryScan(MenuVtable, out var constructor))
        {
            return "menu class not found";
        }

        vtable = scanner.ResolveRelative(constructor + 5, 3, 7);
        if (!scanner.Contains(vtable) || !scanner.Contains(vtable + VtMoveItem))
        {
            return "menu class is outside the game";
        }

        var slots = (nint*)vtable;
        foreach (var slot in (ReadOnlySpan<int>)[VtRun, VtOpen, VtItemCount, VtBuild, VtDispatch, VtCheckItem, VtHelp, VtMoveItem])
        {
            if (!scanner.Contains(slots[slot / 8]))
            {
                return $"menu function 0x{slot:X} is outside the game";
            }
        }

        if (!scanner.TryScan(DrawRows, out var drawRows) || !scanner.TryScan(SelectItem, out var selectItem)
            || !scanner.TryScan(BuildItems, out var buildItems) || !scanner.TryScan(ShowDescription, out var showDescription))
        {
            return "menu functions not found";
        }

        var build = slots[VtBuild / 8];
        if (!Matches(build + BuilderRows, [0x48, 0x8D, 0x35]) || !Matches(build + BuilderItemLists, [0x4C, 0x8D, 0x3D]))
        {
            return "the builder is different";
        }

        _gameRows = (Row*)scanner.ResolveRelative(build + BuilderRows, 3, 7);
        _gameItemLists = (Row**)scanner.ResolveRelative(build + BuilderItemLists, 3, 7);

        var run = slots[VtRun / 8];
        var dispatch = slots[VtDispatch / 8];
        var checkItem = slots[VtCheckItem / 8];
        sites =
        [
            // Rows: the label is at 0, the description at 8, the ID at 10h, the disabled flag at 12h.
            new(run + 0x34C, [0x48, 0x8D, 0x05], false, false, 0x10),                   // +5F723EC lea rax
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
            new(slots[VtItemCount / 8] + 0x12, [0x48, 0x8D, 0x15], false, true, 0),     // +5F7CCF2 lea rdx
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
    /// bool* valuesChanged)</c>, true to close the menu. It uses no stack and is gone from it when the original runs, so it
    /// needs no unwind data.
    /// </summary>
    private static void WriteDispatcher(nint address)
    {
        // Offsets are from the start of DispatchState.
        ReadOnlySpan<byte> code =
        [
            0x83, 0x3D, 0xDD, 0xFF, 0xFF, 0xFF, 0x00,             // 30 cmp dword [IsHeld], 0
            0x75, 0x31,                                           // 37 jne ignore
            0x49, 0x63, 0xC0,                                     // 39 movsxd rax, r8d
            0x48, 0x8D, 0x04, 0x40,                               // 3C lea rax, [rax+rax*2]
            0x4C, 0x8B, 0x15, 0xB9, 0xFF, 0xFF, 0xFF,             // 40 mov r10, [Rows]
            0x41, 0x0F, 0xBF, 0x44, 0xC2, 0x10,                   // 47 movsx eax, word [r10+rax*8+10h]
            0x3D, 0x00, 0x40, 0x00, 0x00,                         // 4D cmp eax, FirstRowId
            0x7C, 0x29,                                           // 52 jl original
            0x89, 0x05, 0xB6, 0xFF, 0xFF, 0xFF,                   // 54 mov [ChosenRow], eax
            0x65, 0x48, 0x8B, 0x04, 0x25, 0x20, 0x00, 0x00, 0x00, // 5A mov rax, gs:[20h] (the current fiber)
            0x48, 0x89, 0x05, 0xAE, 0xFF, 0xFF, 0xFF,             // 63 mov [Fiber], rax
            0x48, 0x8B, 0x44, 0x24, 0x28,                         // 6A ignore: mov rax, [rsp+28h]
            0xC6, 0x00, 0x00,                                     // 6F mov byte [rax], 0
            0x48, 0x8B, 0x44, 0x24, 0x30,                         // 72 mov rax, [rsp+30h]
            0xC6, 0x00, 0x00,                                     // 77 mov byte [rax], 0
            0x33, 0xC0,                                           // 7A xor eax, eax
            0xC3,                                                 // 7C ret
            0xFF, 0x25, 0x85, 0xFF, 0xFF, 0xFF,                   // 7D original: jmp [Original]
        ];
        code.CopyTo(new Span<byte>((void*)address, code.Length));
    }

    /// <summary>Gives the entry a row ID and adds it after the others.</summary>
    public void Add(PracticeMenuEntry entry)
    {
        lock (_gate)
        {
            if (_nextRowId > short.MaxValue)
            {
                throw new InvalidOperationException("Too many Practice menu entries were added since the game started.");
            }

            entry.RowId = _nextRowId++;
            _entries[entry.RowId] = entry;
            _textIds[entry.RowId] = (
                Marshal.StringToHGlobalAnsi($"{TextIdPrefix}{entry.RowId}"),
                Marshal.StringToHGlobalAnsi($"{DescriptionIdPrefix}{entry.RowId}"));
        }

        _isChanged = true;
    }

    public void Remove(PracticeMenuEntry entry)
    {
        lock (_gate)
        {
            _entries.Remove(entry.RowId);
        }

        _isChanged = true;
    }

    /// <summary>An entry was enabled, disabled, shown or hidden.</summary>
    public void MarkChanged() => _isChanged = true;

    private PracticeMenuEntry? Find(int rowId)
    {
        lock (_gate)
        {
            return _entries.GetValueOrDefault(rowId);
        }
    }

    private void OnTick(FrameworkUpdate update)
    {
        if (_isChanged)
        {
            _isChanged = false;
            PrepareRows();
        }

        // Handlers can outlast the menu. Its fiber must not stay blocked then: the game may use it for another screen.
        if (_hold is { } hold && IsGone(hold))
        {
            Release(hold);
        }

        _hasOpened = false;

        var hovered = _pendingHover;
        _pendingHover = 0;
        if (hovered != 0)
        {
            Find(hovered)?.RaiseHovered();
        }

        var chosen = _dispatch->ChosenRow;
        _dispatch->ChosenRow = 0;
        if (chosen != 0 && Find(chosen) is { } entry)
        {
            Trigger(entry);
        }
    }

    /// <summary>Runs the entry's handlers, with the menu on hold until they are done.</summary>
    private void Trigger(PracticeMenuEntry entry)
    {
        var hold = new Hold(_menu, _dispatch->Fiber, _screen!());
        _hold = hold;
        _dispatch->IsHeld = 1;
        _modals!.Block(hold.Fiber);
        entry.RaiseTriggered().ContinueWith(_ => _framework!.RunOnTick(() =>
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

        _hold = null;
        _dispatch->IsHeld = 0;
        _modals!.Unblock(hold.Fiber);
        ShowWindow(hold, true);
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
            if (_hold == hold && !_modals!.IsBusy)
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

    private void PrepareRows()
    {
        var count = 0;
        var left = 0;
        lock (_gate)
        {
            foreach (var entry in _entries.Values)
            {
                if (!entry.Visible)
                {
                    continue;
                }

                if (count == MaxEntries)
                {
                    left++;
                    continue;
                }

                var (label, description) = _textIds[entry.RowId];
                _preparedRows[count++] = new Row
                {
                    LabelId = label,
                    DescriptionId = description,
                    Id = (short)entry.RowId,
                    Disabled = entry.Enabled ? (byte)0 : (byte)1,
                };
            }
        }

        _preparedCount = count;
        if (left != 0 && !_isFull)
        {
            Logger.Warning($"The Practice menu has room for {MaxEntries} plugin entries: {left} will not appear.");
        }

        _isFull = left != 0;
    }

    /// <summary>Runs inside the menu's fiber. Takes the plugin rows the menu shows until it closes.</summary>
    private void OnOpen(nint menu)
    {
        _openCount = _preparedCount;
        for (var i = 0; i < _openCount; i++)
        {
            _openRows[i] = _preparedRows[i];
        }

        _hoveredRow = 0; // the row the cursor starts on counts as hovered again
        _menu = menu;
        _hasOpened = true;
        _open!.Original(menu);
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

        var added = IsInstalled && isFullMenu && insertAt >= 0 ? _openCount : 0;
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
                _rows[i] = _openRows[i - insertAt];
                _itemLists[i] = _emptyList;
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
    }

    /// <summary>Runs inside the menu's fiber after every cursor move and every choice.</summary>
    private void OnHelp(nint menu)
    {
        _help!.Original(menu);

        var row = *(int*)(menu + RowCursorOffset);
        if (*(int*)(menu + LayerOffset) != 0 || row < 0 || row >= RowCapacity)
        {
            return;
        }

        var id = _rows[row].Id;
        if (id != _hoveredRow)
        {
            _hoveredRow = id;
            _pendingHover = id >= FirstRowId ? id : 0;
        }
    }
}
