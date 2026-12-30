using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Hemisphere.Data;
using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;
using Hemisphere.UI;
using Hemisphere.Utility;
using PolarisStructs.Tekken.Flow;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Host-wide side of <see cref="IModalGui"/>, on the game's dialog launcher (one native singleton). Screens build a
/// request through its vtable (begin, description, cursor, buttons, flags, commit, which returns a request id); a
/// coroutine of the launcher shows requests one at a time and, when one closes, calls a finish function with the
/// picked button (negative for cancel) and the request id. That function is hooked to complete plugin requests.
/// <list type="bullet">
/// <item>Requests are built on the game thread, only while the launcher is idle; others wait in a queue.</item>
/// <item>Screens create and delete the launcher, and battles don't have one. There the choice modal is the game's
/// <see cref="ListDialog"/>, opened directly, as Arcade asks "Return to the main menu?" after a lost match and as the Practice
/// menu confirms Return to Main Menu.</item>
/// <item>Input behind the modal: the game's screens run as fibers, and the Quit button keeps the main menu still by
/// waiting for its dialog inside the menu's own fiber. Plugin code can't wait inside a fiber, so instead the fiber
/// that asked for the modal (a screen's, when the request comes from a menu action) reads an empty menu pad until
/// shortly after the modal closes. Requests made from the main game loop don't block anything.</item>
/// <item>The text entry modal is another game dialog, <see cref="TextInputWindow"/>. It needs no launcher, but takes its turn in
/// the same queue.</item>
/// <item>Text goes in as text ids <c>HEMI_MODAL_&lt;id&gt;</c>, resolved through <see cref="MainMenuHooks"/>' text
/// lookup hook, so the game handles it like its own text.</item>
/// </list>
/// Layouts are from static analysis of the game build with PE timestamp 1794591136.
/// </summary>
internal sealed unsafe class ModalHooks
{
    private const string TextIdPrefix = "HEMI_MODAL_";

    // Dialog launcher vtable slots.
    private const int VtBegin = 0x08;           // void (launcher)
    private const int VtSetDescription = 0x10;  // void (launcher, std::string* moved, bool isTextId)
    private const int VtSetCursor = 0x18;       // void (launcher, int)
    private const int VtAddButton = 0x20;       // void (launcher, std::string* moved, bool enabled, bool isTextId, bool ghost)
    private const int VtCommit = 0x28;          // int (launcher): request id
    private const int VtIsIdle = 0x38;          // bool (launcher): nothing shown or waiting
    private const int VtSetCancelEnable = 0x50; // void (launcher, bool)

    // Menu pad vtable slots that hand out button bits: (self, out, slot) and (self, out).
    private static readonly int[] PadSlotReaders = [0x20, 0x28, 0x30];
    private static readonly int[] PadReaders = [0x40, 0x48];
    private const int UnblockDelayTicks = 2; // so the press that closed the modal doesn't reach the screen

    [Function(CallingConventions.Microsoft)]
    public delegate void FinishedFn(int result, uint requestId);

    [Function(CallingConventions.Microsoft)]
    public delegate nint PadSlotReadFn(nint pad, nint output, ulong slot);

    [Function(CallingConventions.Microsoft)]
    public delegate nint PadReadFn(nint pad, nint output);

    // Help: the game's help launcher only exists in some modes (not the main menu), so Hemisphere drives the help
    // widget object itself, the way training mode does: create, set the id, open, poll until closed, delete.
    private const int HelpLauncherVtIsClosed = 0x28; // bool (launcher): nothing pending or shown
    private const int HelpWidgetVtDelete = 0x00;     // scalar deleting destructor (this, flags)
    private const int HelpWidgetVtSetId = 0x08;      // void (widget, const char* id): stores the id's hash
    private const int HelpWidgetVtOpen = 0x28;       // void (widget): loads the pages and shows the widget
    private const int HelpWidgetVtIsClosed = 0x30;   // bool (widget)

