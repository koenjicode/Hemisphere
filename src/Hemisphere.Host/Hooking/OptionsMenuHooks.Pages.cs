using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Hemisphere.Data;
using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Data;
using PolarisStructs.Unreal.CoreUObject;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Plugin pages opened from entries of the top Options list (<see cref="IOptionsMenu.AddPage"/>).
/// <list type="bullet">
/// <item>The list copies table 0x42's top rows into a vector of its own when it is built. While the builder runs, the table's
/// top rows point at a Hemisphere copy that also holds the plugin entries, so they scroll, highlight and describe themselves
/// like the game's. The table itself is never changed.</item>
/// <item>The Options scene sends an entry it does not know to Game Option Settings. That branch is patched to jump to a native
/// stub: for an entry of Hemisphere's (ids <see cref="FirstPageId"/> and up) it remembers the entry for the cursor, runs the
/// plugin page in the scene's fiber, and leaves the scene's result at 0, so the scene shows the list again, as the game does
/// after Exit Game's "No".</item>
/// <item>The page is the game's own page window (create, set page, frame in; frame out with the title wipe), built from a page record
/// Hemisphere serves for the length of the build. Every row is a plugin row, so Hemisphere moves the cursor and handles the
/// pad itself, from the engine tick. Cancel tells the stub to close the page.</item>
/// <item>An entry can open a screen of Hemisphere's in place of a page (<see cref="PluginPage.OpenScreen"/>): the stub then only
/// waits, with the list gone, until the screen has closed.</item>
/// <item>From such a screen, a plugin's settings page can open (<see cref="ShowSettingsPage"/>): the stub runs the page in place
/// of its wait, and then goes back to waiting for the screen, which was only hidden. When the screen was opened from the
/// Practice menu, that menu's fiber runs the stub's page function, as the game does for Sound Options there.</item>
/// </list>
/// Layouts from static analysis of the 3.03 build; the signatures match 3.03 and 3.03.05.
/// </summary>
internal sealed unsafe partial class OptionsMenuHooks
{
    /// <summary>Ids of plugin entries and pages: this plus 1 to 255 (the stub checks the range). No game id is in it.</summary>
    private const uint FirstPageId = 0x48454D00; // "HEM"
    private const int MaxPages = 0xFF;

    private const int TopRowSize = 0x58;
    private const int PageRecordSize = 0x48;
    private const uint OtherPlatformFilter = 0x33747215;
    private const int CancelSound = 0xEF;            // what the top list plays on Cancel
    private const int PageWidget = 0x38;             // page window impl: TWeakObjectPtr of the widget

    private const int PageStubCode = 0x60;
    private const int PageStubDispatch = 0x60;
    private const int PageStubRun = 0x90;
    private const int PageStubEnd = 0x1DE;
    private const int PageStubScreens = 0x1E0;     // bit per entry number: the entry opens a screen, not a page
    private const int PageStubSize = 0x200;
    private const int PageStubUnwindInfo = 0x4C;
    private const int PracticePageLayer = 0x81;    // as for Sound Options in the Practice menu (+5FEFB50)
    private const int UnknownEntryReturn = 0x19;     // from the patched branch to the scene's check of its result

    private enum PagePhase
    {
        Idle,
        Opening,
        Open,
        Closing,

        /// <summary>An entry of a screen was picked: the stub waits, and Hemisphere has to open the screen.</summary>
        Screen,

        /// <summary>Hemisphere has seen it; the stub waits on until <see cref="PageStubState.Open"/> is 0.</summary>
        ScreenOpen,
    }

    /// <summary>What the stub reads and writes; its code comes right after.</summary>
    [StructLayout(LayoutKind.Explicit, Size = PageStubCode)]
    private struct PageStubState
    {
        [FieldOffset(0x00)] public nint Wait;
        [FieldOffset(0x08)] public nint Alloc;
        [FieldOffset(0x10)] public nint Construct;

        /// <summary>Where the stub goes back to in the scene: its check of the result.</summary>
        [FieldOffset(0x18)] public nint Back;

        /// <summary>The page window while it exists.</summary>
        [FieldOffset(0x20)] public nint Window;

        /// <summary>The scene's fiber, which the page runs in.</summary>
        [FieldOffset(0x28)] public nint Fiber;

        [FieldOffset(0x30)] public uint PageId;

        /// <summary>1 while the page should stay open; Hemisphere sets 0 to close it.</summary>
        [FieldOffset(0x34)] public int Open;

        [FieldOffset(0x38)] public PagePhase Phase;

        /// <summary>A page to open in place of the one closing (a sub page, or its parent on Cancel), or of the screen that is
        /// waited for; the entry of that screen goes back to waiting for it. 0 goes back to the list.</summary>
        [FieldOffset(0x3C)] public uint Next;

        [FieldOffset(0x40)] public fixed uint FunctionTable[3];
        [FieldOffset(PageStubUnwindInfo)] public fixed byte UnwindInfo[0xC];

        /// <summary>The layer page windows open on: 0 in the Options scene, <see cref="PracticePageLayer"/> in a battle.</summary>
        [FieldOffset(0x58)] public int Layer;
    }

