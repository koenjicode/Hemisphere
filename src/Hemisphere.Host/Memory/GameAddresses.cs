using Hemisphere.Hooking;
using Hemisphere.Host.Hooking;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Unreal.Engine;

namespace Hemisphere.Host.Memory;

/// <summary>Every address Hemisphere or a plugin needs by name, as a signature plus how to turn the match into the address.
/// After a game patch, fix the signatures here.</summary>
internal sealed class GameAddresses
{
    /// <summary>How to find one named address.</summary>
    /// <param name="Name">Name exposed to plugins (see <see cref="GameAddress"/>), or one of <see cref="HostAddress"/>.</param>
    /// <param name="Patterns">Byte patterns, tried in order; the first that matches exactly once and resolves is used.</param>
    /// <param name="Resolve">Turns the match address into the final address; 0 when the bytes around it are not the
    /// expected ones.</param>
    private sealed record Definition(string Name, string[] Patterns, Func<SigScanner, nint, nint> Resolve)
    {
        public Definition(string name, string pattern, Func<SigScanner, nint, nint> resolve) : this(name, [pattern], resolve)
        {
        }
    }

    /// <summary>Addresses PolarisStructs already finds, under the names plugins know them by.</summary>
    private static readonly (string Name, Func<nint> Get)[] FromPolarisStructs =
    [
        (GameAddress.EngineLoopTick, static () => (nint)FEngineLoop.Addresses.Tick.Value),
        (GameAddress.BattleUpdateFrame, static () => (nint)BattleModule.Addresses.UpdateFrame.Value),
    ];