    // Plugin help pages: the widget's page list is a std::vector of 0x60-byte pages, each three std::strings:
    // header text id, description text id, texture path (empty = no picture). The game fills it from its help
    // table when the widget's coroutine starts, appending only when the id's hash is found; a widget with no id
    // (hash 0) keeps what Hemisphere put there. Text ids go through the text lookup hook as HEMI_MODAL_<n>.
    private const int HelpWidgetPages = 0x38;        // std::vector<HelpPage>: first, last, end
    private const int HelpPageSize = 0x60;
    private const int HelpPageHeader = 0x00;
    private const int HelpPageDescription = 0x20;
    private const int HelpPageImage = 0x40;
    private const int StdStringCapacity = 0x18;      // MSVC std::string: buffer/SSO (16), size, capacity
    private const int HelpTextLifetimeTicks = 60;

    /// <summary>A queued modal: a choice (<see cref="Options"/>), a game help page (<see cref="HelpId"/>) a plugin
    /// help modal (<see cref="Help"/>) or a text entry (<see cref="Input"/>).</summary>
    private sealed record Request(
        ModalChoiceOptions? Options, string? HelpId, HelpModal? Help, TaskCompletionSource<int> Completion,
        IPluginLog Log, nint Fiber)
    {
        public TextInputOptions? Input { get; init; }

        /// <summary>Closes a text entry, or keeps it from opening.</summary>
        public CancellationToken Cancellation { get; init; }

        /// <summary>For a modal without options: closes it once completed.</summary>
        public Task? Until { get; init; }

        /// <summary>The text of a text entry that was confirmed.</summary>
        public string? EnteredText { get; set; }

        /// <summary>Brings back the menu that <see cref="ModalBackdrop.HideMenu"/> hid; run once the modal closes.</summary>
        public Action? Restore { get; set; }
    }

    /// <summary>The text entry on screen. After it, <see cref="IsClosed"/>, the game may still show its warning that the text is
    /// too short.</summary>
    private sealed record OpenTextInput(Request Request, TextInputWindow Window, GameScreen Screen)
    {
        public bool IsClosed { get; set; }
    }

    private readonly ConcurrentQueue<Request> _queue = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<int, HemisphereText> _texts = [];
    private readonly Dictionary<uint, (Request Request, int[] TextIds)> _open = [];
    private int _nextTextId = 1;

    private Hook<FinishedFn>? _finished;
    private nint _launcher; // address of the launcher pointer variable
    private nint _helpLauncher; // address of the help launcher pointer variable (optional)
    private delegate* unmanaged<nint> _createHelpWidget;
    private delegate* unmanaged<nint, nuint, void> _reserveHelpPages;
    private Request? _openHelp;
    private (Request Request, int[] TextIds)? _openDialog;
    private ListDialog* _dialog;
    private GameScreen _dialogScreen;
    private bool _isDialogClosing;
    private OpenTextInput? _openTextInput;
    private MainMenuHooks? _text;
    private nint _helpWidget;
    private int[] _helpTextIds = [];
    private delegate* unmanaged<nint, byte*, nuint, void> _assign; // std::string::assign(const char*, size)
    private Framework.Framework? _framework;

    // Fibers whose menu pad reads are blanked, with how many modals and menu handlers hold each (game thread only).
    private readonly Dictionary<nint, int> _blocked = [];
    private readonly List<Hook<PadSlotReadFn>> _padSlotHooks = [];
    private readonly List<Hook<PadReadFn>> _padHooks = [];
    private delegate* unmanaged<nint> _currentFiber;
    private nint _mainFiber;

    public bool IsInstalled { get; private set; }

    /// <summary>Tells which screen the game is on. Asked on the game thread.</summary>
    public Func<GameScreen>? CurrentScreen { get; set; }

    /// <summary>Hides the menu on screen for <see cref="ModalBackdrop.HideMenu"/> and returns what brings it back, or null when
    /// there is no menu it knows how to hide. Game thread.</summary>
    public Func<Action?>? HideMenu { get; set; }

    /// <summary>Raised on the game thread after a modal opened.</summary>
    public event Action? Opened;

    /// <summary>Raised on the game thread when a modal has closed. Another one may be waiting (<see cref="IsBusy"/>).</summary>
    public event Action? Closed;

    /// <summary>Whether a modal is open or waiting to open. Game thread only.</summary>
    public bool IsBusy
    {
        get
        {
            lock (_gate)
            {
                return _openHelp is not null || _openDialog is not null || _openTextInput is not null || _open.Count != 0 || !_queue.IsEmpty;
            }
        }
    }