    /// <summary>A plugin page and its entry, host side.</summary>
    internal sealed class PluginPage
    {
        public required int Number { get; init; }
        public required int TextId { get; init; }
        public required OptionPageOptions Options { get; init; }
        public required IPluginLog Log { get; init; }
        public bool Removed { get; set; }

        /// <summary>For an entry that shows a screen in place of a page: opens it, once the list is gone. The list comes back
        /// when the task ends.</summary>
        public Func<Task>? OpenScreen { get; init; }

        /// <summary>The page this one opens from; null for an entry of the Options list. Cancel goes back to it.</summary>
        public PluginPage? Parent { get; init; }

        /// <summary>For a plugin's settings page, which has no entry in the list: the plugin's internal name.</summary>
        public string? SettingsOwner { get; init; }

        /// <summary>The row the cursor starts on next time the page opens: the row that opened a sub page.</summary>
        public int ReturnSlot { get; set; }

        /// <summary>Runs when the player presses Cancel, with the page held still; it closes once the task ends. A modal shown
        /// from it opens over the page.</summary>
        public Func<Task>? BeforeClose { get; set; }

        public uint Id => FirstPageId + (uint)Number;

        /// <summary>The title's text key, which is also the page's key for its rows and events.</summary>
        public string Key => TextIdPrefix + (TextId * 2);

        public string DescriptionKey => TextIdPrefix + (TextId * 2 + 1);

        /// <summary>The page record served while the page window builds; made once, kept for the game's lifetime.</summary>
        public nint Record { get; set; }
    }

    /// <summary>A settings page that is open, or on its way in or out, in place of the screen of an entry.</summary>
    private sealed class SettingsVisit
    {
        public required PluginPage Page { get; init; }

        /// <summary>The entry whose screen the stub goes back to; 0 when it came from the Practice menu.</summary>
        public required uint EntryId { get; init; }

        /// <summary>The Options scene's fiber; 0 when it came from the Practice menu.</summary>
        public required nint Fiber { get; init; }

        /// <summary>Holds what is behind the page still again.</summary>
        public required Action Resume { get; init; }
        public required Action Opened { get; init; }
        public required Action Closing { get; init; }
        public bool IsReturning { get; set; }
        public bool IsFromPractice => EntryId == 0;
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    [Function(CallingConventions.Microsoft)]
    public delegate void TopListBuildFn(nint list);

    private List<PluginPage> _pages = [];
    private bool _topRowsDirty = true;
    private nint _topRows;        // Hemisphere's copy of the top rows (game thread)
    private int _topRowCount;
    private Hook<TopListBuildFn>? _topListBuild;
    private PageStubState* _pageStub;
    private (PluginPage Page, Session Session)? _shownPage; // the plugin page being driven (game thread)
    private NavBarHooks? _navBar;
    private bool _loggedWindow;
    private int _strayTicks;
    private int _entryScreenRun;
    private SettingsVisit? _visit; // game thread
    private PracticeMenuHooks? _practiceMenu;

    /// <summary>A plugin page opened, by its key. Raised on the game thread.</summary>
    public event Action<string>? PageOpened;

