using System.Runtime.InteropServices;
using System.Text;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// The game's own menu at the end of a match, with the options a plugin left in it (<see cref="FinishedMatch.EndMenu"/>).
/// <para>
/// The game still opens, draws and runs the menu: the match end function calls Versus's menu function (+5C68FC0). The menu
/// object (singleton at +9BE3150) asks a list provider for its option IDs, turns each into a text ID, and after a decide press
/// handles the ID in its own fiber (+5FA5980). Those three calls go to small native functions (<see cref="BuildEndMenu"/>)
/// that act like the game's while no edited menu is up.
/// </para>
/// <para>
/// An option the plugin handles is held at the third call: the function waits in the fiber, with the menu on screen, until the
/// scene update has run the bind (<see cref="UpdateEndMenu"/>). Then the menu either takes input again, as the game does when
/// the player backs out of Quick Select, or it closes with an ID that Versus's menu function knows.
/// </para>
/// </summary>
internal sealed unsafe partial class GameFlowHooks
{
    private const string EndMenuTextIdPrefix = "HEMI_END_"; // with the number at most 15 characters, see EndMenuState.Labels
    private const int EndMenuTextIds = 1_000_000;

    /// <summary>First ID handed to a plugin's own options. The game's are below 0x100.</summary>
    private const int FirstOwnOptionId = 0x4000;

    /// <summary>Room in <see cref="EndMenuState"/>, whose layout the native code is written for, so that has to change with
    /// this number.</summary>
    private const int EndMenuCapacity = EndMenu.MaxOptions;

    private const int EndMenuTypeVersusCpu = 0xE;
    private const int ReopenEndMenu = -1;

    // Updates between a bind and the menu taking input again, so the press that closed a modal doesn't reach it.
    private const int EndMenuReopenDelay = 3;

    // In +5FA4310, the call of +5DF45B0, which returns the provider of the option IDs for a menu type. The vector they are in
    // is freed further on.
    private const string EndMenuListCall =
        "48 8D 8C 24 A0 00 00 00 E8 ?? ?? ?? ?? 90 48 8B 08 48 8B 01 48 8D 54 24 50 FF 50 08 48 8B D8 45 33 E4 4C 3B F0";
    private const int ListCallOffset = 8;
    private const int ListCallToFree = 0x5B; // +E3F4B0: pointer, size

    // In +5FAA6E0, the call of +5FB45D0: the text ID of an option ID.
    private const string EndMenuTextCall =
        "8B D3 48 8D 4D A7 E8 ?? ?? ?? ?? 90 48 83 78 18 10 72 03 48 8B 00 48 8B D0 48 8D 4C 24 30 E8";
    private const int TextCallOffset = 6;

    // In +5FA5980, the call of +5FAF4C0, which handles the picked option. False keeps the menu open.
    private const string EndMenuPickCall =
        "48 8B D6 48 8B CB E8 ?? ?? ?? ?? 84 C0 0F 85 ?? ?? ?? ?? 48 8B CB E8 ?? ?? ?? ?? 84 C0 75 1B 8B 4B 28 83 E9 0B";
    private const int PickCallOffset = 6;

    private const int EndMenuCode = 0x520;

    /// <summary>What the native functions read and write; they come right after it.</summary>
    [StructLayout(LayoutKind.Explicit, Size = EndMenuCode)]
    private struct EndMenuState
    {
        // The game's functions.
        [FieldOffset(0x00)] public nint Pick;
        [FieldOffset(0x08)] public nint GetText;
        [FieldOffset(0x10)] public nint GetList;
        [FieldOffset(0x18)] public nint Wait;
        [FieldOffset(0x20)] public nint Alloc;

        // A list provider: an object that is only a pointer to its vtable, and that vtable.
        [FieldOffset(0x28)] public nint Provider;
        [FieldOffset(0x30)] public nint ProviderDestroy;
        [FieldOffset(0x38)] public nint ProviderGetIds;

        /// <summary>1 while the menu has the options below.</summary>
        [FieldOffset(0x40)] public int IsActive;

        [FieldOffset(0x44)] public int Count;

        /// <summary>The index of the picked option plus 1, when the plugin handles it. The menu waits until this is 0
        /// again.</summary>
        [FieldOffset(0x48)] public int Picked;