    /// <summary>Whether a modal is open or waiting to open, Hemisphere's or one of the game's through its dialog and help
    /// launchers. Game thread only.</summary>
    public bool IsAnyOpen
    {
        get
        {
            var launcher = _launcher == 0 ? 0 : *(nint*)_launcher;
            return IsBusy || (launcher != 0 && !IsLauncherIdle(launcher)) || IsHelpLauncherOpen();
        }
    }

    public bool IsHelpInstalled => IsInstalled && _createHelpWidget != null;

    public bool IsTextInputInstalled => IsInstalled && TextInputWindow.IsAvailable;

    public bool IsCustomHelpInstalled => IsHelpInstalled && _reserveHelpPages != null;

    public void Install(GameAddresses addresses, MainMenuHooks text, Framework.Framework framework)
    {
        if (!addresses.TryGet(GameAddress.DialogLauncher, out var launcher)
            || !addresses.TryGet(GameAddress.StdStringAssign, out var assign)
            || !addresses.TryGet(GameAddress.DialogFinished, out var finished))
        {
            Logger.Warning("No dialog launcher on this game version: IModalGui will not show modals.");
            return;
        }

        _launcher = launcher;
        _assign = (delegate* unmanaged<nint, byte*, nuint, void>)assign;
        _framework = framework;
        _text = text;
        text.AddTextSource(TextIdPrefix, ResolveText);
        _finished = new Hook<FinishedFn>(finished, OnFinished);
        _finished.Enable();
        framework.Update += _ => Pump();
        IsInstalled = true;

        if (addresses.TryGet(GameAddress.HelpDialogLauncher, out var helpLauncher))
        {
            _helpLauncher = helpLauncher;
        }

        if (addresses.TryGet(GameAddress.HelpDialogCreate, out var createHelp))
        {
            _createHelpWidget = (delegate* unmanaged<nint>)createHelp;
            if (addresses.TryGet(GameAddress.HelpDialogReservePages, out var reserve))
            {
                _reserveHelpPages = (delegate* unmanaged<nint, nuint, void>)reserve;
            }
            else
            {
                Logger.Warning("No help page list on this game version: plugin help modals will not be shown.");
            }
        }
        else
        {
            Logger.Warning("No help dialog on this game version: IModalGui.ShowHelp will not show modals.");
        }

        if (addresses.TryGet(GameAddress.MenuPadVtable, out var padVtable))
        {
            InstallInputBlock(padVtable);
        }
        else
        {
            Logger.Warning("No menu pad vtable: screens behind Hemisphere's modals will still take input.");
        }
    }

    private void InstallInputBlock(nint vtable)
    {
        // GetCurrentFiber is an inline read of gs:[0x20], so it comes from a tiny native stub.
        ReadOnlySpan<byte> stub = [0x65, 0x48, 0x8B, 0x04, 0x25, 0x20, 0x00, 0x00, 0x00, 0xC3]; // mov rax, gs:[20h]; ret
        var code = VirtualAlloc(0, (nuint)stub.Length, 0x3000, 0x40);
        if (code == 0)
        {
            Logger.Warning("Could not allocate the fiber stub: screens behind Hemisphere's modals will still take input.");
            return;
        }

        stub.CopyTo(new Span<byte>((void*)code, stub.Length));
        _currentFiber = (delegate* unmanaged<nint>)code;

        foreach (var slot in PadSlotReaders)
        {
            var index = _padSlotHooks.Count;
            var reader = slot;
            _padSlotHooks.Add(new Hook<PadSlotReadFn>(((nint*)vtable)[slot / 8],
                (pad, output, padSlot) => Blank(_padSlotHooks[index].Original(pad, output, padSlot), reader)));
            _padSlotHooks[index].Enable();
        }

        foreach (var slot in PadReaders)
        {
            var index = _padHooks.Count;
            var reader = slot;
            _padHooks.Add(new Hook<PadReadFn>(((nint*)vtable)[slot / 8],
                (pad, output) => Blank(_padHooks[index].Original(pad, output), reader)));
            _padHooks[index].Enable();
        }

        IsMenuPadHooked = true;
    }