    private void InstallPages(GameAddresses addresses)
    {
        if (!addresses.TryGet(GameAddress.OptionsTopListBuild, out var build)
            || !addresses.TryGet(GameAddress.OptionsSceneUnknownEntry, out var unknownEntry)
            || !addresses.TryGet(GameAddress.OptionsPageConstruct, out var construct)
            || !addresses.TryGet(GameAddress.FiberWait, out var wait)
            || !addresses.TryGet(GameAddress.GameAlloc, out var alloc))
        {
            Logger.Warning("No Options list hooks on this game version: IOptionsMenu.AddPage will not add entries.");
            return;
        }

        ReadOnlySpan<byte> code =
        [
            // dispatch: jumped to from the scene's default branch (rbx scene, rsi fiber, edi id of the picked entry)
            0x8B, 0xC7,                                                  // 060 mov eax, edi
            0x2D, 0x00, 0x4D, 0x45, 0x48,                                // 062 sub eax, 48454D00h
            0x3D, 0x00, 0x01, 0x00, 0x00,                                // 067 cmp eax, 100h
            0x72, 0x0D,                                                  // 06C jb plugin
            0xC7, 0x43, 0x2C, 0x30, 0x00, 0x00, 0x00,                    // 06E mov [rbx+2Ch], 30h
            0xFF, 0x25, 0x9D, 0xFF, 0xFF, 0xFF,                          // 075 jmp [Back]
            0x48, 0x8B, 0x43, 0x20,                                      // 07B mov rax, [rbx+20h]
            0x89, 0x78, 0x60,                                            // 07F mov [rax+60h], edi
            0x48, 0x8B, 0xCE,                                            // 082 mov rcx, rsi
            0x8B, 0xD7,                                                  // 085 mov edx, edi
            0xFF, 0x35, 0x8B, 0xFF, 0xFF, 0xFF,                          // 087 push [Back]
            0xEB, 0x01,                                                  // 08D jmp run
            0x90,                                                        // 08F nop
            // run(fiber, page id); after a page closes it opens [Next] in its place when that is set
            0x53,                                                        // 090 push rbx
            0x56,                                                        // 091 push rsi
            0x57,                                                        // 092 push rdi
            0x48, 0x83, 0xEC, 0x20,                                      // 093 sub rsp, 20h
            0x48, 0x8B, 0xF1,                                            // 097 mov rsi, rcx
            0x8B, 0xFA,                                                  // 09A mov edi, edx
            0x48, 0x89, 0x35, 0x85, 0xFF, 0xFF, 0xFF,                    // 09C mov [Fiber], rsi
            0x89, 0x3D, 0x87, 0xFF, 0xFF, 0xFF,                          // 0A3 mov [PageId], edi
            0xC7, 0x05, 0x81, 0xFF, 0xFF, 0xFF, 0x01, 0x00, 0x00, 0x00,  // 0A9 mov [Open], 1
            0xC7, 0x05, 0x7B, 0xFF, 0xFF, 0xFF, 0x01, 0x00, 0x00, 0x00,  // 0B3 mov [Phase], Opening
            0x8B, 0xC7,                                                  // 0BD mov eax, edi
            0x2D, 0x00, 0x4D, 0x45, 0x48,                                // 0BF sub eax, 48454D00h
            0x0F, 0xA3, 0x05, 0x15, 0x01, 0x00, 0x00,                    // 0C4 bt [Screens], eax
            0x0F, 0x82, 0xCE, 0x00, 0x00, 0x00,                          // 0CB jc screen
            0xB9, 0xC0, 0x01, 0x00, 0x00,                                // 0D1 mov ecx, 1C0h
            0xFF, 0x15, 0x2C, 0xFF, 0xFF, 0xFF,                          // 0D6 call [Alloc]
            0x48, 0x85, 0xC0,                                            // 0DC test rax, rax
            0x0F, 0x84, 0xDD, 0x00, 0x00, 0x00,                          // 0DF je done
            0x48, 0x8B, 0xC8,                                            // 0E5 mov rcx, rax
            0xFF, 0x15, 0x22, 0xFF, 0xFF, 0xFF,                          // 0E8 call [Construct]
            0x48, 0x8B, 0xD8,                                            // 0EE mov rbx, rax
            0x48, 0x89, 0x1D, 0x28, 0xFF, 0xFF, 0xFF,                    // 0F1 mov [Window], rbx
            0x48, 0x8B, 0xCB,                                            // 0F8 mov rcx, rbx
            0x8B, 0x15, 0x57, 0xFF, 0xFF, 0xFF,                          // 0FB mov edx, [Layer]
            0x48, 0x8B, 0x03,                                            // 101 mov rax, [rbx]
            0xFF, 0x50, 0x08,                                            // 104 call [rax+8]  ; layer on screen
            0x48, 0x8B, 0xCB,                                            // 107 mov rcx, rbx
            0x48, 0x8B, 0xD6,                                            // 10A mov rdx, rsi
            0x48, 0x8B, 0x03,                                            // 10D mov rax, [rbx]
            0xFF, 0x50, 0x10,                                            // 110 call [rax+10h]  ; open
            0x48, 0x8B, 0xCB,                                            // 113 mov rcx, rbx
            0x8B, 0xD7,                                                  // 116 mov edx, edi
            0x45, 0x33, 0xC0,                                            // 118 xor r8d, r8d
            0x48, 0x8B, 0x03,                                            // 11B mov rax, [rbx]
            0xFF, 0x50, 0x20,                                            // 11E call [rax+20h]  ; set page
            0x48, 0x8B, 0xCB,                                            // 121 mov rcx, rbx
            0x48, 0x8B, 0xD6,                                            // 124 mov rdx, rsi
            0x41, 0xB0, 0x01,                                            // 127 mov r8b, 1
            0x48, 0x8B, 0x03,                                            // 12A mov rax, [rbx]
            0xFF, 0x50, 0x30,                                            // 12D call [rax+30h]  ; frame in, with the title
            0xC7, 0x05, 0xFE, 0xFE, 0xFF, 0xFF, 0x02, 0x00, 0x00, 0x00,  // 130 mov [Phase], Open
            0x83, 0x3D, 0xF3, 0xFE, 0xFF, 0xFF, 0x00,                    // 13A cmp [Open], 0
            0x74, 0x10,                                                  // 141 je close
            0x48, 0x8B, 0xCE,                                            // 143 mov rcx, rsi
            0xBA, 0x01, 0x00, 0x00, 0x00,                                // 146 mov edx, 1
            0xFF, 0x15, 0xAF, 0xFE, 0xFF, 0xFF,                          // 14B call [Wait]
            0xEB, 0xE7,                                                  // 151 jmp wait
            0xC7, 0x05, 0xDB, 0xFE, 0xFF, 0xFF, 0x03, 0x00, 0x00, 0x00,  // 153 mov [Phase], Closing
            0x48, 0x8B, 0xCB,                                            // 15D mov rcx, rbx
            0x48, 0x8B, 0xD6,                                            // 160 mov rdx, rsi
            0x41, 0xB0, 0x01,                                            // 163 mov r8b, 1
            0x48, 0x8B, 0x03,                                            // 166 mov rax, [rbx]
            0xFF, 0x50, 0x38,                                            // 169 call [rax+38h]  ; frame out, with the title wipe
            0x48, 0xC7, 0x05, 0xA9, 0xFE, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00,// 16C mov [Window], 0
            0x48, 0x8B, 0xCB,                                            // 177 mov rcx, rbx
            0xBA, 0x01, 0x00, 0x00, 0x00,                                // 17A mov edx, 1
            0x48, 0x8B, 0x03,                                            // 17F mov rax, [rbx]
            0xFF, 0x10,                                                  // 182 call [rax]  ; delete
            0x8B, 0x05, 0xB2, 0xFE, 0xFF, 0xFF,                          // 184 next: mov eax, [Next]
            0x85, 0xC0,                                                  // 18A test eax, eax
            0x74, 0x34,                                                  // 18C je done
            0xC7, 0x05, 0xA4, 0xFE, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00,  // 18E mov [Next], 0
            0x8B, 0xF8,                                                  // 198 mov edi, eax
            0xE9, 0xFD, 0xFE, 0xFF, 0xFF,                                // 19A jmp reopen
            // an entry of a screen: no page, only wait until Hemisphere has closed the screen
            0xC7, 0x05, 0x8F, 0xFE, 0xFF, 0xFF, 0x04, 0x00, 0x00, 0x00,  // 19F mov [Phase], Screen
            0x83, 0x3D, 0x84, 0xFE, 0xFF, 0xFF, 0x00,                    // 1A9 cmp [Open], 0
            0x74, 0xD2,                                                  // 1B0 je next  ; a settings page, or nothing
            0x48, 0x8B, 0xCE,                                            // 1B2 mov rcx, rsi
            0xBA, 0x01, 0x00, 0x00, 0x00,                                // 1B5 mov edx, 1
            0xFF, 0x15, 0x40, 0xFE, 0xFF, 0xFF,                          // 1BA call [Wait]
            0xEB, 0xE7,                                                  // 1C0 jmp wait for screen
            0xC7, 0x05, 0x68, 0xFE, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00,  // 1C2 mov [Open], 0
            0xC7, 0x05, 0x62, 0xFE, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00,  // 1CC mov [Phase], Idle
            0x48, 0x83, 0xC4, 0x20,                                      // 1D6 add rsp, 20h
            0x5F,                                                        // 1DA pop rdi
            0x5E,                                                        // 1DB pop rsi
            0x5B,                                                        // 1DC pop rbx
            0xC3,                                                        // 1DD ret
        ];

        // The game cancels a fiber by throwing a C++ exception out of the wait, which has to pass through run.
        ReadOnlySpan<byte> unwind =
        [
            0x01, 0x07, 0x04, 0x00, // version 1, 7 bytes of prolog, 4 codes
            0x07, 0x32,             // sub rsp, 20h
            0x03, 0x70,             // push rdi
            0x02, 0x60,             // push rsi
            0x01, 0x30,             // push rbx
        ];

        if (PageStubCode + code.Length != PageStubEnd)
        {
            Logger.Error("The Options page stub has the wrong size: IOptionsMenu.AddPage will not add entries.");
            return;
        }

        var memory = GameFlowHooks.AllocateNear(unknownEntry, PageStubSize);
        if (memory == 0)
        {
            Logger.Warning("Could not allocate the Options page stub: IOptionsMenu.AddPage will not add entries.");
            return;
        }

        code.CopyTo(new Span<byte>((void*)(memory + PageStubCode), code.Length));
        var state = (PageStubState*)memory;
        state->Wait = wait;
        state->Alloc = alloc;
        state->Construct = construct;
        state->Back = unknownEntry + UnknownEntryReturn;
        unwind.CopyTo(new Span<byte>(state->UnwindInfo, unwind.Length));
        state->FunctionTable[0] = PageStubRun;
        state->FunctionTable[1] = PageStubEnd;
        state->FunctionTable[2] = PageStubUnwindInfo;
        if (!GameFlowHooks.RtlAddFunctionTable((nint)state->FunctionTable, 1, (ulong)memory))
        {
            Logger.Warning("Could not register the Options page stub: IOptionsMenu.AddPage will not add entries.");
            return;
        }

        // jmp dispatch, then nops over the rest of the 9-byte branch.
        var jump = (int)(memory + PageStubDispatch - (unknownEntry + 5));
        ReadOnlySpan<byte> patch = [0xE9, (byte)jump, (byte)(jump >> 8), (byte)(jump >> 16), (byte)(jump >> 24), 0x90, 0x90, 0x90, 0x90];
        _pageStub = state;
        if (!GameFlowHooks.WriteCode(unknownEntry, patch))
        {
            _pageStub = null;
            Logger.Warning("Could not patch the Options scene: IOptionsMenu.AddPage will not add entries.");
            return;
        }

        _topListBuild = new Hook<TopListBuildFn>(build, OnTopListBuild);
        _topListBuild.Enable();
    }