        /// <summary>The ID the menu closes with, or <see cref="ReopenEndMenu"/>. Set it before <see cref="Picked"/>.</summary>
        [FieldOffset(0x4C)] public int ReleaseId;

        /// <summary>For each option: 1 when the plugin handles it.</summary>
        [FieldOffset(0x50)] public fixed byte IsHandled[EndMenuCapacity];

        [FieldOffset(0x70)] public fixed int Ids[EndMenuCapacity];

        /// <summary>The text IDs of the plugin's own options: each a std::string that is short enough to hold its characters
        /// itself, so a plain copy of it is one too.</summary>
        [FieldOffset(0xF0)] public fixed byte Labels[EndMenuCapacity * 0x20];

        [FieldOffset(0x4F0)] public fixed uint FunctionTable[2 * 3];
        [FieldOffset(EndMenuUnwindInfo)] public fixed byte UnwindInfo[0x18];
    }

    private const int EndMenuUnwindInfo = 0x508;

    /// <summary>An edited menu that is open.</summary>
    private sealed class OpenEndMenu(ModeStep.Battle step, DecidedMatch match, EndMenuOption[] options)
    {
        public ModeStep.Battle Step { get; } = step;

        public DecidedMatch Match { get; } = match;

        public EndMenuOption[] Options { get; } = options;

        /// <summary>The running bind; its result is false when it failed.</summary>
        public Task<bool>? Bind { get; set; }

        public int ReopenDelay { get; set; }
    }

    private EndMenuState* _endMenuState;
    private delegate* unmanaged<nint, nint, void> _endMenuFree;
    private OpenEndMenu? _endMenu;
    private int _nextEndMenuTextId;
    private volatile OptionTexts? _endMenuTexts;

    /// <summary>What the game would show, for the plugin to edit.</summary>
    private EndMenu CreateEndMenu(ModeStep.Battle step, bool playerWon)
    {
        if (step.Setup.Menus == BattleMenus.Arcade)
        {
            // After a loss Arcade uses another kind of menu, which also has Change difficulty.
            return playerWon
                ? [EndMenuItem.NextOpponent]
                : [EndMenuItem.Rematch, EndMenuItem.CharacterSelect, EndMenuItem.MainMenu];
        }

        EndMenu menu = [];
        foreach (var id in ReadVersusEndMenu())
        {
            if (Enum.IsDefined((EndMenuItem)id))
            {
                menu.Add((EndMenuItem)id);
            }
        }

        return menu;
    }

    /// <summary>The option IDs of Versus's menu, from the game: they depend on a Tournament Mode setting.</summary>
    private int[] ReadVersusEndMenu()
    {
        if (_endMenuState == null)
        {
            return [0, 2, 3, 4, 5];
        }

        nint provider = 0;
        ((delegate* unmanaged<nint*, int, nint*>)_endMenuState->GetList)(&provider, EndMenuTypeVersusCpu);
        if (provider == 0)
        {
            return [];
        }

        var vtable = *(nint**)provider;
        var ids = stackalloc nint[3]; // std::vector<int>
        ((delegate* unmanaged<nint, nint*, nint*>)vtable[1])(provider, ids);
        var result = new ReadOnlySpan<int>((void*)ids[0], (int)((ids[1] - ids[0]) / sizeof(int))).ToArray();
        if (ids[0] != 0)
        {
            _endMenuFree(ids[0], ids[2] - ids[0]);
        }

        ((delegate* unmanaged<nint, int, nint>)vtable[0])(provider, 1);
        return result;
    }

