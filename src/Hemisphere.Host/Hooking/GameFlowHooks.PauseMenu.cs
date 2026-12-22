using System.Runtime.InteropServices;
using System.Text;
using Hemisphere.Helper;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Flow;
using PauseMenu = Hemisphere.Plugin.Services.PauseMenu;
using PauseMenuObject = PolarisStructs.Tekken.Flow.PauseMenu;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// The game's own pause menu, with the options of <see cref="BattleSetup.PauseMenu"/>.
/// <para>
/// Each battle has one menu object, with its own copy of the lists of entries for each menu type. While the menu is closed,
/// the plugin's options are written over the list of the type in use. The game reads it when the player pauses, and the copy
/// goes away with the battle, so nothing has to be put back. A menu type of our own would not do: Controller Setup behaves
/// differently for the types of Versus.
/// </para>
/// <para>
/// An entry is an ID in a global table, which has its text ID and its action. Options with a bind get an item of their own in
/// there. Their action is a native function (<see cref="BuildPauseMenu"/>), because it has to wait inside the menu's fiber until
/// the scene update has run the bind (<see cref="UpdatePauseBind"/>).
/// </para>
/// </summary>
internal sealed unsafe partial class GameFlowHooks
{
    private const string PauseTextIdPrefix = "HEMI_PAUSE_"; // with the number at most 15 characters, see WriteShortString
    private const int PauseTextIds = 10_000;

    /// <summary>Items for options of the game that have a bind: this plus the game's ID, which is below 0x100.</summary>
    private const int FirstBoundPauseItem = 0x3000;

    /// <summary>Items for a plugin's own options: this plus the position in the menu.</summary>
    private const int FirstOwnPauseItem = 0x4000;

    // In the function that fills the menu (+5F34F70): the loop that makes the empty rows, always 13. With more entries than
    // rows the game reads past them. The number is a signed byte.
    private const string PauseRowLoop = "FF C5 83 FD 0D 0F 8C ?? ?? ?? ??";
    private const int PauseRowCountOffset = 4;
    private const byte PauseRows = 13;
    private const int MaxPauseRows = sbyte.MaxValue;

    // In +5F32A80, which runs the action of the picked entry: reads the item table (+9BE1D38).
    private const string PauseItemTable = "4C 8B 05 ?? ?? ?? ?? 8B 97 88 00 00 00 49 8B C8 49 8B 40 08";

    // The end of Quick Select on the pause menu (+5F32310), which starts the running match again. Offsets from the match.
    private const string PauseRestart =
        "48 8B 0D ?? ?? ?? ?? BA 01 00 00 00 48 8B 01 FF 50 28 80 BE AB 00 00 00 00 74 41";
    private const int RestartGetReplay = -0x3D;   // +5A85070
    private const int RestartResetReplay = -0x30; // +5A84550: what GetReplay returned
    private const int RestartSound = 0x31;
    private const int RestartGetSound = 0x3D;
    private const int RestartPrepare = 0x79;      // +58EC1B0: rules, whether the stage changed
    private const int RestartReset = 0x84;        // +58F0E70: rules, fiber
    private const int RestartRun = 0x96;          // +58EC920: rules, fiber, 1, 1

    private const int PauseMenuCode = 0x100;

    private enum PauseCommand
    {
        Reopen,
        Resume,
        End,
        Restart,
    }

    /// <summary>What the native action reads and writes; the code comes right after it.</summary>
    [StructLayout(LayoutKind.Explicit, Size = PauseMenuCode)]
    private struct PauseMenuState
    {
        // The game's functions; Fade and Sound are the addresses of pointers to objects.
        [FieldOffset(0x00)] public nint Wait;
        [FieldOffset(0x08)] public nint SetChoice;
        [FieldOffset(0x10)] public nint Fade;
        [FieldOffset(0x18)] public nint GetReplay;
        [FieldOffset(0x20)] public nint ResetReplay;
        [FieldOffset(0x28)] public nint Sound;
        [FieldOffset(0x30)] public nint GetSound;
        [FieldOffset(0x38)] public nint Prepare;
        [FieldOffset(0x40)] public nint Reset;
        [FieldOffset(0x48)] public nint Restart;

        /// <summary>The rules object of the battle, for <see cref="PauseCommand.Restart"/>.</summary>
        [FieldOffset(0x50)] public nint Rules;