    public bool ArePagesInstalled => _topListBuild is not null;

    /// <summary>Lets <see cref="ShowSettingsPage"/> open pages from the Practice menu too.</summary>
    public void AddPagesTo(PracticeMenuHooks practiceMenu)
    {
        if (ArePagesInstalled)
        {
            practiceMenu.SetPageRunner((nint)_pageStub + PageStubRun);
            _practiceMenu = practiceMenu;
        }
    }

    // ---- Registry (any thread) ----

    public PluginPage? AddPage(OptionPageOptions options, IPluginLog log, Func<Task>? openScreen = null, PluginPage? parent = null,
        string? settingsOwner = null)
    {
        lock (_gate)
        {
            if (settingsOwner is not null && _pages.Any(p => IsSettingsPageOf(p, settingsOwner)))
            {
                throw new InvalidOperationException($"{settingsOwner} already has a settings page.");
            }

            var used = _pages.Select(p => p.Number).ToHashSet();
            var number = Enumerable.Range(1, MaxPages).FirstOrDefault(n => !used.Contains(n));
            if (number == 0)
            {
                return null;
            }

            var page = new PluginPage { Number = number, TextId = _nextRowId++, Options = options, Log = log, OpenScreen = openScreen, Parent = parent, SettingsOwner = settingsOwner };
            _texts[page.TextId * 2] = options.Title;
            _texts[page.TextId * 2 + 1] = options.Description;
            _pages = [.. _pages, page];
            _topRowsDirty = true;
            return page;
        }
    }