    private static readonly Definition[] Definitions =
    [
        // Main menu (MainMenuHooks). Function prologues unless noted.
        // MainMenu_BuildMenuTree at +5EEB760: the hardcoded menu tree, refilled each time the main menu opens.
        new(GameAddress.MainMenuBuildMenuTree,
            "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D AC 24 10 DD FF FF",
            static (_, match) => match),

        // MainMenu_RunItemAction at +5EF2390: `*running = 1; impl = item->action._Impl (+0x60); ...`
        new(GameAddress.MainMenuRunItemAction,
            "40 53 48 83 EC 20 48 8B C1 41 C6 00 01 48 8B 4A 60",
            static (_, match) => match),

        // MainMenu_RunOnlineAction at +5EEDDE0: `if (!g_networkManager || ...) return false; ...`
        new(GameAddress.MainMenuRunOnlineAction,
            "40 53 56 48 83 EC 28 48 83 3D ?? ?? ?? ?? 00 48 8B F2",
            static (_, match) => match),

        // MainMenu_UpdateDescription at +5EF5B30: picks the text by the controller's focus (+0x8C).
        new(GameAddress.MainMenuUpdateDescription,
            "48 89 5C 24 10 48 89 74 24 18 55 57 41 56 48 8D 6C 24 B9 48 81 EC A0 00 00 00 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 45 37 48 8B F9 33 DB 89 5D CF",
            static (_, match) => match),

        // MainMenu_NotifyDecide at +5F110E0: controller vtable slot 0x14; switch on the focus (+0x8C) to the widget's decide
        // events.
        new(GameAddress.MainMenuNotifyDecide,
            "48 89 5C 24 10 56 48 83 EC 20 48 8B F1 48 81 C1 F8 01 00 00 E8 ?? ?? ?? ?? 84 C0 0F 84 ?? ?? ?? ?? 8B 96 8C 00 00 00 85 D2 74 ?? 83 EA 01 74 ?? 83 EA 01 74 ?? 83 FA 01",
            static (_, match) => match),

        // MainMenu_ApplyOnlineLock at +5EF64E0: called at menu init after BuildMenuTree, and by the unlock at +5EF41D0.
        new(GameAddress.MainMenuApplyOnlineLock,
            "48 89 74 24 10 57 48 83 EC 20 48 8B F9 33 F6 48 8B 0D ?? ?? ?? ?? 48 85 C9 0F 84",
            static (_, match) => match),

        // The main menu's saved place at +9BE1C28 (3.03), read in MainMenu_Init (+5EF2120) after BuildMenuTree:
        // `OpenTab(controller, savedTab); ...; if (!OpenRequestedItem(controller, 0)) { restore focus and cursors }`
        new(GameAddress.MainMenuSavedPosition,
            "E8 ?? ?? ?? ?? 8B 15 ?? ?? ?? ?? 48 8B CF E8 ?? ?? ?? ?? 48 8B CF E8 ?? ?? ?? ?? 33 D2 48 8B CF E8 ?? ?? ?? ?? 84 C0",
            static (s, match) => s.ResolveRelative(match + 5, 2, 6)),

        // g_onlineStatus at +9BDDA98, through MainMenu_ApplyOnlineLock's `(*g_onlineStatus & 0x154F) == 0x154F`.
        new(GameAddress.OnlineStatus,
            "48 8B 05 ?? ?? ?? ?? 8B 08 81 E1 4F 15 00 00 81 F9 4F 15 00 00 0F 84 ?? ?? ?? ?? 41 B1 01 BA 07 00 00 00",
            static (s, match) => s.ResolveRelative(match, 3, 7)),

        // GameAlloc at +2CDC060: `size ? size : 1`, 16-byte aligned.
        new(GameAddress.GameAlloc,
            "48 85 C9 B8 01 00 00 00 BA 10 00 00 00 48 0F 45 C1",
            static (_, match) => match),

        // StdMap_InsertNode at +0D84880, through a call site (the function itself is shared by many maps).
        new(GameAddress.StdMapInsertNode,
            "E8 ?? ?? ?? ?? 48 BF 8E E3 38 8E E3 38 8E 03 48 83 C3 28",
            static (s, match) => s.ResolveRelative(match, 1, 5)),

        // StdVectorInt_EmplaceReallocate at +1815390.
        new(GameAddress.StdVectorIntEmplaceReallocate,
            "40 55 57 41 55 41 57 48 83 EC 28 4C 8B 09 48 8B EA 48 8B 41 08 49 2B E9 49 2B C1 48 C1 FD 02",
            static (_, match) => match),

        // Text_Lookup at +5BC1DF0: every text id lookup by string ends here (the only user of L"err({0}) @@@@"
        // besides its hash-only twin).
        new(GameAddress.TextLookup,
            "48 89 5C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 30 FE FF FF 48 81 EC D0 02 00 00 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 85 C8 01 00 00 49 8B F1",
            static (_, match) => match),

        // FText_FromString at +2F4E3B0, through a call site.
        new(GameAddress.TextFromString,
            "E8 ?? ?? ?? ?? C7 85 A0 00 00 00 04 00 00 00 48 8B 08 48 89 8D B0 00 00 00 48 8B 48 08 48 89 8D B8 00 00 00 48 85 C9 74 04 F0 FF 41 08 8B 40 10 48 8D 15 ?? ?? ?? ?? 48 8D 4D 90",
            static (s, match) => s.ResolveRelative(match, 1, 5)),

        // Text_FindString at +5BCC980 (3.03.05): copies the key, hashes it, calls Text_Lookup on the global text
        // manager and turns the result into an FString (or "[[>>>>> ERROR: key <<<<<]]").
        new(GameAddress.TextFindString,
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 20 57 41 56 41 57 48 83 EC 50 49 8B D8 48 8B F2 48 8D 4C 24 38 E8 ?? ?? ?? ?? 90 48 8B 2D ?? ?? ?? ?? E8",
            static (_, match) => match),

        // The global text manager Text_FindString passes to Text_Lookup: `mov rbp, [manager]` in it.
        new(GameAddress.TextManager,
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 20 57 41 56 41 57 48 83 EC 50 49 8B D8 48 8B F2 48 8D 4C 24 38 E8 ?? ?? ?? ?? 90 48 8B 2D ?? ?? ?? ?? E8",
            static (s, match) => s.ResolveRelative(match + 0x29, 3, 7)),

        // SaveData_ApplyLanguage at +5A72A00 (3.03.05; +5A69DE0 in 3.03): reads SaveData +0x134304, sets the Unreal
        // culture, then calls the text manager's language setter (+5BD6ED0), which swaps the text tables and refreshes
        // the text widgets on screen.
        new(GameAddress.ApplyLanguage,
            "40 53 48 83 EC 30 48 63 99 04 43 13 00 48 8D 15 ?? ?? ?? ?? 48 8D 4C 24 20 E8",
            static (_, match) => match),

        // FMemory_Free at +2F20A60 (3.03.05): `if (p) GMalloc->Free(p)`, creating GMalloc first when needed.
        new(GameAddress.MemoryFree,
            "48 85 C9 74 2E 53 48 83 EC 20 48 8B D9 48 8B 0D ?? ?? ?? ?? 48 85 C9 75 0C E8 ?? ?? ?? ?? 48 8B 0D ?? ?? ?? ?? 48 8B 01 48 8B D3 FF 50 40",
            static (_, match) => match),

        // FWeakObjectPtr_Get at +31DA4B0: index/serial check against GUObjectArray.
        new(GameAddress.WeakObjectPtrGet,
            "44 8B 49 04 45 85 C9 74 44 8B 01 85 C0 78 3E 3B 05 ?? ?? ?? ??",
            static (_, match) => match),

        // Navigation bar (NavBarHooks): the button help manager, a singleton whose vtable is at +85BC1B0.
        // ButtonHelp_Refresh at +5E1FC40 (vtable +0xB8): OnClearHelp, then OnAddHelp per entry.
        new(GameAddress.ButtonHelpRefresh,
            "48 89 5C 24 10 48 89 6C 24 18 48 89 74 24 20 57 41 54 41 55 41 56 41 57 48 81 EC 70 01 00 00 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 60 01 00 00 48 8B D9",
            static (_, match) => match),

        // ButtonHelp_SetEntries at +5E1AC50 (vtable +0x50).
        new(GameAddress.ButtonHelpSetEntries,
            "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 41 56 48 83 EC 20 48 8B 99 48 03 00 00",
            static (_, match) => match),

        // ButtonHelp_SetById at +5E1AE70 (vtable +0x68): rows of data table 0x2C, then SetEntries.
        new(GameAddress.ButtonHelpSetById,
            "48 89 5C 24 08 89 54 24 10 57 48 83 EC 40 48 8B D9",
            static (_, match) => match),

        // ButtonHelp_SetByName at +5E1AF70 (vtable +0x60): hashes the name, then SetById.
        new(GameAddress.ButtonHelpSetByName,
            "40 53 48 83 EC 20 4C 8B C2 48 8B D9 48 C7 C0 FF FF FF FF 48 FF C0 80 3C 02 00 75 F7 8B D0 49 8B C8 E8 ?? ?? ?? ?? 4C 8B 03 8B D0 48 8B CB 48 83 C4 20 5B 49 FF 60 68",
            static (_, match) => match),

        // ButtonHelp_AddEntry at +5E10210.
        new(GameAddress.ButtonHelpAddEntry,
            "40 53 55 56 57 41 54 41 56 41 57 48 83 EC 50 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 44 24 48 49 8B F8",
            static (_, match) => match),

        // The button help manager's pointer variable at +9BE12D8, read in +2E861E0.
        new(GameAddress.ButtonHelpManager,
            "48 8B 0D ?? ?? ?? ?? 48 85 C9 74 07 48 8B 01 48 FF 60 40 32 C0",
            static (s, match) => s.ResolveRelative(match, 3, 7)),

        // ButtonHelp_PushState at +5E19A90 (vtable +0x80).
        new(GameAddress.ButtonHelpPushState,
            "40 53 48 83 EC 20 48 8B D9 48 81 C1 78 03 00 00",
            static (_, match) => match),

        // ButtonHelp_PopState at +5E195C0 (vtable +0x88).
        new(GameAddress.ButtonHelpPopState,
            "40 57 48 83 EC 20 48 8B 91 80 03 00 00 48 B8 05 4E E0 04 4E E0 04 4E",
            static (_, match) => match),

        // UPolarisUMGButtonHelp::OnAddHelp native stub at +2C5D5D0, through its call site in ButtonHelp_Refresh.
        new(GameAddress.ButtonHelpWidgetOnAddHelp,
            "E8 ?? ?? ?? ?? 90 48 8B 4C 24 30 48 85 C9 74 06 E8 ?? ?? ?? ?? 90 48 8B 4C 24 20 48 85 C9 74 06 E8 ?? ?? ?? ?? 90 48 8B 8C 24 40 01 00 00",
            static (s, match) => s.ResolveRelative(match, 1, 5)),

        // g_dialogLauncher at +9BE1358, through `mov r13, [g_dialogLauncher]`.
        new(GameAddress.DialogLauncher,
            "4C 8B 2D ?? ?? ?? ?? E8 ?? ?? ?? ?? 48 89 45 7F",
            static (s, match) => s.ResolveRelative(match, 3, 7)),

        // MenuPad vtable at +85B0AF0, through the constructor's `lea rax, [vtable]`.
        new(GameAddress.MenuPadVtable,
            "48 8D 05 ?? ?? ?? ?? 48 89 03 48 8D 4B 08 E8 ?? ?? ?? ?? 90 C7 43 28 00 00 00 00",
            static (s, match) => s.ResolveRelative(match, 3, 7)),

        // g_helpDialogLauncher at +9BE1B98, through `mov rbx, [g_helpDialogLauncher]`.
        new(GameAddress.HelpDialogLauncher,
            "48 8B 1D ?? ?? ?? ?? 8B F9 48 85 DB 74 65 48 8B 03",
            static (s, match) => s.ResolveRelative(match, 3, 7)),

        // HelpDialog_Create at +6016980, through a call site.
        new(GameAddress.HelpDialogCreate,
            "E8 ?? ?? ?? ?? 48 8B F8 48 89 45 B7 48 8B 00 48 8D 55 D7",
            static (s, match) => s.ResolveRelative(match, 1, 5)),

        // HelpPages_Reserve (std::vector<HelpPage>::reserve) at +5EC74B0, through its call in the page loader.
        new(GameAddress.HelpDialogReservePages,
            "E8 ?? ?? ?? ?? 4C 8B 3B 4C 8B 63 08 4D 3B FC 0F 84 ?? ?? ?? ??",
            static (s, match) => s.ResolveRelative(match, 1, 5)),

        // Dialog_OnFinished at +2E8D440.
        new(GameAddress.DialogFinished,
            "48 89 5C 24 20 56 57 41 57 48 83 EC 20 4C 8B 0D ?? ?? ?? ??",
            static (_, match) => match),

        // std::string::assign at +0D413E0, through a call site.
        new(GameAddress.StdStringAssign,
            "E8 ?? ?? ?? ?? 0F 57 C0 48 C7 05 ?? ?? ?? ?? 00 00 00 00 B9 00 05 00 00",
            static (s, match) => s.ResolveRelative(match, 1, 5)),

        // g_padManager at +9BDCB48, through `mov rdi, [g_padManager]`.
        new(GameAddress.PadManager,
            "48 8B 3D ?? ?? ?? ?? 0F B6 8F 09 1C 00 00 84 C9",
            static (s, match) => s.ResolveRelative(match, 3, 7)),

        // MenuPad_IsDecide at +5A95820: bit 13, or bit 12 when decide and cancel are swapped.
        new(GameAddress.MenuPadIsDecide,
            "40 53 48 83 EC 20 48 8B D9 48 8B 0D ?? ?? ?? ?? 48 85 C9 74 29 E8 ?? ?? ?? ?? 8B 0B 85 C0 75 0F C1 E9 0D",
            static (_, match) => match),

        // MenuPad_IsCancel at +5A957D0: bit 12, or bit 13 when swapped.
        new(GameAddress.MenuPadIsCancel,
            "40 53 48 83 EC 20 48 8B D9 48 8B 0D ?? ?? ?? ?? 48 85 C9 74 29 E8 ?? ?? ?? ?? 8B 0B 85 C0 75 0F C1 E9 0C",
            static (_, match) => match),

        // MainMenu_UpdateButtonHelp at +5EF4B10: builds the main menu's entries and calls SetEntries.
        new(GameAddress.MainMenuUpdateButtonHelp,
            "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 56 41 57 48 8B EC 48 83 EC 70 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 45 F8 48 8B D9",
            static (_, match) => match),

        // Options menu (OptionsMenuHooks). Addresses are from the 3.03 build, checked against the build with PE timestamp
        // 1794591136.
        // OptionsPage_Build at +5F06280: clears the page window's row list, looks the page up in table 0x42 and adds every row.
        new(GameAddress.OptionsPageBuild,
            "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D AC 24 00 FD FF FF",
            static (_, match) => match),

        // OptionsPage scalar deleting destructor at +5EFFEF0 (vtable +0x00).
        new(GameAddress.OptionsPageDestroy,
            "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 48 8D 05 ?? ?? ?? ?? 8B FA 48 89 01 48 8B F1 48 81 C1 B8 01 00 00",
            static (_, match) => match),

        // OptionsPage_Select at +5F13250 (vtable +0x58): widget Select, description, button help.
        new(GameAddress.OptionsPageSelect,
            "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 48 8B 99 B8 01 00 00 8B FA",
            static (_, match) => match),

        // OptionsPage_SetInvalid at +5F141B0 (vtable +0xD8).
        new(GameAddress.OptionsPageSetInvalid,
            "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 48 8B 99 B8 01 00 00 41 0F B6 F8",
            static (_, match) => match),

        // UPolarisUMGOptionSettings::AddOptionItem at +2C985A0 (ProcessEvent caller).
        new(GameAddress.OptionsWidgetAddItem,
            "4C 8B DC 49 89 5B 08 49 89 73 10 57 48 83 EC 60 41 8B F8",
            static (_, match) => match),

        // UPolarisUMGOptionSettings::SetValue at +2C9A210.
        new(GameAddress.OptionsWidgetSetValue,
            "4C 8B DC 49 89 5B 08 57 48 83 EC 60 49 8B D8",
            static (_, match) => match),

        // UPolarisUMGOptionSettings::Select at +2C993E0, through its call in OptionsPage_Select (+0x33).
        new(GameAddress.OptionsWidgetSelect,
            "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 48 8B 99 B8 01 00 00 8B FA",
            static (s, match) => s.ResolveRelative(match + 0x33, 1, 5)),

        // UPolarisUMGOptionSettings::SetInvalidFlag at +2C99B60, through its call in OptionsPage_SetInvalid (+0x3B).
        new(GameAddress.OptionsWidgetSetInvalid,
            "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 48 8B 99 B8 01 00 00 41 0F B6 F8",
            static (s, match) => s.ResolveRelative(match + 0x3B, 1, 5)),

        // The widget's decide callback forwarding to the page's std::function at +0x50 (+5F02F00).
        new(GameAddress.OptionsPageDecideForward,
            "48 83 EC 28 48 8B 01 48 8B 08 48 8B 49 50 48 85 C9 74 11 8B 02",
            static (_, match) => match),

        // The same for the cursor (select) callback, std::function at +0x90 (+5F032B0).
        new(GameAddress.OptionsPageSelectForward,
            "48 83 EC 28 48 8B 01 48 8B 08 48 8B 89 90 00 00 00 48 85 C9",
            static (_, match) => match),

        // The same for the value change check, std::function at +0xD0 (+5F03200).
        new(GameAddress.OptionsPageAllowForward,
            "48 83 EC 28 48 8B 01 48 8B 08 48 8B 89 D0 00 00 00 48 85 C9",
            static (_, match) => match),

        // The same for a pick in a row's popup list (sub window), std::function at +0x110 (+5F02F90; Graphics Settings sets it
        // for Resolution, other pages leave it empty).
        new(GameAddress.OptionsPageSubDecideForward,
            "48 83 EC 28 48 8B 01 48 8B 08 48 8B 89 10 01 00 00 48 85 C9",
            static (_, match) => match),

        // The same for the cursor in a row's popup list, std::function at +0x150 (+5F02FC0).
        new(GameAddress.OptionsPageSubSelectForward,
            "48 83 EC 28 48 8B 01 48 8B 08 48 8B 89 50 01 00 00 48 85 C9",
            static (_, match) => match),

        // g_optionsDescriptionBar at +9BE1BF8, through `mov rcx, [bar]` in OptionsPage_UpdateDescription (+5F193E0).
        new(GameAddress.OptionsDescriptionBar,
            "48 89 5C 24 08 57 48 83 EC 20 48 8B 19 48 8B F9 FF 93 90 00 00 00 8B D0 48 8B CF FF 93 A0 00 00 00 48 85 C0 74 29",
            static (s, match) => s.ResolveRelative(match + 0x26, 3, 7)),

        // SoundScreen_Update at +60067A0 (3.03.05; +5FF9620 in 3.03): vtable +0x40 of the Sound Settings screen classes. Starts
        // with `call GetPadManager; mov eax, [rax+0x604]`.
        new(GameAddress.OptionsSoundScreenUpdate,
            "48 89 5C 24 10 48 89 74 24 18 57 48 83 EC 30 49 8B F1 49 8B F8 48 8B D9 E8 ?? ?? ?? ?? 8B 80 04 06 00 00",
            static (_, match) => match),

        // OptionsTopList_Build at +5F12D30 (3.03.05; +5F05F20 in 3.03): gets table 0x42 right after the prologue.
        new(GameAddress.OptionsTopListBuild,
            "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D AC 24 10 FF FF FF 48 81 EC F0 01 00 00 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 85 E0 00 00 00 4C 8B F9 BA 42 00 00 00",
            static (_, match) => match),

        // In the Options scene state (+5CD9EA0 in 3.03): the default of the switch on the picked entry,
        // `mov [rbx+2Ch], 30h; jmp check`, at +5CE5333 (3.03.05; +5CDA143 in 3.03), and the two cases after it.
        new(GameAddress.OptionsSceneUnknownEntry,
            "C7 43 2C 30 00 00 00 EB 10 C7 43 2C 38 00 00 00 EB 07 C7 43 2C 3B 00 00 00 39 6B 2C 75 32",
            static (_, match) => match),

        // OptionsPage_Construct at +5F0AB60 (3.03.05; +5EFDDD0 in 3.03), called by the factory +6024400 after GameAlloc(0x1C0).
        new(GameAddress.OptionsPageConstruct,
            "48 89 5C 24 18 48 89 74 24 20 48 89 4C 24 08 57 48 83 EC 20 48 8B D9 33 F6 89 71 08 40 88 71 0C 89 71 10 48 89 71 50 48 89 B1 90 00 00 00",
            static (_, match) => match),

        // Fiber_Wait at +1768100 (3.03.05; +1767CF0 in 3.03).
        new(GameAddress.FiberWait,
            "40 53 48 83 EC 20 48 8B D9 48 8B 49 20 89 51 18",
            static (_, match) => match),

        // OnlineMatchState at +58C6BB0 (3.03.05; +58BDDC0 in 3.03), through IsQuickMatch (+5CCAC40):
        // `return *OnlineMatchState() == 2;`. The same for Ranked (3) is at +5CCAC60. The other kinds are in GameFlowHooks.
        new(GameAddress.OnlineMatchState,
            "48 83 EC 28 E8 ?? ?? ?? ?? 83 38 02 0F 94 C0 48 83 C4 28 C3",
            static (s, match) => s.ResolveRelative(match + 4, 1, 5)),

        // g_fader at +9BED7A0 (3.03.05; +9BD9F10 in 3.03), through the wrapper of its fade in (vtable +0x10).
        new(GameAddress.ScreenFader,
            "8B D1 48 8B 0D ?? ?? ?? ?? 48 85 C9 74 0A 48 8B 01 0F 28 D1 48 FF 60 10 C3",
            static (s, match) => s.ResolveRelative(match + 2, 3, 7)),

        // Battle flow (GameFlowHooks). In the battle task: the call of Versus's menu (+5C68FC0), and Arcade's win window and
        // lose menu (+5C697F0) through its call.
        new(HostAddress.VersusMenuCall,
            "E8 ?? ?? ?? ?? 0F B6 D8 E9 ?? ?? ?? ?? 49 8B D6 48 8B CE E8 ?? ?? ?? ?? 0F B6 D8 88 45 97",
            static (_, match) => match),
        new(HostAddress.ArcadeMenu,
            "E8 ?? ?? ?? ?? 0F B6 D8 E9 ?? ?? ?? ?? 49 8B D6 48 8B CE E8 ?? ?? ?? ?? 0F B6 D8 E9 ?? ?? ?? ?? C7 86 98 00 00 00 14 00 00 00",
            static (s, match) => s.ResolveRelative(match, 1, 5)),

        // The function the after-battle menus report a choice with (+6037090: choice); the one they restart the match with
        // (+5C7A750: scene, fiber, whether settings changed); the rules object of the running battle (+5A1FF00: game context)
        // and the choice made in it so far (+58E5930: rules).
        new(HostAddress.SetAfterBattleChoice,
            "40 53 48 83 EC 20 8B D9 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 48 85 C0 74 0A",
            static (_, match) => match),
        new(HostAddress.Rematch,
            "40 53 55 41 54 41 56 41 57 48 83 EC 40 48 8B 1D ?? ?? ?? ??",
            static (_, match) => match),
        new(HostAddress.GetBattleRules,
            "40 53 48 83 EC 20 48 8B D9 E8 ?? ?? ?? ?? 48 85 C0 74 12 48 8B CB E8 ?? ?? ?? ?? 48 8B 40 30",
            static (_, match) => match),
        new(HostAddress.GetAfterBattleChoice,
            "48 8B 49 38 48 85 C9 74 0A 48 8B 01 48 FF A0 88 00 00 00",
            static (_, match) => match),

        // In the character select back confirmation: `cmp [rax+0xC], ebp ; je side_select_question` (2P's control type is
        // the CPU), then the controller's +0x49 / +0x4A tests. The address is the `je`.
        new(HostAddress.BackPromptJump,
            "39 68 0C 74 53 41 80 7E 49 00 74 0E 41 80 7E 4A 00",
            static (_, match) => match + 3),

        // End menu. In +5FA4310, the call of +5DF45B0, which returns the provider of the option IDs for a menu type; the
        // vector they are in is freed by a call further on (GameFlowHooks.ListCallToFree).
        new(HostAddress.EndMenuListCall,
            "48 8D 8C 24 A0 00 00 00 E8 ?? ?? ?? ?? 90 48 8B 08 48 8B 01 48 8D 54 24 50 FF 50 08 48 8B D8 45 33 E4 4C 3B F0",
            static (_, match) => IsCall(match + 8 + GameFlowHooks.ListCallToFree) ? match + 8 : 0),

        // In +5FAA6E0, the call of +5FB45D0: the text ID of an option ID.
        new(HostAddress.EndMenuTextCall,
            "8B D3 48 8D 4D A7 E8 ?? ?? ?? ?? 90 48 83 78 18 10 72 03 48 8B 00 48 8B D0 48 8D 4C 24 30 E8",
            static (_, match) => match + 6),

        // In +5FA5980, the call of +5FAF4C0, which handles the picked option.
        new(HostAddress.EndMenuPickCall,
            "48 8B D6 48 8B CB E8 ?? ?? ?? ?? 84 C0 0F 85 ?? ?? ?? ?? 48 8B CB E8 ?? ?? ?? ?? 84 C0 75 1B 8B 4B 28 83 E9 0B",
            static (_, match) => match + 6),

        // Pause menu. In the function that fills it (+5F34F70): the loop that makes the empty rows, always 13 (`cmp ebp, 0Dh`).
        // The address is the count, a signed byte.
        new(HostAddress.PauseRowCount,
            "FF C5 83 FD 0D 0F 8C ?? ?? ?? ??",
            static (_, match) => match + 4),

        // The item table (+9BE1D38), read in +5F32A80, which runs the action of the picked entry.
        new(HostAddress.PauseItemTable,
            "4C 8B 05 ?? ?? ?? ?? 8B 97 88 00 00 00 49 8B C8 49 8B 40 08",
            static (s, match) => s.ResolveRelative(match, 3, 7)),

        // The end of Quick Select on the pause menu (+5F32310), which starts the running match again. GameFlowHooks reads the
        // calls at fixed distances from the match.
        new(HostAddress.PauseRestart,
            "48 8B 0D ?? ?? ?? ?? BA 01 00 00 00 48 8B 01 FF 50 28 80 BE AB 00 00 00 00 74 41",
            static (_, match) => IsCall(match + GameFlowHooks.RestartGetReplay) && IsCall(match + GameFlowHooks.RestartResetReplay)
                && IsCall(match + GameFlowHooks.RestartGetSound) && IsCall(match + GameFlowHooks.RestartPrepare)
                && IsCall(match + GameFlowHooks.RestartReset) && IsCall(match + GameFlowHooks.RestartRun)
                    ? match
                    : 0),

        // Practice menu (PracticeMenuHooks, which checks the code it changes itself). The vtable, through the constructor at
        // +5F9F880.
        new(HostAddress.PracticeMenuVtable,
            "E8 ?? ?? ?? ?? 48 8D 05 ?? ?? ?? ?? 48 89 03 33 C0 48 89 83 20 02 00 00 48 89 83 28 02 00 00 48 89 83 30 02 00 00 " +
            "48 89 83 38 02 00 00 48 89 83 40 02 00 00 48 89 83 48 02 00 00 48 8B C3",
            static (s, match) => s.ResolveRelative(match + 5, 3, 7)),

        // The other functions that read the menu's arrays: +5F98500, +5F916D0, +5F92BB0 and +5F8FD60.
        new(HostAddress.PracticeMenuDrawRows,
            "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D 6C 24 A0 48 81 EC 60 01 00 00 " +
            "48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 45 50 4C 8B F9 48 89 4C 24 58 4C 8D B1 E8 00 00 00",
            static (_, match) => match),
        new(HostAddress.PracticeMenuSelectItem,
            "4C 8B DC 55 57 48 83 EC 68 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 44 24 48 80 B9 80 00 00 00 00",
            static (_, match) => match),
        new(HostAddress.PracticeMenuBuildItems,
            "48 89 5C 24 18 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 A0 FE FF FF 48 81 EC 60 02 00 00 " +
            "48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 85 50 01 00 00 48 63 FA",
            static (_, match) => match),
        new(HostAddress.PracticeMenuShowDescription,
            "4C 8B C9 48 8B 0D ?? ?? ?? ?? 48 85 C9 74 58 85 D2 74 31 83 FA 01 75 4F 4D 63 41 54",
            static (_, match) => match),
    ];