    /// <summary>Whether the plugin left the menu as the game made it.</summary>
    private static bool IsSameEndMenu(EndMenu menu, EndMenu original)
    {
        if (menu.Count != original.Count)
        {
            return false;
        }

        for (var i = 0; i < menu.Count; i++)
        {
            if (menu[i].Item is null || menu[i].Item != original[i].Item || menu[i].OnSelected is not null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Right before the match end function calls the after-battle menu: gives it the plugin's options. False when the
    /// game's menu should run as it is.</summary>
    private bool OpenEditedEndMenu(ModeSession session, ModeStep.Battle step, DecidedMatch match)
    {
        if (match.EndMenu.Count == 0 || IsSameEndMenu(match.EndMenu, match.OriginalEndMenu))
        {
            return false;
        }

        if (_endMenuState == null)
        {
            session.Log.Warning($"{nameof(FinishedMatch.EndMenu)} cannot be changed on this game version; the match shows the original menu.");
            return false;
        }

        if (match.EndMenu.Count > EndMenu.MaxOptions)
        {
            session.Log.Warning($"The end menu has {match.EndMenu.Count} options; only the first {EndMenu.MaxOptions} are shown.");
        }

        EndMenuOption[] options = [.. match.EndMenu.Take(EndMenu.MaxOptions)];
        if (_nextEndMenuTextId + options.Length > EndMenuTextIds)
        {
            _nextEndMenuTextId = 0;
        }

        _endMenuTexts = new OptionTexts(_nextEndMenuTextId, [.. options.Select(static o => o.Text ?? "")]);
        for (var i = 0; i < options.Length; i++)
        {
            var textId = Encoding.ASCII.GetBytes($"{EndMenuTextIdPrefix}{_nextEndMenuTextId++}");
            var label = _endMenuState->Labels + (i * 0x20);
            new Span<byte>(label, 0x20).Clear();
            textId.CopyTo(new Span<byte>(label, 0xF));
            *(long*)(label + 0x10) = textId.Length;
            *(long*)(label + 0x18) = 0xF; // the capacity, which is what marks it as short

            // The game ignores which option of Arcade's win window is picked, so it has no action for Next opponent.
            var isGames = options[i] is { OnSelected: null, Item: not EndMenuItem.NextOpponent };
            _endMenuState->Ids[i] = options[i].Item is { } item ? (int)item : FirstOwnOptionId + i;
            _endMenuState->IsHandled[i] = isGames ? (byte)0 : (byte)1;
        }

        _endMenuState->Count = options.Length;
        _endMenuState->Picked = 0;
        _endMenuState->IsActive = 1;
        _endMenu = new OpenEndMenu(step, match, options);

        // Of the game's own actions, only the rematches report no choice.
        step.IsRematching = true;
        return true;
    }

    /// <summary>When the player has picked an option that the plugin handles: runs the bind, then lets the menu go
    /// on.</summary>
    private void UpdateEndMenu()
    {
        if (_endMenu is not { } menu)
        {
            return;
        }

        UpdateEndMenuLayout(menu);

        var picked = Volatile.Read(ref _endMenuState->Picked);
        if (picked <= 0 || picked > menu.Options.Length)
        {
            return;
        }

        if (_session is not { } session || session.Current != menu.Step || session.ExitRequested)
        {
            // The mode ended in the meantime.
            menu.Step.Ended = MatchEnding.MainMenu;
            ReleaseEndMenu((int)EndMenuItem.MainMenu);
            return;
        }

        if (menu.ReopenDelay > 0)
        {
            if (--menu.ReopenDelay == 0)
            {
                ReleaseEndMenu(ReopenEndMenu);
            }

            return;
        }

        if (menu.Bind is null)
        {
            var option = menu.Options[picked - 1];
            Logger.Info($"Custom mode '{session.Id}': '{option}' was picked on the end menu.");
            if (option.OnSelected is null)
            {
                menu.Match.End();
            }

            menu.Bind = session.Owner.RunEndMenuBind(option);
        }

        if (!menu.Bind.IsCompleted)
        {
            return;
        }

        var succeeded = menu.Bind is { IsCompletedSuccessfully: true, Result: true };
        menu.Bind = null;
        var ending = menu.Match.Ending;
        if (ending is null && !succeeded && menu.Options.All(static o => o.OnSelected is not null))
        {
            // None of the game's own ways out are left, so the player could be stuck here.
            ending = MatchEnding.MainMenu;
        }

        switch (ending)
        {
            case null:
                menu.ReopenDelay = EndMenuReopenDelay;
                break;

            case MatchEnding.Rematch:
                session.PlayerWon = null;
                ReleaseEndMenu((int)EndMenuItem.Rematch);
                break;

            default:
                // This counts, not the choice that Versus's menu function reports for the ID.
                menu.Step.Ended = ending;
                ReleaseEndMenu((int)EndMenuItem.MainMenu);
                break;
        }
    }

    private void ReleaseEndMenu(int id)
    {
        _endMenuState->ReleaseId = id;
        Volatile.Write(ref _endMenuState->Picked, 0);
    }

    /// <summary>From now on the game's menus are its own again.</summary>
    private void CloseEndMenu()
    {
        if (_endMenu is null)
        {
            return;
        }

        _endMenu = null;
        ResetEndMenuLayout();
        _endMenuState->IsActive = 0;
        ReleaseEndMenu((int)EndMenuItem.MainMenu);
    }

    /// <summary>Writes the native functions and points the game's calls at them.</summary>
    private void BuildEndMenu(MainMenuHooks text, SigScanner scanner, GameAddresses addresses)
    {
        if (!scanner.TryScan(EndMenuListCall, out var listCall) || !scanner.TryScan(EndMenuTextCall, out var textCall)
            || !scanner.TryScan(EndMenuPickCall, out var pickCall) || !scanner.TryScan(FiberWait, out var wait)
            || !addresses.TryGet(GameAddress.GameAlloc, out var alloc)
            || *(byte*)(listCall + ListCallOffset + ListCallToFree) != 0xE8)
        {
            Logger.Warning($"No end menu functions on this game version: {nameof(FinishedMatch.EndMenu)} cannot be changed.");
            return;
        }

        listCall += ListCallOffset;
        textCall += TextCallOffset;
        pickCall += PickCallOffset;

        const int getList = 0x520;
        const int providerDestroy = 0x53D;
        const int providerGetIds = 0x53E;
        const int getText = 0x587;
        const int pick = 0x5BA;
        const int pickHandled = 0x5DE;
        ReadOnlySpan<byte> code =
        [
            // GetList: Provider** (Provider** out, int type)
            0x83, 0x3D, 0x19, 0xFB, 0xFF, 0xFF, 0x00,                     // 520 cmp dword [IsActive], 0
            0x75, 0x06,                                                   // 527 jne ours
            0xFF, 0x25, 0xE1, 0xFA, 0xFF, 0xFF,                           // 529 jmp [GetList]
            0x48, 0x8D, 0x05, 0xF2, 0xFA, 0xFF, 0xFF,                     // 52F ours: lea rax, [Provider]
            0x48, 0x89, 0x01,                                             // 536 mov [rcx], rax
            0x48, 0x8B, 0xC1,                                             // 539 mov rax, rcx
            0xC3,                                                         // 53C ret

            // Destroy: void (provider, int)
            0xC3,                                                         // 53D ret (the provider's destructor)

            // GetIds: std::vector<int>* (provider, std::vector<int>* out)
            0x53,                                                         // 53E push rbx
            0x48, 0x83, 0xEC, 0x20,                                       // 53F sub rsp, 20h
            0x48, 0x8B, 0xDA,                                             // 543 mov rbx, rdx
            0x8B, 0x0D, 0xF8, 0xFA, 0xFF, 0xFF,                           // 546 mov ecx, dword [Count]
            0xC1, 0xE1, 0x02,                                             // 54C shl ecx, 2
            0xFF, 0x15, 0xCB, 0xFA, 0xFF, 0xFF,                           // 54F call [Alloc]
            0x48, 0x89, 0x03,                                             // 555 mov [rbx], rax
            0x33, 0xC9,                                                   // 558 xor ecx, ecx
            0x4C, 0x8D, 0x05, 0x0F, 0xFB, 0xFF, 0xFF,                     // 55A lea r8, [Ids]
            0x41, 0x8B, 0x14, 0x88,                                       // 561 copy: mov edx, dword [r8 + rcx*4]
            0x89, 0x14, 0x88,                                             // 565 mov dword [rax + rcx*4], edx
            0xFF, 0xC1,                                                   // 568 inc ecx
            0x3B, 0x0D, 0xD4, 0xFA, 0xFF, 0xFF,                           // 56A cmp ecx, dword [Count]
            0x72, 0xEF,                                                   // 570 jb copy
            0x48, 0x8D, 0x04, 0x88,                                       // 572 lea rax, [rax + rcx*4]
            0x48, 0x89, 0x43, 0x08,                                       // 576 mov [rbx + 8], rax
            0x48, 0x89, 0x43, 0x10,                                       // 57A mov [rbx + 10h], rax
            0x48, 0x8B, 0xC3,                                             // 57E mov rax, rbx
            0x48, 0x83, 0xC4, 0x20,                                       // 581 add rsp, 20h
            0x5B,                                                         // 585 pop rbx
            0xC3,                                                         // 586 ret

            // GetText: std::string* (std::string* out, int id)
            0x81, 0xFA, 0x00, 0x40, 0x00, 0x00,                           // 587 cmp edx, 4000h
            0x73, 0x06,                                                   // 58D jae ours
            0xFF, 0x25, 0x73, 0xFA, 0xFF, 0xFF,                           // 58F jmp [GetText]
            0x81, 0xEA, 0x00, 0x40, 0x00, 0x00,                           // 595 ours: sub edx, 4000h
            0xC1, 0xE2, 0x05,                                             // 59B shl edx, 5
            0x48, 0x8D, 0x05, 0x4B, 0xFB, 0xFF, 0xFF,                     // 59E lea rax, [Labels]
            0x48, 0x03, 0xC2,                                             // 5A5 add rax, rdx
            0x0F, 0x10, 0x00,                                             // 5A8 movups xmm0, [rax]
            0x0F, 0x10, 0x48, 0x10,                                       // 5AB movups xmm1, [rax + 10h]
            0x0F, 0x11, 0x01,                                             // 5AF movups [rcx], xmm0
            0x0F, 0x11, 0x49, 0x10,                                       // 5B2 movups [rcx + 10h], xmm1
            0x48, 0x8B, 0xC1,                                             // 5B6 mov rax, rcx
            0xC3,                                                         // 5B9 ret

            // Pick: bool (menu, fiber)
            0x83, 0x3D, 0x7F, 0xFA, 0xFF, 0xFF, 0x00,                     // 5BA cmp dword [IsActive], 0
            0x74, 0x15,                                                   // 5C1 je pass
            0x48, 0x63, 0x81, 0x98, 0x00, 0x00, 0x00,                     // 5C3 movsxd rax, dword [rcx + 98h]
            0x4C, 0x8D, 0x05, 0x7F, 0xFA, 0xFF, 0xFF,                     // 5CA lea r8, [IsHandled]
            0x41, 0x80, 0x3C, 0x00, 0x00,                                 // 5D1 cmp byte [r8 + rax], 0
            0x75, 0x06,                                                   // 5D6 jne handle
            0xFF, 0x25, 0x22, 0xFA, 0xFF, 0xFF,                           // 5D8 pass: jmp [Pick]
            0x53,                                                         // 5DE handle: push rbx
            0x56,                                                         // 5DF push rsi
            0x48, 0x83, 0xEC, 0x28,                                       // 5E0 sub rsp, 28h
            0x48, 0x8B, 0xD9,                                             // 5E4 mov rbx, rcx
            0x48, 0x8B, 0xF2,                                             // 5E7 mov rsi, rdx
            0xFF, 0xC0,                                                   // 5EA inc eax
            0x89, 0x05, 0x56, 0xFA, 0xFF, 0xFF,                           // 5EC mov dword [Picked], eax
            0x48, 0x8B, 0xCE,                                             // 5F2 wait: mov rcx, rsi
            0xBA, 0x01, 0x00, 0x00, 0x00,                                 // 5F5 mov edx, 1
            0xFF, 0x15, 0x18, 0xFA, 0xFF, 0xFF,                           // 5FA call [Wait]
            0x83, 0x3D, 0x41, 0xFA, 0xFF, 0xFF, 0x00,                     // 600 cmp dword [Picked], 0
            0x75, 0xE9,                                                   // 607 jne wait
            0x8B, 0x05, 0x3D, 0xFA, 0xFF, 0xFF,                           // 609 mov eax, dword [ReleaseId]
            0x85, 0xC0,                                                   // 60F test eax, eax
            0x78, 0x23,                                                   // 611 js reopen
            0x48, 0x63, 0x8B, 0x98, 0x00, 0x00, 0x00,                     // 613 movsxd rcx, dword [rbx + 98h]
            0x48, 0x8B, 0x53, 0x30,                                       // 61A mov rdx, [rbx + 30h]
            0x89, 0x04, 0x8A,                                             // 61E mov dword [rdx + rcx*4], eax
            0x48, 0x8B, 0xCE,                                             // 621 mov rcx, rsi
            0xBA, 0x32, 0x00, 0x00, 0x00,                                 // 624 mov edx, 32h
            0xFF, 0x15, 0xE9, 0xF9, 0xFF, 0xFF,                           // 629 call [Wait]
            0xB8, 0x01, 0x00, 0x00, 0x00,                                 // 62F mov eax, 1
            0xEB, 0x09,                                                   // 634 jmp return
            0xC6, 0x83, 0x05, 0x01, 0x00, 0x00, 0x00,                     // 636 reopen: mov byte [rbx + 105h], 0
            0x33, 0xC0,                                                   // 63D xor eax, eax
            0x48, 0x83, 0xC4, 0x28,                                       // 63F return: add rsp, 28h
            0x5E,                                                         // 643 pop rsi
            0x5B,                                                         // 644 pop rbx
            0xC3,                                                         // 645 ret
        ];

        // For the two functions with a stack frame. The game cancels a fiber by throwing a C++ exception out of the wait, which
        // has to pass through the second.
        ReadOnlySpan<byte> unwind =
        [
            0x01, 0x05, 0x02, 0x00, // 508 version 1, 5 bytes of prolog, 2 codes
            0x05, 0x32,             //     sub rsp, 20h
            0x01, 0x30,             //     push rbx
            0x01, 0x06, 0x03, 0x00, // 510 version 1, 6 bytes of prolog, 3 codes
            0x06, 0x42,             //     sub rsp, 28h
            0x02, 0x60,             //     push rsi
            0x01, 0x30,             //     push rbx
            0x00, 0x00,
        ];

        var memory = AllocateNear(textCall, EndMenuCode + code.Length);
        if (memory == 0)
        {
            Logger.Warning($"Could not allocate the end menu functions: {nameof(FinishedMatch.EndMenu)} cannot be changed.");
            return;
        }

        code.CopyTo(new Span<byte>((void*)(memory + EndMenuCode), code.Length));
        var state = (EndMenuState*)memory;
        state->Pick = scanner.ResolveRelative(pickCall, 1, 5);
        state->GetText = scanner.ResolveRelative(textCall, 1, 5);
        state->GetList = scanner.ResolveRelative(listCall, 1, 5);
        state->Wait = wait;
        state->Alloc = alloc;
        state->Provider = (nint)(&state->ProviderDestroy);
        state->ProviderDestroy = memory + providerDestroy;
        state->ProviderGetIds = memory + providerGetIds;
        unwind.CopyTo(new Span<byte>(state->UnwindInfo, unwind.Length));
        state->FunctionTable[0] = providerGetIds;
        state->FunctionTable[1] = getText;
        state->FunctionTable[2] = EndMenuUnwindInfo;
        state->FunctionTable[3] = pickHandled;
        state->FunctionTable[4] = (uint)(EndMenuCode + code.Length);
        state->FunctionTable[5] = EndMenuUnwindInfo + 8;
        if (!RtlAddFunctionTable((nint)state->FunctionTable, 2, (ulong)memory))
        {
            Logger.Warning($"Could not register the end menu functions: {nameof(FinishedMatch.EndMenu)} cannot be changed.");
            return;
        }

        // Each function acts like the game's own until a menu is active, so it does no harm when only some calls were changed.
        _endMenuFree = (delegate* unmanaged<nint, nint, void>)scanner.ResolveRelative(listCall + ListCallToFree, 1, 5);
        if (!PointCall(listCall, memory + getList) || !PointCall(textCall, memory + getText) || !PointCall(pickCall, memory + pick))
        {
            Logger.Warning($"Could not change the end menu's calls: {nameof(FinishedMatch.EndMenu)} cannot be changed.");
            return;
        }

        text.AddTextSource(EndMenuTextIdPrefix, id => _endMenuTexts is { } current && id >= current.FirstId
            && id - current.FirstId < current.Texts.Length ? current.Texts[id - current.FirstId] : null);
        _endMenuState = state;
    }

    /// <summary>Changes where a call instruction with a 32-bit offset goes.</summary>
    private static bool PointCall(nint call, nint target)
    {
        var offset = checked((int)(target - (call + 5)));
        return WriteCode(call + 1, new ReadOnlySpan<byte>(&offset, sizeof(int)));
    }
}