    public void RemovePage(PluginPage page)
    {
        lock (_gate)
        {
            page.Removed = true;
            _pages = _pages.Where(p => p != page).ToList();
            _topRowsDirty = true;
        }
    }

    private PluginPage? FindPage(uint id)
    {
        if (id - FirstPageId is 0 or > MaxPages)
        {
            return null;
        }

        lock (_gate)
        {
            return _pages.FirstOrDefault(p => p.Id == id);
        }
    }

    private static bool IsSettingsPageOf(PluginPage page, string plugin) =>
        string.Equals(page.SettingsOwner, plugin, StringComparison.OrdinalIgnoreCase);

    // ---- The list ----

    private void OnTopListBuild(nint list)
    {
        // Runs inside the scene's fiber: no allocation or throwing here, the copy is made on the engine tick.
        var table = _topRows == 0 ? null : OptionsTableOrNull();
        if (table == null)
        {
            _topListBuild!.Original(list);
            return;
        }

        var saved = table->TopRows;
        table->TopRows.First = (byte*)_topRows;
        table->TopRows.Last = (byte*)(_topRows + (nint)_topRowCount * TopRowSize);
        table->TopRows.End = table->TopRows.Last;
        try
        {
            _topListBuild!.Original(list);
        }
        finally
        {
            table->TopRows = saved;
        }
    }

    private static OptionsTable* OptionsTableOrNull()
    {
        var manager = DataTableManager.Instance();
        return manager == null ? null : (OptionsTable*)manager->GetTable(OptionsTableId);
    }

    /// <summary>Remakes the copy of the top rows when the plugin entries changed. Game thread, outside the scene's fiber.</summary>
    private void UpdateTopRows()
    {
        if (!_topRowsDirty || !ArePagesInstalled)
        {
            return;
        }

        var table = OptionsTableOrNull();
        if (table == null || table->TopRows.First == table->TopRows.Last)
        {
            return; // not loaded yet: the table exists a little before its rows are filled in, and a copy made then has none of the game's entries
        }

        List<PluginPage> pages;
        lock (_gate)
        {
            pages = _pages;
            _topRowsDirty = false;
        }

        // The stub opens no page for entries whose bit is set.
        var screens = (byte*)_pageStub + PageStubScreens;
        new Span<byte>(screens, 32).Clear();
        foreach (var page in pages.Where(static p => p.OpenScreen is not null))
        {
            screens[page.Number >> 3] |= (byte)(1 << (page.Number & 7));
        }

        var old = _topRows;
        _topRows = 0;
        _topRowCount = 0;
        if (old != 0)
        {
            NativeMemory.Free((void*)old); // only the list builder reads it, and it is not running now
        }

        if (pages.Count == 0)
        {
            return;
        }

        foreach (var page in pages)
        {
            MakePageRecord(page, table);
        }

        // Sub pages open from their parent and settings pages from Hemisphere Plugins, not from the list.
        pages = pages.Where(static p => p.Parent is null && p.SettingsOwner is null).ToList();

        var game = table->TopRows.As<OptionsTopRow>();
        var template = game.Length == 0 ? null : (OptionsTopRow*)Unsafe.AsPointer(ref game[0]);
        var order = new List<(int GameIndex, PluginPage? Page)>();
        var placed = new HashSet<PluginPage>();
        for (var i = 0; i < game.Length; i++)
        {
            var key = game[i].TextKey.ToString();
            foreach (var page in pages)
            {
                if (!placed.Contains(page) && string.Equals(page.Options.InsertBefore, key, StringComparison.Ordinal))
                {
                    placed.Add(page);
                    order.Add((-1, page));
                }
            }

            order.Add((i, null));
        }

        order.AddRange(pages.Where(p => !placed.Contains(p)).Select(p => ((int)-1, (PluginPage?)p)));

        var rows = (byte*)NativeMemory.AllocZeroed((nuint)(order.Count * TopRowSize));
        for (var i = 0; i < order.Count; i++)
        {
            var row = rows + i * TopRowSize;
            if (order[i].Page is not { } page)
            {
                // The game's row as it is: its strings are only copied from, never freed through this copy.
                Buffer.MemoryCopy(Unsafe.AsPointer(ref game[order[i].GameIndex]), row, TopRowSize, TopRowSize);
                continue;
            }

            var top = (OptionsTopRow*)row;
            top->Id = page.Id;
            WriteShortString((byte*)&top->TextKey, page.Key);
            top->Filter = FirstFilter(game);
            WriteShortString((byte*)&top->DescriptionKey, page.DescriptionKey);
            top->NavBarPreset = template == null ? 0 : template->NavBarPreset;
        }

        _topRows = (nint)rows;
        _topRowCount = order.Count;
        Logger.Info($"Options list: {pages.Count} plugin entries, {order.Count} rows in all.");
    }