    [DllImport("kernel32.dll")]
    private static extern nint VirtualAlloc(nint address, nuint size, uint type, uint protect);

    /// <summary>The thread's main fiber, where the engine tick and Hemisphere's own per-frame work run (0 until known).</summary>
    public nint MainFiber => _mainFiber;

    /// <summary>The fiber the game thread is running now (0 when unknown).</summary>
    public nint CurrentFiber => _currentFiber == null ? 0 : _currentFiber();

    /// <summary>Whether the fiber running now is held by a modal (its menu pad reads are blanked). Game thread.</summary>
    public bool IsCurrentFiberBlocked => _blocked.Count != 0 && _blocked.ContainsKey(CurrentFiber);

    /// <summary>Whether a fiber is held by a modal (<see cref="Block"/>). Game thread only.</summary>
    public bool IsBlocked(nint fiber) => fiber != 0 && _blocked.ContainsKey(fiber);

    /// <summary>Whether menu pad reads go through <see cref="MenuPadFilter"/>.</summary>
    public bool IsMenuPadHooked { get; private set; }

    /// <summary>Changes the button bits of every menu pad read that is not blanked: gets the bits and the vtable offset of the
    /// reader (0x20 pressed, 0x28 repeated, 0x30 held, 0x40 and 0x48 without a pad slot), returns the bits to hand out. Game
    /// thread; must not throw.</summary>
    public Func<uint, int, uint>? MenuPadFilter { get; set; }

    /// <summary>Blanks a menu pad read made from a blocked fiber, and passes the others through <see cref="MenuPadFilter"/>.</summary>
    private nint Blank(nint output, int reader)
    {
        if (output == 0)
        {
            return output;
        }

        if (_blocked.Count != 0 && _blocked.ContainsKey(CurrentFiber))
        {
            *(uint*)output = 0;
        }
        else if (MenuPadFilter is { } filter)
        {
            *(uint*)output = filter(*(uint*)output, reader);
        }

        return output;
    }

    /// <summary>Makes a fiber read an empty menu pad until <see cref="Unblock"/>. Game thread only.</summary>
    public void Block(nint fiber)
    {
        if (fiber != 0)
        {
            _blocked[fiber] = _blocked.GetValueOrDefault(fiber) + 1;
        }
    }

    /// <summary>When called from a screen's fiber (a menu action), holds that screen still until <see cref="Unblock"/>.</summary>
    /// <returns>The fiber to unblock, or 0 when there is none.</returns>
    public nint BlockCallingScreen()
    {
        if (_framework?.IsGameThread != true || _currentFiber == null)
        {
            return 0;
        }

        var current = CallingScreenFiber != 0 ? CallingScreenFiber : CurrentFiber;
        if (current == _mainFiber)
        {
            return 0;
        }

        Block(current);
        return current;
    }

    /// <summary>Set by a menu that runs a plugin handler on the next tick rather than inside its own fiber (the Options rows),
    /// around the call: modals the handler asks for, also after an await, hold that screen's fiber still, as from a menu action.
    /// Flows with the handler's async calls.</summary>
    public nint CallingScreenFiber
    {
        get => _callingScreenFiber.Value;
        set => _callingScreenFiber.Value = value;
    }

    private readonly AsyncLocal<nint> _callingScreenFiber = new();

    public void Unblock(nint fiber)
    {
        if (fiber != 0 && _blocked.TryGetValue(fiber, out var count))
        {
            if (count <= 1)
            {
                _blocked.Remove(fiber);
            }
            else
            {
                _blocked[fiber] = count - 1;
            }
        }
    }

    /// <summary>Queues a choice modal; it opens on the game thread once the launcher is idle.</summary>
    public Task<int> ShowChoice(ModalChoiceOptions options, IPluginLog log) =>
        Enqueue(fiber => new Request(options, null, null, new(), log, fiber)).Completion.Task;

    /// <summary>Queues a modal with only a text, which the player can't close. It closes once <paramref name="until"/> has
    /// completed, also when that failed, and doesn't open when that is already so by its turn.</summary>
    /// <returns>A task that completes when the modal is gone. It doesn't pass on an error of <paramref name="until"/>.</returns>
    public Task ShowUntil(HemisphereText text, Task until, IPluginLog log)
    {
        var options = new ModalChoiceOptions { Text = text, Options = [], CanCancel = false };
        return Enqueue(fiber => new Request(options, null, null, new(), log, fiber) { Until = until }).Completion.Task;
    }