        /// <summary>The index of the picked entry plus 1. The action waits until this is 0 again.</summary>
        [FieldOffset(0x58)] public int Picked;

        /// <summary>What the action does then. Set it before <see cref="Picked"/>.</summary>
        [FieldOffset(0x5C)] public PauseCommand Command;

        // Two std::function implementations: objects that are only a pointer to their vtable (copy, move, call, type, delete,
        // get), and those vtables.
        [FieldOffset(0x60)] public fixed long ActionVtable[6];
        [FieldOffset(0x90)] public fixed long DecidedVtable[6];
        [FieldOffset(0xC0)] public nint Action;
        [FieldOffset(0xC8)] public nint Decided;

        [FieldOffset(0xD0)] public fixed uint FunctionTable[3];
        [FieldOffset(PauseMenuUnwindInfo)] public fixed byte UnwindInfo[0xC];
    }

    private const int PauseMenuUnwindInfo = 0xDC;

    /// <summary>The options that were written into the menu of a match.</summary>
    private sealed class ShownPauseMenu(ModeStep.Battle step, PauseMenuOption[]? source, PauseMenuOption[] options, int[] ids)
    {
        public ModeStep.Battle Step { get; } = step;

        /// <summary>What the plugin's list had; null for the game's own menu, after the plugin emptied its list.</summary>
        public PauseMenuOption[]? Source { get; } = source;

        /// <summary>What the menu shows.</summary>
        public PauseMenuOption[] Options { get; } = options;

        /// <summary>The item of each of the <see cref="Options"/>.</summary>
        public int[] Ids { get; } = ids;

        /// <summary>The running bind, and the match it got.</summary>
        public Task? Bind { get; set; }

        public PausedBattle? Match { get; set; }
    }

    private PauseMenuState* _pauseMenuState;
    private PauseMenuItemNode** _pauseItems;
    private nint _pauseRowCount;
    private byte _patchedPauseRows = PauseRows;
    private ShownPauseMenu? _shownPauseMenu;
    private int _nextPauseTextId;
    private volatile OptionTexts? _pauseTexts;

    // Set when the game gives the menu its type, which it does each frame of a fight while the menu is closed. Taken by the next
    // scene update, so that a menu object is never used after its battle.
    private PauseMenuObject* _livePauseMenu;

    /// <summary>Each scene update: keeps the plugin's options in the pause menu of the running match, and runs the bind of a
    /// picked one.</summary>
    private void UpdatePauseMenu(GameSequence* sequence)
    {
        var menu = _livePauseMenu;
        _livePauseMenu = null;
        if (_pauseMenuState == null || _isVideoPlaying)
        {
            return; // a video has a menu of its own
        }

        if (sequence->CurrentScene != SceneId.Battle)
        {
            ResetPauseMenu();
            return;
        }

        if (Volatile.Read(ref _pauseMenuState->Picked) != 0)
        {
            UpdatePauseBind();
            return;
        }

        if (menu != null && !menu->IsOpen && _session is { ExitRequested: false, Current: ModeStep.Battle step } session)
        {
            FillPauseMenu(session, step, menu);
        }
    }

    private void FillPauseMenu(ModeSession session, ModeStep.Battle step, PauseMenuObject* menu)
    {
        var shown = _shownPauseMenu?.Step == step ? _shownPauseMenu : null;
        var wanted = step.Setup.PauseMenu;
        if (wanted is null or { Count: 0 } && shown is null)
        {
            return;
        }

        var list = menu->FindList(menu->MenuType);
        if (list == null || (shown is not null && IsPauseMenuCurrent(shown, wanted, list)))
        {
            return;
        }

        PauseMenuOption[]? source = wanted is { Count: > 0 } ? [.. wanted] : null;
        if (source?.Length > MaxPauseRows)
        {
            session.Log.Warning($"The pause menu has {source.Length} options; the game can only take {MaxPauseRows}.");
        }

        // The game takes Photo Mode out of all lists when it is unavailable. This list is never changed here, because a custom
        // mode's opponent is the CPU, which has another type.
        var hasPhotoMode = HasPauseItem(menu->FindList(PauseMenuVersus), (int)PauseMenuItem.PhotoMode);
        PauseMenuOption[] options =
        [
            .. (source ?? [.. PauseMenu.CreateDefault(step.Setup.Menus)])
                .Where(option => (hasPhotoMode || option is not { Item: PauseMenuItem.PhotoMode, OnSelected: null })
                    && option is not { Item: PauseMenuItem.SkipMovie, OnSelected: null })
                .Take(MaxPauseRows),
        ];

        if (source?.Any(static option => option is { Item: PauseMenuItem.SkipMovie, OnSelected: null }) == true)
        {
            session.Log.Warning("Skip Movie does nothing in a match, so the pause menu leaves it out.");
        }

        if (!SetPauseRows((byte)Math.Max((int)PauseRows, options.Length)))
        {
            session.Log.Warning("Could not make room in the pause menu; only its first options are shown.");
            options = [.. options.Take(PauseRows)];
        }

        var ids = AddPauseItems(options);
        WritePauseList(list, ids);
        _shownPauseMenu = new ShownPauseMenu(step, source, options, ids);
        Logger.Info($"Custom mode '{session.Id}': the pause menu has {string.Join(", ", options.Select(static o => $"'{o}'"))}.");
    }