    private static uint FirstFilter(Span<OptionsTopRow> game)
    {
        foreach (ref var row in game)
        {
            if (row.Filter != OtherPlatformFilter)
            {
                return row.Filter;
            }
        }

        return 0;
    }

    /// <summary>Writes a short (at most 15 bytes) MSVC std::string in place: inline characters, length, capacity 15.</summary>
    private static void WriteShortString(byte* target, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > 15)
        {
            throw new ArgumentException($"'{text}' is too long for an inline std::string.", nameof(text));
        }

        new Span<byte>(target, 0x20).Clear();
        bytes.CopyTo(new Span<byte>(target, 16));
        *(ulong*)(target + 0x10) = (ulong)bytes.Length;
        *(ulong*)(target + 0x18) = 15;
    }

    // ---- The page ----

    /// <summary>Makes the page record served while a plugin page builds, once per page. On the tick, with the entries.</summary>
    private static void MakePageRecord(PluginPage page, OptionsTable* table)
    {
        if (page.Record == 0)
        {
            var record = (OptionsPageRow*)NativeMemory.AllocZeroed(PageRecordSize);
            record->Id = page.Id;
            WriteShortString((byte*)&record->TitleKey, page.Key);
            var pages = table->Pages.As<OptionsPageRow>();
            foreach (ref var game in pages)
            {
                if (game.TitleKey.ToString() == OptionPageKey.GameOptions)
                {
                    record->Layout = game.Layout; // the plain layout of the settings pages
                    break;
                }
            }

            page.Record = (nint)record;
        }
    }

    /// <summary>Builds a plugin page: the page window finds Hemisphere's record (no rows of its own), and the plugin rows are
    /// added once the widget exists. Returns false when the page is not a plugin page.</summary>
    private bool BuildPluginPage(nint pageImpl, Session? session)
    {
        if (session?.PluginPage is not { } plugin)
        {
            return false;
        }

        var table = OptionsTableOrNull();
        if (table == null || plugin.Record == 0)
        {
            _build!.Original(pageImpl); // finds no page: the window stays empty
            return true;
        }

        var record = (OptionsPageRow*)plugin.Record;
        var saved = table->Pages;
        table->Pages.First = (byte*)record;
        table->Pages.Last = (byte*)record + PageRecordSize;
        table->Pages.End = table->Pages.Last;
        _building = session;
        try
        {
            _build!.Original(pageImpl);
        }
        finally
        {
            table->Pages = saved;
            _building = null;
        }

        var widget = (nint)((FWeakObjectPtr*)(pageImpl + PageWidget))->Get();
        if (widget == 0)
        {
            return true;
        }

        session.Widget = widget;
        _byWidget[widget] = session;
        session.Fiber = _pageStub == null ? 0 : _pageStub->Fiber;
        return true;
    }