    public Task ShowHelp(string helpId, IPluginLog log) =>
        Enqueue(fiber => new Request(null, helpId, null, new(), log, fiber)).Completion.Task;

    public Task ShowHelp(HelpModal modal, IPluginLog log) =>
        Enqueue(fiber => new Request(null, null, modal, new(), log, fiber)).Completion.Task;

    /// <summary>Queues a text entry modal.</summary>
    /// <returns>The confirmed text, or null when the player cancelled or the modal had to close.</returns>
    public Task<string?> ShowTextInput(TextInputOptions options, IPluginLog log, CancellationToken cancellation)
    {
        var request = Enqueue(fiber =>
            new Request(null, null, null, new(), log, fiber) { Input = options, Cancellation = cancellation });
        return request.Completion.Task.ContinueWith(
            closed =>
            {
                closed.GetAwaiter().GetResult(); // passes on why it could not open
                return request.EnteredText;
            },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private Request Enqueue(Func<nint, Request> create)
    {
        var request = create(BlockCallingScreen());
        _queue.Enqueue(request);
        return request;
    }

    private string? ResolveText(int id)
    {
        lock (_gate)
        {
            return _texts.GetValueOrDefault(id).Resolve();
        }
    }

    private nint Vt(nint launcher, int slot) => (*(nint**)launcher)[slot / 8];

    private void Pump()
    {
        // The engine tick runs on the thread's main fiber; screens run on their own.
        if (_currentFiber != null)
        {
            _mainFiber = CurrentFiber;
        }

        if (_openHelp is { } openHelp)
        {
            var widget = _helpWidget;
            if (((delegate* unmanaged<nint, byte>)Vt(widget, HelpWidgetVtIsClosed))(widget) == 0)
            {
                return; // still open
            }

            _openHelp = null;
            _helpWidget = 0;
            ((delegate* unmanaged<nint, int, nint>)Vt(widget, HelpWidgetVtDelete))(widget, 1);
            DropTextsLater(_helpTextIds);
            _helpTextIds = [];
            Finish(openHelp, 0);
        }

        var screen = CurrentScreen?.Invoke() ?? default;
        var isInBattle = screen == GameScreen.Battle;
        if (_openDialog is not null && !UpdateDialog(screen))
        {
            return; // still open
        }

        if (_openTextInput is { } openInput && !UpdateTextInput(openInput))
        {
            return; // still open
        }

        var launcher = *(nint*)_launcher;
        if (launcher == 0)
        {
            CancelLostRequests();
        }

        if (_queue.IsEmpty)
        {
            return;
        }

        // One modal at a time across both launchers.
        // Battles have no launcher, and neither has the Options menu: there a choice uses the game's list dialog directly.
        // So does a modal without options, everywhere: the launcher has no way to close its dialog.
        var isWait = _queue.TryPeek(out var first) && first.Until is not null;
        var useDialog = (isInBattle || launcher == 0 || isWait) && ListDialog.Addresses.Create.Value != 0
            && first?.Options is not null;
        var needsLauncher = !useDialog && !(_queue.TryPeek(out var next) && next.Input is not null);
        if ((launcher == 0 ? needsLauncher : (!useDialog || (isWait && !isInBattle)) && !IsLauncherIdle(launcher))
            || IsHelpLauncherOpen())
        {
            return;
        }

        if (!_queue.TryDequeue(out var request))
        {
            return;
        }

        try
        {
            if (request.Input is { } input)
            {
                if (request.Cancellation.IsCancellationRequested)
                {
                    Finish(request, 0); // the plugin was unloaded while it waited
                    return;
                }

                _openTextInput = new OpenTextInput(request, new TextInputWindow(input, _text!), CurrentScreen?.Invoke() ?? default);
            }
            else if (request.HelpId is not null || request.Help is not null)
            {
                if (_createHelpWidget == null || (request.Help is not null && _reserveHelpPages == null))
                {
                    throw new InvalidOperationException("The game's help dialog is not available.");
                }

                _helpWidget = OpenHelp(request);
                _openHelp = request;
            }
            else if (request.Until is { IsCompleted: true })
            {
                Finish(request, 0); // nothing left to wait for
                return;
            }
            else if (request.Until is not null && !useDialog)
            {
                throw new InvalidOperationException("The game's list dialog is not available.");
            }
            else if (useDialog)
            {
                if (request.Options!.Backdrop == ModalBackdrop.HideMenu)
                {
                    request.Restore = HideMenu?.Invoke();
                }

                OpenDialog(request, isInBattle);
            }
            else
            {
                Open(launcher, request);
            }

            Opened?.Invoke();
        }
        catch (Exception ex)
        {
            request.Log.Error("Opening a modal failed.", ex);
            Fail(request, ex);
        }
    }

    private nint OpenHelp(Request request)
    {
        var widget = _createHelpWidget();
        if (widget == 0)
        {
            throw new InvalidOperationException("The game could not create a help dialog.");
        }

        if (request.Help is { } help)
        {
            FillHelpPages(widget, help); // no id: the game's table adds nothing
        }
        else
        {
            var bytes = Encoding.UTF8.GetBytes(request.HelpId + "\0");
            fixed (byte* data = bytes)
            {
                ((delegate* unmanaged<nint, byte*, void>)Vt(widget, HelpWidgetVtSetId))(widget, data);
            }
        }

        ((delegate* unmanaged<nint, void>)Vt(widget, HelpWidgetVtOpen))(widget);
        return widget;
    }

    /// <summary>Writes the plugin's pages into the widget's page list, with the game's own vector and string
    /// functions so the widget can free them.</summary>
    private void FillHelpPages(nint widget, HelpModal help)
    {
        var textIds = new int[help.Pages.Count * 2];
        lock (_gate)
        {
            for (var i = 0; i < help.Pages.Count; i++)
            {
                var page = help.Pages[i];
                textIds[i * 2] = AddText(page.Header ?? help.Header);
                textIds[i * 2 + 1] = AddText(page.Description);
            }
        }

        _helpTextIds = textIds;
        var vector = widget + HelpWidgetPages;
        _reserveHelpPages(vector, (nuint)help.Pages.Count);
        for (var i = 0; i < help.Pages.Count; i++)
        {
            var element = *(nint*)(vector + 8);
            NativeMemory.Clear((void*)element, HelpPageSize);
            AssignString(element + HelpPageHeader, $"{TextIdPrefix}{textIds[i * 2]}");
            AssignString(element + HelpPageDescription, $"{TextIdPrefix}{textIds[i * 2 + 1]}");
            AssignString(element + HelpPageImage, ImagePath(help.Pages[i].Image));
            *(nint*)(vector + 8) = element + HelpPageSize;
        }
    }

    /// <summary>Makes <paramref name="text"/> into the empty MSVC std::string at <paramref name="address"/>.</summary>
    private void AssignString(nint address, string text)
    {
        *(nuint*)(address + StdStringCapacity) = 15; // empty, using the inline buffer
        var bytes = Encoding.UTF8.GetBytes(text);
        fixed (byte* data = bytes)
        {
            _assign(address, data, (nuint)bytes.Length);
        }
    }

    /// <summary>Turns <c>/Game/Path/Name</c> into the object path <c>/Game/Path/Name.Name</c> the game loads.</summary>
    private static string ImagePath(string? image)
    {
        if (string.IsNullOrWhiteSpace(image))
        {
            return "";
        }

        var name = image[(image.LastIndexOf('/') + 1)..];
        return name.Contains('.') ? image : $"{image}.{name}";
    }

    private void DropTextsLater(int[] textIds)
    {
        if (textIds.Length == 0)
        {
            return;
        }

        _ = _framework!.RunOnTick(() =>
        {
            lock (_gate)
            {
                foreach (var id in textIds)
                {
                    _texts.Remove(id);
                }
            }

            return true;
        }, TimeSpan.Zero, HelpTextLifetimeTicks, CancellationToken.None);
    }

    /// <summary>The text and then the options, as text IDs.</summary>
    private int[] AddTexts(ModalChoiceOptions options)
    {
        lock (_gate)
        {
            return [AddText(options.Text), .. options.Options.Select(AddText)];
        }
    }

    /// <summary>Shows a choice modal without the launcher.</summary>
    private void OpenDialog(Request request, bool isInBattle)
    {
        var options = request.Options!;
        _dialogScreen = CurrentScreen?.Invoke() ?? default;
        var dialog = ListDialog.Create(0);
        if (dialog == null)
        {
            throw new InvalidOperationException("The game could not create a dialog.");
        }

        var textIds = AddTexts(options);
        _dialog = dialog;
        _isDialogClosing = false;
        _openDialog = (request, textIds);
        for (var i = 0; i < textIds.Length; i++)
        {
            fixed (byte* textId = Encoding.ASCII.GetBytes($"{TextIdPrefix}{textIds[i]}\0"))
            {
                if (i == 0)
                {
                    dialog->SetText(textId);
                }
                else
                {
                    dialog->AddEntry(textId, i - 1, 0, -1, true);
                }
            }
        }

        var dim = options.Backdrop switch
        {
            ModalBackdrop.None => false,
            ModalBackdrop.Dim => true,
            ModalBackdrop.HideMenu => request.Restore is null, // nothing hidden: dim instead
            _ => !isInBattle,
        };
        if (!dim)
        {
            dialog->HideBackground();
        }

        dialog->SetCancelEnabled(options.CanCancel);
        if (options.Options.Count != 0)
        {
            dialog->SetCursor(options.DefaultOption);
        }

        dialog->Open(false, 3, true);
        Logger.Info($"Modal opened as a list dialog on {_dialogScreen} (dialog launcher: {(*(nint*)_launcher == 0 ? "none" : "present")}).");
    }

    /// <summary>Checks whether the dialog of <see cref="OpenDialog"/> has closed. It goes away with the screen it opened on.</summary>
    private bool UpdateDialog(GameScreen screen)
    {
        var dialog = _dialog;
        var isDecided = dialog->IsDecided();
        if (!isDecided && screen == _dialogScreen)
        {
            if (!_isDialogClosing && _openDialog!.Value.Request.Until is { IsCompleted: true })
            {
                _isDialogClosing = true;
                dialog->Close();
            }

            return false;
        }

        var result = isDecided && !dialog->IsCancelled() ? dialog->GetCursor() : -1;
        var (request, textIds) = _openDialog!.Value;
        _openDialog = null;
        _dialog = null;
        dialog->Destroy(true);
        DropTextsLater(textIds);
        Finish(request, result);
        return true;
    }

    /// <summary>Checks on the text entry modal. False while the player is not done with it.</summary>
    private bool UpdateTextInput(OpenTextInput input)
    {
        var (request, window, screen) = input;
        var mustClose = request.Cancellation.IsCancellationRequested || CurrentScreen?.Invoke() != screen;
        if (!input.IsClosed)
        {
            try
            {
                if (!window.Update() && !mustClose)
                {
                    return false;
                }

                request.EnteredText = window.Result;
                window.Close();
                input.IsClosed = true;
            }
            catch (Exception ex)
            {
                _openTextInput = null;
                window.Close();
                window.RestoreTexts();
                request.Log.Error("Showing a text entry modal failed.", ex);
                Fail(request, ex);
                return true;
            }
        }

        // The warning about a text that is too short is an ordinary request to the launcher.
        var launcher = *(nint*)_launcher;
        if (!mustClose && launcher != 0 && !IsLauncherIdle(launcher))
        {
            return false;
        }

        _openTextInput = null;
        window.RestoreTexts();
        Finish(request, 0);
        return true;
    }

    private bool IsLauncherIdle(nint launcher) => ((delegate* unmanaged<nint, byte>)Vt(launcher, VtIsIdle))(launcher) != 0;

    private bool IsHelpLauncherOpen()
    {
        var help = _helpLauncher == 0 ? 0 : *(nint*)_helpLauncher;
        return help != 0 && ((delegate* unmanaged<nint, byte>)Vt(help, HelpLauncherVtIsClosed))(help) == 0;
    }

    /// <summary>A screen that closes deletes the launcher with its open requests, which then never finish.</summary>
    private void CancelLostRequests()
    {
        (Request Request, int[] TextIds)[] lost;
        lock (_gate)
        {
            if (_open.Count == 0)
            {
                return;
            }

            lost = [.. _open.Values];
            _open.Clear();
        }

        foreach (var (request, textIds) in lost)
        {
            DropTextsLater(textIds);
            Finish(request, -1);
        }
    }

    private void Open(nint launcher, Request request)
    {
        var options = request.Options!;
        var textIds = AddTexts(options);
        ((delegate* unmanaged<nint, void>)Vt(launcher, VtBegin))(launcher);
        using (var description = new NativeString(_assign, $"{TextIdPrefix}{textIds[0]}"))
        {
            ((delegate* unmanaged<nint, nint, byte, void>)Vt(launcher, VtSetDescription))(launcher, description.Address, 1);
        }

        ((delegate* unmanaged<nint, int, void>)Vt(launcher, VtSetCursor))(launcher, options.DefaultOption);
        for (var i = 0; i < options.Options.Count; i++)
        {
            using var label = new NativeString(_assign, $"{TextIdPrefix}{textIds[i + 1]}");
            ((delegate* unmanaged<nint, nint, byte, byte, byte, void>)Vt(launcher, VtAddButton))(launcher, label.Address, 1, 1, 0);
        }

        ((delegate* unmanaged<nint, byte, void>)Vt(launcher, VtSetCancelEnable))(launcher, options.CanCancel ? (byte)1 : (byte)0);
        var id = (uint)((delegate* unmanaged<nint, int>)Vt(launcher, VtCommit))(launcher);
        lock (_gate)
        {
            _open[id] = (request, textIds);
        }
    }

    private int AddText(HemisphereText text)
    {
        var id = _nextTextId++;
        _texts[id] = text;
        return id;
    }

    private void OnFinished(int result, uint requestId)
    {
        _finished!.Original(result, requestId);

        (Request Request, int[] TextIds) open;
        lock (_gate)
        {
            if (!_open.Remove(requestId, out open))
            {
                return;
            }
        }

        // The texts are kept until the box is gone from screen, then dropped.
        _ = _framework!.RunOnTick(() =>
        {
            lock (_gate)
            {
                foreach (var id in open.TextIds)
                {
                    _texts.Remove(id);
                }
            }

            return true;
        }, TimeSpan.Zero, 60, CancellationToken.None);

        Finish(open.Request, result < 0 ? -1 : result);
    }

    /// <summary>Completes a request on the game thread, so awaiting plugins continue there. The screen stays blocked
    /// a little longer so the press that closed the modal doesn't reach it.</summary>
    private static void RestoreMenu(Request request)
    {
        var restore = request.Restore;
        request.Restore = null;
        try
        {
            restore?.Invoke();
        }
        catch (Exception ex)
        {
            Logger.Error("Bringing back the menu behind a modal failed.", ex);
        }
    }

    private void Finish(Request request, int value)
    {
        RestoreMenu(request);
        _ = _framework!.RunOnGameThread(() => request.Completion.TrySetResult(value));
        _ = _framework.RunOnTick(() =>
        {
            Unblock(request.Fiber);
            return true;
        }, TimeSpan.Zero, UnblockDelayTicks, CancellationToken.None);
        Closed?.Invoke();
    }

    private void Fail(Request request, Exception error)
    {
        RestoreMenu(request);
        Unblock(request.Fiber);
        request.Completion.TrySetException(error);
        Closed?.Invoke();
    }

    /// <summary>A zeroed MSVC <c>std::string</c> (0x20 bytes) filled with the game's own assign, so the game can free
    /// its buffer. The launcher moves from it; only the 0x20 bytes are freed here.</summary>
    private readonly struct NativeString : IDisposable
    {
        public NativeString(delegate* unmanaged<nint, byte*, nuint, void> assign, string text)
        {
            Address = (nint)NativeMemory.AllocZeroed(0x20);
            var bytes = Encoding.UTF8.GetBytes(text);
            fixed (byte* data = bytes)
            {
                assign(Address, data, (nuint)bytes.Length);
            }
        }

        public nint Address { get; }

        public void Dispose() => NativeMemory.Free((void*)Address);
    }
}