    /// <summary>Whether the menu already has what the plugin wants. A rematch may bring a new menu object, so the list itself
    /// counts too.</summary>
    private static bool IsPauseMenuCurrent(ShownPauseMenu shown, PauseMenu? wanted, PauseMenuListNode* list)
    {
        if (list->Last - list->First != shown.Ids.Length || (wanted?.Count ?? 0) != (shown.Source?.Length ?? 0))
        {
            return false;
        }

        for (var i = 0; i < shown.Ids.Length; i++)
        {
            if (list->First[i].ItemId != shown.Ids[i])
            {
                return false;
            }
        }

        for (var i = 0; i < shown.Source?.Length; i++)
        {
            if (!ReferenceEquals(wanted![i], shown.Source[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasPauseItem(PauseMenuListNode* list, int id)
    {
        if (list != null)
        {
            for (var entry = list->First; entry != list->Last; entry++)
            {
                if (entry->ItemId == id)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Makes sure the game's table has an item for each option. Returns their IDs.</summary>
    private int[] AddPauseItems(PauseMenuOption[] options)
    {
        if (_nextPauseTextId + options.Length > PauseTextIds)
        {
            _nextPauseTextId = 0;
        }

        // New IDs each time, so that nothing keeps showing an earlier text.
        var firstTextId = _nextPauseTextId;
        _nextPauseTextId += options.Length;
        _pauseTexts = new OptionTexts(firstTextId, [.. options.Select(static o => o.Text)]);

        var ids = new int[options.Length];
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case { Item: { } item, OnSelected: null }:
                    ids[i] = (int)item;
                    break;

                case { Item: { } item }:
                    ids[i] = FirstBoundPauseItem + (int)item;
                    if (FindPauseItem(ids[i]) == null)
                    {
                        AddPauseItem(ids[i], ReadPauseLabel((int)item));
                    }

                    break;

                default:
                    ids[i] = FirstOwnPauseItem + i;
                    var label = Encoding.ASCII.GetBytes($"{PauseTextIdPrefix}{firstTextId + i}");
                    var node = FindPauseItem(ids[i]);
                    if (node == null)
                    {
                        AddPauseItem(ids[i], label);
                    }
                    else
                    {
                        WriteShortString(node->Label, label);
                    }

                    break;
            }
        }

        return ids;
    }

    private PauseMenuItemNode* FindPauseItem(int id)
    {
        var node = (*_pauseItems)->Parent;
        while (!node->IsNil && node->ItemId != id)
        {
            node = id < node->ItemId ? node->Left : node->Right;
        }

        return node->IsNil ? null : node;
    }

    /// <summary>Adds an item that runs the native action. It stays in the table, where nothing shows it unless a list has
    /// its ID.</summary>
    private void AddPauseItem(int id, ReadOnlySpan<byte> label)
    {
        var node = (PauseMenuItemNode*)_mainMenu!.NewNode((nint)_pauseItems, sizeof(PauseMenuItemNode), id);
        if (label.Length <= ShortStringCapacity)
        {
            WriteShortString(node->Label, label);
        }
        else
        {
            // The table frees its strings when the game closes, so this has to be the game's memory.
            var capacity = label.Length | ShortStringCapacity;
            var text = _gameAlloc((nuint)capacity + 1);
            label.CopyTo(new Span<byte>((void*)text, capacity));
            *(byte*)(text + label.Length) = 0;
            *(nint*)node->Label = text;
            *(long*)(node->Label + 0x10) = label.Length;
            *(long*)(node->Label + 0x18) = capacity;
        }

        node->OnDecided = (nint)(&_pauseMenuState->Decided);
        node->Action = (nint)(&_pauseMenuState->Action);
        _mainMenu.LinkNode((nint)_pauseItems, (nint)node);
    }

    /// <summary>The text ID of one of the game's items.</summary>
    private byte[] ReadPauseLabel(int id)
    {
        var node = FindPauseItem(id);
        if (node == null)
        {
            return [];
        }

        var isShort = *(long*)(node->Label + 0x18) <= ShortStringCapacity;
        return new ReadOnlySpan<byte>(isShort ? node->Label : *(byte**)node->Label, (int)*(long*)(node->Label + 0x10)).ToArray();
    }

    private void WritePauseList(PauseMenuListNode* list, int[] ids)
    {
        PauseMenuEntry* entries = null;
        if (ids.Length > 0)
        {
            entries = (PauseMenuEntry*)_gameAlloc((nuint)(ids.Length * sizeof(PauseMenuEntry)));
            for (var i = 0; i < ids.Length; i++)
            {
                entries[i] = new PauseMenuEntry { ItemId = ids[i], IsEnabled = true };
            }
        }

        var old = list->First;
        var oldSize = (nint)list->End - (nint)old;
        list->First = entries;
        list->Last = entries + ids.Length;
        list->End = list->Last;
        if (old != null)
        {
            _gameFree((nint)old, oldSize);
        }
    }

    private bool SetPauseRows(byte rows)
    {
        if (rows == _patchedPauseRows)
        {
            return true;
        }

        if (!WriteCode(_pauseRowCount, [rows]))
        {
            return false;
        }

        _patchedPauseRows = rows;
        return true;
    }

    /// <summary>The player has picked an option with a bind: runs that, then lets the menu go on.</summary>
    private void UpdatePauseBind()
    {
        var picked = _pauseMenuState->Picked;
        if (_shownPauseMenu is not { } shown || picked < 0 || picked > shown.Options.Length)
        {
            ReleasePauseMenu(PauseCommand.Reopen);
            return;
        }

        if (_session is not { } session || session.Current != shown.Step || session.ExitRequested)
        {
            // The mode ended in the meantime.
            shown.Bind = null;
            shown.Step.Ended = MatchEnding.MainMenu;
            ReleasePauseMenu(PauseCommand.End);
            return;
        }

        if (shown.Bind is null)
        {
            var option = shown.Options[picked - 1];
            Logger.Info($"Custom mode '{session.Id}': '{option}' was picked on the pause menu.");
            shown.Match = new PausedBattle();
            shown.Bind = session.Owner.RunPauseMenuBind(option, shown.Match);
        }

        if (!shown.Bind.IsCompleted)
        {
            return;
        }

        shown.Bind = null;
        switch (shown.Match!.Action)
        {
            case null:
                ReleasePauseMenu(PauseCommand.Reopen);
                break;

            case PauseAction.Resume:
                ReleasePauseMenu(PauseCommand.Resume);
                break;

            case PauseAction.Restart:
                _pauseMenuState->Rules = _battleRules(GameContext.Instance());
                if (_pauseMenuState->Rules == 0)
                {
                    session.Log.Warning("The match could not be restarted.");
                    ReleasePauseMenu(PauseCommand.Reopen);
                    break;
                }

                session.PlayerWon = null;
                ReleasePauseMenu(PauseCommand.Restart);
                break;

            case var action:
                // This counts, not the choice that the native action reports to the game.
                shown.Step.Ended = action == PauseAction.End ? MatchEnding.End : MatchEnding.MainMenu;
                ReleasePauseMenu(PauseCommand.End);
                break;
        }
    }

    private void ReleasePauseMenu(PauseCommand command)
    {
        _pauseMenuState->Command = command;
        Volatile.Write(ref _pauseMenuState->Picked, 0);
    }

    /// <summary>After a battle, whose menu object is gone.</summary>
    private void ResetPauseMenu()
    {
        _shownPauseMenu = null;
        SetPauseRows(PauseRows);
        if (_pauseMenuState->Picked != 0)
        {
            ReleasePauseMenu(PauseCommand.Resume);
        }
    }

    /// <summary>Writes the native action of the options with a bind.</summary>
    private void BuildPauseMenu(MainMenuHooks text, SigScanner scanner, GameAddresses addresses)
    {
        if (_battleRules == null || _gameFree == null || !scanner.TryScan(FiberWait, out var wait)
            || !scanner.TryScan(SetAfterBattleChoice, out var setChoice) || !scanner.TryScan(PauseRestart, out var restart)
            || !scanner.TryScan(PauseItemTable, out var items) || !scanner.TryScan(PauseRowLoop, out var rowLoop)
            || !addresses.TryGet(GameAddress.GameAlloc, out var alloc)
            || !IsCall(restart + RestartGetReplay) || !IsCall(restart + RestartResetReplay)
            || !IsCall(restart + RestartGetSound) || !IsCall(restart + RestartPrepare)
            || !IsCall(restart + RestartReset) || !IsCall(restart + RestartRun))
        {
            Logger.Warning($"No pause menu functions on this game version: {nameof(BattleSetup.PauseMenu)} has no effect.");
            return;
        }

        const int share = 0x100;
        const int skip = 0x104;
        const int action = 0x105;
        ReadOnlySpan<byte> code =
        [
            // Share, for copying a std::function: the copy uses the same object. Skip: does nothing.
            // Action: bool (implementation, fiber*, menu*, creator)
            0x48, 0x8B, 0xC1,                                             // 100 Share: mov rax, rcx
            0xC3,                                                         // 103 ret
            0xC3,                                                         // 104 Skip: ret
            0x53,                                                         // 105 Action: push rbx
            0x56,                                                         // 106 push rsi
            0x48, 0x83, 0xEC, 0x28,                                       // 107 sub rsp, 28h
            0x48, 0x8B, 0x32,                                             // 10B mov rsi, [rdx]
            0x49, 0x8B, 0x18,                                             // 10E mov rbx, [r8]
            0x8B, 0x83, 0x9C, 0x00, 0x00, 0x00,                           // 111 mov eax, dword [rbx + 9Ch]
            0xFF, 0xC0,                                                   // 117 inc eax
            0x89, 0x05, 0x39, 0xFF, 0xFF, 0xFF,                           // 119 mov dword [Picked], eax
            0x48, 0x8B, 0xCE,                                             // 11F wait: mov rcx, rsi
            0xBA, 0x01, 0x00, 0x00, 0x00,                                 // 122 mov edx, 1
            0xFF, 0x15, 0xD3, 0xFE, 0xFF, 0xFF,                           // 127 call [Wait]
            0x83, 0x3D, 0x24, 0xFF, 0xFF, 0xFF, 0x00,                     // 12D cmp dword [Picked], 0
            0x75, 0xE9,                                                   // 134 jne wait
            0x8B, 0x05, 0x20, 0xFF, 0xFF, 0xFF,                           // 136 mov eax, dword [Command]
            0x83, 0xF8, 0x01,                                             // 13C cmp eax, 1
            0x0F, 0x86, 0xEE, 0x00, 0x00, 0x00,                           // 13F jbe return
            0xFF, 0x15, 0xCD, 0xFE, 0xFF, 0xFF,                           // 145 call [GetReplay]
            0x48, 0x85, 0xC0,                                             // 14B test rax, rax
            0x74, 0x09,                                                   // 14E je fade
            0x48, 0x8B, 0xC8,                                             // 150 mov rcx, rax
            0xFF, 0x15, 0xC7, 0xFE, 0xFF, 0xFF,                           // 153 call [ResetReplay]
            0x48, 0x8B, 0x05, 0xB0, 0xFE, 0xFF, 0xFF,                     // 159 fade: mov rax, [Fade]
            0x48, 0x8B, 0x08,                                             // 160 mov rcx, [rax]
            0xBA, 0x01, 0x00, 0x00, 0x00,                                 // 163 mov edx, 1
            0x48, 0x8B, 0x01,                                             // 168 mov rax, [rcx]
            0xFF, 0x50, 0x28,                                             // 16B call [rax + 28h]
            0x83, 0x3D, 0xE7, 0xFE, 0xFF, 0xFF, 0x02,                     // 16E cmp dword [Command], 2
            0x75, 0x23,                                                   // 175 jne restart
            0x48, 0x8B, 0xCE,                                             // 177 mov rcx, rsi
            0xBA, 0x02, 0x00, 0x00, 0x00,                                 // 17A mov edx, 2
            0xFF, 0x15, 0x7B, 0xFE, 0xFF, 0xFF,                           // 17F call [Wait]
            0xB9, 0x06, 0x00, 0x00, 0x00,                                 // 185 mov ecx, 6
            0xFF, 0x15, 0x78, 0xFE, 0xFF, 0xFF,                           // 18A call [SetChoice]
            0xB8, 0x01, 0x00, 0x00, 0x00,                                 // 190 mov eax, 1
            0xE9, 0x99, 0x00, 0x00, 0x00,                                 // 195 jmp return
            0x48, 0x8B, 0xCB,                                             // 19A restart: mov rcx, rbx
            0x48, 0x8B, 0x01,                                             // 19D mov rax, [rcx]
            0xFF, 0x90, 0xA0, 0x00, 0x00, 0x00,                           // 1A0 call [rax + A0h]
            0x80, 0xBB, 0xAB, 0x00, 0x00, 0x00, 0x00,                     // 1A6 cmp byte [rbx + ABh], 0
            0x74, 0x44,                                                   // 1AD je rules
            0xC6, 0x83, 0xAB, 0x00, 0x00, 0x00, 0x00,                     // 1AF mov byte [rbx + ABh], 0
            0x48, 0x8B, 0xCB,                                             // 1B6 mov rcx, rbx
            0x48, 0x8B, 0xD6,                                             // 1B9 mov rdx, rsi
            0x48, 0x8B, 0x01,                                             // 1BC mov rax, [rcx]
            0xFF, 0x90, 0xC0, 0x00, 0x00, 0x00,                           // 1BF call [rax + C0h]
            0x48, 0x8B, 0x05, 0x5C, 0xFE, 0xFF, 0xFF,                     // 1C5 mov rax, [Sound]
            0x48, 0x8B, 0x08,                                             // 1CC mov rcx, [rax]
            0x48, 0x85, 0xC9,                                             // 1CF test rcx, rcx
            0x74, 0x1F,                                                   // 1D2 je rules
            0xFF, 0x15, 0x56, 0xFE, 0xFF, 0xFF,                           // 1D4 call [GetSound]
            0x48, 0x85, 0xC0,                                             // 1DA test rax, rax
            0x74, 0x14,                                                   // 1DD je rules
            0x48, 0x8B, 0xC8,                                             // 1DF mov rcx, rax
            0xBA, 0x86, 0x01, 0x00, 0x00,                                 // 1E2 mov edx, 186h
            0x41, 0xB8, 0xFF, 0xFF, 0xFF, 0xFF,                           // 1E7 mov r8d, -1
            0x48, 0x8B, 0x01,                                             // 1ED mov rax, [rcx]
            0xFF, 0x50, 0x28,                                             // 1F0 call [rax + 28h]
            0x48, 0x8B, 0x0D, 0x56, 0xFE, 0xFF, 0xFF,                     // 1F3 rules: mov rcx, [Rules]
            0x33, 0xD2,                                                   // 1FA xor edx, edx
            0xFF, 0x15, 0x36, 0xFE, 0xFF, 0xFF,                           // 1FC call [Prepare]
            0x48, 0x8B, 0x0D, 0x47, 0xFE, 0xFF, 0xFF,                     // 202 mov rcx, [Rules]
            0x48, 0x8B, 0xD6,                                             // 209 mov rdx, rsi
            0xFF, 0x15, 0x2E, 0xFE, 0xFF, 0xFF,                           // 20C call [Reset]
            0x48, 0x8B, 0x0D, 0x37, 0xFE, 0xFF, 0xFF,                     // 212 mov rcx, [Rules]
            0x48, 0x8B, 0xD6,                                             // 219 mov rdx, rsi
            0x41, 0xB8, 0x01, 0x00, 0x00, 0x00,                           // 21C mov r8d, 1
            0x41, 0xB9, 0x01, 0x00, 0x00, 0x00,                           // 222 mov r9d, 1
            0xFF, 0x15, 0x1A, 0xFE, 0xFF, 0xFF,                           // 228 call [Restart]
            0xB8, 0x01, 0x00, 0x00, 0x00,                                 // 22E mov eax, 1
            0x48, 0x83, 0xC4, 0x28,                                       // 233 return: add rsp, 28h
            0x5E,                                                         // 237 pop rsi
            0x5B,                                                         // 238 pop rbx
            0xC3,                                                         // 239 ret
        ];

        // The game cancels a fiber by throwing a C++ exception out of the wait, which has to pass through the action.
        ReadOnlySpan<byte> unwind =
        [
            0x01, 0x06, 0x03, 0x00, // version 1, 6 bytes of prolog, 3 codes
            0x06, 0x42,             // sub rsp, 28h
            0x02, 0x60,             // push rsi
            0x01, 0x30,             // push rbx
            0x00, 0x00,
        ];

        var memory = AllocateNear(rowLoop, PauseMenuCode + code.Length);
        if (memory == 0)
        {
            Logger.Warning($"Could not allocate the pause menu action: {nameof(BattleSetup.PauseMenu)} has no effect.");
            return;
        }

        code.CopyTo(new Span<byte>((void*)(memory + PauseMenuCode), code.Length));
        var state = (PauseMenuState*)memory;
        state->Wait = wait;
        state->SetChoice = setChoice;
        state->Fade = scanner.ResolveRelative(restart, 3, 7);
        state->GetReplay = scanner.ResolveRelative(restart + RestartGetReplay, 1, 5);
        state->ResetReplay = scanner.ResolveRelative(restart + RestartResetReplay, 1, 5);
        state->Sound = scanner.ResolveRelative(restart + RestartSound, 3, 7);
        state->GetSound = scanner.ResolveRelative(restart + RestartGetSound, 1, 5);
        state->Prepare = scanner.ResolveRelative(restart + RestartPrepare, 1, 5);
        state->Reset = scanner.ResolveRelative(restart + RestartReset, 1, 5);
        state->Restart = scanner.ResolveRelative(restart + RestartRun, 1, 5);

        ReadOnlySpan<int> vtable = [share, share, skip, skip, skip, share];
        for (var i = 0; i < vtable.Length; i++)
        {
            state->DecidedVtable[i] = memory + vtable[i];
            state->ActionVtable[i] = memory + vtable[i];
        }

        state->ActionVtable[2] = memory + action;
        state->Action = (nint)state->ActionVtable;
        state->Decided = (nint)state->DecidedVtable;

        unwind.CopyTo(new Span<byte>(state->UnwindInfo, unwind.Length));
        state->FunctionTable[0] = action;
        state->FunctionTable[1] = (uint)(PauseMenuCode + code.Length);
        state->FunctionTable[2] = PauseMenuUnwindInfo;
        if (!RtlAddFunctionTable((nint)state->FunctionTable, 1, (ulong)memory))
        {
            Logger.Warning($"Could not register the pause menu action: {nameof(BattleSetup.PauseMenu)} has no effect.");
            return;
        }

        text.AddTextSource(PauseTextIdPrefix, id => _pauseTexts is { } current && id >= current.FirstId
            && id - current.FirstId < current.Texts.Length ? current.Texts[id - current.FirstId].Resolve() : null);
        _gameAlloc = (delegate* unmanaged<nuint, nint>)alloc;
        _pauseItems = (PauseMenuItemNode**)scanner.ResolveRelative(items, 3, 7);
        _pauseRowCount = rowLoop + PauseRowCountOffset;
        _pauseMenuState = state;

        static bool IsCall(nint address) => *(byte*)address == 0xE8;
    }
}

/// <summary>What the bind of a pause menu option did with the match.</summary>
internal enum PauseAction
{
    Resume,
    Restart,
    End,
    MainMenu,
}

/// <inheritdoc/>
internal sealed class PausedBattle : PausedMatch
{
    // A PauseAction, or -1. The plugin may set it from any thread.
    private int _action = -1;

    /// <summary>The first call; null when there was none.</summary>
    public PauseAction? Action => Volatile.Read(ref _action) is >= 0 and var action ? (PauseAction)action : null;

    public override void Resume() => Decide(PauseAction.Resume);

    public override void Restart() => Decide(PauseAction.Restart);

    public override void End() => Decide(PauseAction.End);

    public override void MainMenu() => Decide(PauseAction.MainMenu);

    private void Decide(PauseAction action) => Interlocked.CompareExchange(ref _action, (int)action, -1);
}