    /// <summary>Moves the cursor of an open plugin page with the pad, changes values, presses buttons and closes it on Cancel.
    /// Each engine tick.</summary>
    private void DrivePluginPage()
    {
        UpdateTopRows();
        if (_pageStub == null)
        {
            return;
        }

        if (_visit is { IsFromPractice: true })
        {
            if (!_practiceMenu!.IsPageRunning)
            {
                // It has closed, or the game ended the menu's fiber with the page open, which leaves the stub's state behind.
                _pageStub->Window = 0;
                _pageStub->Open = 0;
                _pageStub->Phase = PagePhase.Idle;
                EndVisit();
            }
        }
        else if (_pageStub->Phase == PagePhase.Screen && !ReturnToEntryScreen())
        {
            OpenEntryScreen();
        }
        else if (_pageStub->Phase == PagePhase.Idle)
        {
            EndVisit(); // the page could not be made
        }

        if (_pageStub->Phase != PagePhase.Open)
        {
            _shownPage = null;
            _strayTicks = 0;
            return;
        }

        var session = _byPage.GetValueOrDefault(_pageStub->Window);
        if (session is null && !_loggedWindow)
        {
            _loggedWindow = true;
            Logger.Warning($"Options: no page was built for the plugin page window 0x{_pageStub->Window:X}; using the newest page.");
        }

        session ??= Top;
        if (session?.PluginPage is not { } page || !IsOpen(session))
        {
            // The window shows no plugin page, for example when the entry went away while the list was on screen: close it, or
            // the scene would wait for it forever.
            if (++_strayTicks == 3)
            {
                Logger.Warning($"Options: the page 0x{_pageStub->PageId:X8} is not a plugin page that exists; closing it.");
                LeavePage();
            }

            return;
        }

        _strayTicks = 0;

        if (!session.PluginPageStarted)
        {
            session.PluginPageStarted = true;
            ShowNavBar();
            var start = page.ReturnSlot < session.Slots.Count ? page.ReturnSlot : 0;
            page.ReturnSlot = 0;
            if (session.Slots.Count != 0 && session.Slots[start].Row is { } first)
            {
                session.InZone = true;
                session.ZoneIndex = start;
                Enter(session, first, start);
            }

            _visit?.Opened();
            Logger.Info($"Options: opened the plugin page '{page.Options.Title.Resolve()}' ({session.Slots.Count} rows).");
            PageOpened?.Invoke(page.Key);
            return;
        }

        _shownPage = (page, session);
        if (page.Removed)
        {
            LeavePage(); // the plugin let go of its page
            return;
        }

        if (_modal!.IsBusy || _modal.IsBlocked(session.Fiber) || _list is not null)
        {
            return; // a modal or a list of a row has the pad, and a modal keeps it for a moment after it closes
        }

        var pad = _pad!.ReadNow();
        var repeat = (uint)pad.Repeated;
        var pressed = (uint)pad.Pressed;
        const uint up = (uint)PadButtons.Up, down = (uint)PadButtons.Down, left = (uint)PadButtons.Left, right = (uint)PadButtons.Right;
        var decide = (uint)_pad.Decide;
        var cancel = decide == (uint)PadButtons.FaceRight ? (uint)PadButtons.FaceBottom : (uint)PadButtons.FaceRight;

        if ((pressed & cancel) != 0 || _pad.IsMouseBack)
        {
            if (!session.Busy)
            {
                MusicPlayer.PlaySoundEffect(CancelSound);
                if (page.BeforeClose is { } before)
                {
                    RunBeforeClose(page, session, before);
                }
                else
                {
                    ClosePage(page);
                }
            }

            return;
        }

        if (session.Slots.Count == 0)
        {
            return;
        }

        var at = session.InZone ? session.ZoneIndex : 0;
        if (session.SlotAt(at) is not { Row: { } row })
        {
            return;
        }

        if ((repeat & (up | down)) != 0)
        {
            var next = Step(session, at, (repeat & up) != 0 ? -1 : 1);
            if (next != at && session.Slots[next].Row is { } nextRow)
            {
                session.InZone = true;
                session.ZoneIndex = next;
                Enter(session, nextRow, next, playSound: true);
            }
        }
        else if ((repeat & (left | right)) != 0 && row.HasValue && row.Options is not OptionListOptions)
        {
            Change(session, row, at, (repeat & left) != 0 ? -1 : 1);
        }
        else if ((pressed & decide) != 0)
        {
            Press(session, row, at);
        }
    }

    /// <summary>Whether a screen that an entry of the list opened is on screen, or on its way in or out. The list is gone
    /// then. Game thread.</summary>
    public bool IsEntryScreenOpen => _pageStub != null && _pageStub->Phase == PagePhase.ScreenOpen;

    /// <summary>Opens the screen of the entry that was picked. Whatever happens to it, the stub has to be let go in the end, or
    /// the list never comes back.</summary>
    private void OpenEntryScreen()
    {
        _pageStub->Phase = PagePhase.ScreenOpen;
        var run = ++_entryScreenRun; // the game can end the fiber while the screen is open, and the player pick another entry
        if (FindPage(_pageStub->PageId) is not { OpenScreen: { } open } page)
        {
            CloseEntryScreen(run); // the entry went away while the list was on screen
            return;
        }

        Logger.Info($"Options: opening the screen of '{page.Options.Title.Resolve()}'.");
        Task task;
        _modal!.CallingScreenFiber = _pageStub->Fiber; // the screen holds the Options scene still
        try
        {
            task = open() ?? Task.CompletedTask;
        }
        catch (Exception ex)
        {
            task = Task.FromException(ex);
        }
        finally
        {
            _modal.CallingScreenFiber = 0;
        }

        task.ContinueWith(done =>
        {
            if (done.IsFaulted)
            {
                page.Log.Error($"The screen of '{page.Options.Title.Resolve()}' failed.", done.Exception);
            }

            _framework!.RunOnGameThread(() => CloseEntryScreen(run));
        }, TaskScheduler.Default);
    }

    private void CloseEntryScreen(int run)
    {
        if (run == _entryScreenRun && _pageStub->Phase == PagePhase.ScreenOpen)
        {
            _pageStub->Next = 0;
            _pageStub->Open = 0;
            _pageStub->Phase = PagePhase.Idle; // the stub does this too, unless the game ended its fiber
        }
    }

    private bool CanVisit => _visit is null && (IsEntryScreenOpen || _practiceMenu is { CanStartPage: true });

    /// <summary>The page <see cref="ShowSettingsPage"/> can open for a plugin now; null when it has none, or no screen is open
    /// from an Options entry or the Practice menu. Game thread.</summary>
    public PluginPage? FindSettingsPage(string plugin)
    {
        if (!CanVisit)
        {
            return null;
        }

        lock (_gate)
        {
            return _pages.FirstOrDefault(p => IsSettingsPageOf(p, plugin) && p.Record != 0);
        }
    }