    private static unsafe bool IsCall(nint address) => *(byte*)address == 0xE8;

    private readonly Dictionary<string, nint> _resolved = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Names => _resolved.Keys;

    public nint this[string name] =>
        TryGet(name, out var address)
            ? address
            : throw new KeyNotFoundException($"Game address '{name}' is unknown or did not resolve on this game version.");

    public bool TryGet(string name, out nint address) => _resolved.TryGetValue(name, out address);

    /// <summary>One definition checked against a game image, for the signature check tool.</summary>
    /// <param name="Name">The address's name (see <see cref="GameAddress"/>).</param>
    /// <param name="Pattern">The definition's byte pattern.</param>
    /// <param name="Targets">What each match resolves to, in match order; 0 where it resolves outside the image.</param>
    internal readonly record struct Check(string Name, string Pattern, IReadOnlyList<nint> Targets);

    /// <summary>Checks every definition against <paramref name="scanner"/>'s image without resolving anything for use.</summary>
    internal static IEnumerable<Check> CheckAll(SigScanner scanner)
    {
        foreach (var definition in Definitions)
        {
            Check? first = null;
            foreach (var pattern in definition.Patterns)
            {
                var targets = scanner.FindMatches(pattern)
                    .Select(match => definition.Resolve(scanner, match))
                    .Select(address => scanner.Contains(address) ? address : 0)
                    .ToList();
                var check = new Check(definition.Name, pattern, targets);
                first ??= check;
                if (targets is [not 0])
                {
                    first = check;
                    break;
                }
            }

            yield return first!.Value;
        }
    }

    /// <summary>Resolves every definition; logs and skips the ones that fail. Run it after PolarisStructs is initialized, which
    /// some of the names come from.</summary>
    public void ResolveAll(SigScanner scanner, Action<string> logInfo, Action<string> logWarning)
    {
        foreach (var definition in Definitions)
        {
            var address = (nint)0;
            foreach (var pattern in definition.Patterns)
            {
                if (scanner.TryScan(pattern, out var match) && definition.Resolve(scanner, match) is var resolved
                    && scanner.Contains(resolved))
                {
                    address = resolved;
                    break;
                }
            }

            if (address == 0)
            {
                logWarning($"Signature for {definition.Name} not found on this game version; features that need it are disabled.");
                continue;
            }

            _resolved[definition.Name] = address;
            logInfo($"{definition.Name} = +{address - scanner.ModuleBase:X}");
        }

        foreach (var (name, get) in FromPolarisStructs)
        {
            if (get() is var address and not 0)
            {
                _resolved[name] = address;
            }
        }
    }
}