    /// <summary>Opens a settings page in place of the screen of an entry, which has to be hidden. The task completes once the
    /// page has gone and the scene, or the Practice menu, waits for the screen again. Game thread.</summary>
    /// <param name="page">From <see cref="FindSettingsPage"/>.</param>
    /// <param name="opened">Called when the page is on screen.</param>
    /// <param name="closing">Called when it starts to go.</param>
    /// <param name="ending">Closes the page and gives up on the screen.</param>
    public Task ShowSettingsPage(PluginPage page, Action opened, Action closing, CancellationToken ending)
    {
        if (!CanVisit || page.Removed)
        {
            return Task.CompletedTask; // went away while the screen faded out
        }

        SettingsVisit visit;
        if (IsEntryScreenOpen)
        {
            var fiber = _pageStub->Fiber;
            visit = new SettingsVisit
            {
                Page = page, EntryId = _pageStub->PageId, Fiber = fiber, Opened = opened, Closing = closing,
                Resume = () => _modal!.Block(fiber), // as before the page; the screen lets go of it
            };
            _modal!.Unblock(fiber); // the screen held it still; the page and its modals work in it
            _pageStub->Layer = 0;
            _pageStub->Next = page.Id;
            _pageStub->Open = 0;
        }
        else
        {
            _pageStub->Layer = PracticePageLayer;
            _pageStub->Next = 0;
            _pageStub->Open = 0;
            _pageStub->Phase = PagePhase.Idle;
            visit = new SettingsVisit
            {
                Page = page, EntryId = 0, Fiber = 0, Opened = opened, Closing = closing,
                Resume = _practiceMenu!.StartPage(page.Id),
            };
        }

        _visit = visit;
        var registration = ending.Register(() => _framework!.RunOnGameThread(() =>
        {
            if (_visit == visit)
            {
                _pageStub->Next = 0;
                _pageStub->Open = 0;
                if (visit.IsFromPractice && _pageStub->Phase == PagePhase.Idle)
                {
                    _practiceMenu!.CancelPage();
                }

                EndVisit();
            }
        }));
        visit.Done.Task.ContinueWith(_ => registration.Dispose(), TaskScheduler.Default);
        return visit.Done.Task;
    }

    /// <summary>After a settings page, the stub waits for the screen it came from: goes on with that one.</summary>
    private bool ReturnToEntryScreen()
    {
        if (_visit is not { } visit)
        {
            return false;
        }

        var isBack = visit.IsReturning && _pageStub->PageId == visit.EntryId && _pageStub->Fiber == visit.Fiber;
        if (isBack)
        {
            _pageStub->Phase = PagePhase.ScreenOpen;
        }

        EndVisit();
        return isBack;
    }

    private void EndVisit()
    {
        if (_visit is { } visit)
        {
            _visit = null;
            _pageStub->Layer = 0;
            visit.Resume();
            visit.Done.TrySetResult();
        }
    }

    /// <summary>Closes the page on screen, going back to its parent page when it has one.</summary>
    private void ClosePage(PluginPage page)
    {
        if (page.Parent is { Removed: false } parent)
        {
            _pageStub->Next = parent.Id;
            _pageStub->Open = 0;
            return;
        }

        LeavePage();
    }

    /// <summary>Closes the page on screen, going back to the list, or to the screen a settings page was opened from.</summary>
    /// <remarks>From the Practice menu there is no page or entry next: the stub's page function returns to the menu's.</remarks>
    private void LeavePage()
    {
        if (_visit is { IsReturning: false } visit)
        {
            visit.IsReturning = true;
            _pageStub->Next = visit.EntryId;
            visit.Closing();
        }

        _pageStub->Open = 0;
    }

    private void RunBeforeClose(PluginPage page, Session session, Func<Task> before)
    {
        Task task;
        _modal!.CallingScreenFiber = session.Fiber; // a modal from it holds the page still
        try
        {
            task = before() ?? Task.CompletedTask;
        }
        catch (Exception ex)
        {
            page.Log.Error($"The page '{page.Options.Title.Resolve()}' failed before closing.", ex);
            task = Task.CompletedTask;
        }
        finally
        {
            _modal.CallingScreenFiber = 0;
        }

        session.Busy = true;
        task.ContinueWith(done =>
        {
            if (done.IsFaulted)
            {
                page.Log.Error($"The page '{page.Options.Title.Resolve()}' failed before closing.", done.Exception);
            }

            _framework?.RunOnGameThread(() =>
            {
                session.Busy = false;
                if (_pageStub->Phase == PagePhase.Open && _shownPage?.Page == page)
                {
                    ClosePage(page);
                }
            });
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// Closes the plugin page on screen and opens <paramref name="target"/> in its place; Cancel there comes back to the row
    /// that opened it. Game thread, from a row of the page on screen.
    /// </summary>
    public void OpenSubPage(PluginPage target)
    {
        if (_pageStub == null || _pageStub->Phase != PagePhase.Open || _shownPage is not { } shown || target.Removed)
        {
            return;
        }

        shown.Page.ReturnSlot = shown.Session.InZone ? shown.Session.ZoneIndex : 0;
        _pageStub->Next = target.Id;
        _pageStub->Open = 0;
    }

    /// <summary>Shows select and back for the whole page, since it has no game row to set the navigation bar.</summary>
    private void ShowNavBar()
    {
        _navBar!.ShowConfirmAndBack();
        _navBar.SetVisible(true);
    }
}
