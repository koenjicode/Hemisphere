using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.GameModes;
using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Utility;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Flow;
using PolarisStructs.Tekken.Match;
using PolarisStructs.Unreal.Core;
using Reloaded.Hooks.Definitions.X64;
using PauseMenuObject = PolarisStructs.Tekken.Flow.PauseMenu;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// The menus and HUD text of a custom mode's match (<see cref="BattleSetup"/>). The match itself stays a Versus one.
/// <para>
/// Pause menu: the game picks a list of entries from the match type, through <see cref="PauseMenuObject.SetMenuType"/>; the hook
/// changes Versus's lists to Arcade's. A plugin's own options replace the entries, see <see cref="UpdatePauseMenu"/>.
/// </para>
/// <para>
/// After-battle menu: the battle task (+5C79090) calls one function per kind of menu. These run inside the task's fiber and
/// wait there, so a managed hook on them is not safe. Instead the call to Versus's menu is pointed at Arcade's, which takes
/// the same arguments, while such a match runs.
/// </para>
/// <para>
/// <see cref="BattleSetup.OnCompleted"/>: for the same reason that call goes to a small native function
/// (<see cref="BuildMatchEnd"/>) when the match has a handler. It waits in the fiber, as the menus do, until the scene update has
/// run the handler and stored what to do (<see cref="UpdateMatchEnd"/>).
/// </para>
/// <para>
/// Stage text: Arcade's HUD calls <see cref="BattleHudWidget.SetStage"/> with a text ID when it is created. Versus's doesn't,
/// so this does it with an ID of our own. The HUD is created inside one of the game's fibers, where an exception in managed
/// code can take the whole game down, so the hook only remembers the widget and the next scene update sets the text.
/// </para>
/// <para>
/// HUD parts (<see cref="BattleSetup.HideButtonHelp"/>, <see cref="BattleSetup.HideVersionInfo"/>,
/// <see cref="BattleSetup.HideBattleStatus"/>): the game decides the first two from the player's save, not from the match, so
/// the check it asks and the call that shows the version are hooked. They also run in fibers, so they only read the setup.
/// The battle status display gets its events through an object with an on switch, which the scene update keeps off.
/// </para>
/// </summary>
internal sealed unsafe partial class GameFlowHooks
{
    private const string StageTextIdPrefix = "HEMI_STAGE_";

    private const int PauseMenuArcade = 9;
    private const int PauseMenuVersus = 10;
    private const int PauseMenuVersusCpu = 11;

    // The player slot of the CPU in Versus.
    private const int OpponentSlot = 2;

    // CPU levels go from 0 to 4; the game has three difficulties.
    private const int LevelsPerDifficulty = 2;

    /// <summary>In the battle task: the calls to Versus's menu (+5C68FC0) and to Arcade's win window and lose menu
    /// (+5C697F0).</summary>
    private const string VersusMenuCall = "E8 ?? ?? ?? ?? 0F B6 D8 E9 ?? ?? ?? ?? 49 8B D6 48 8B CE E8 ?? ?? ?? ?? 0F B6 D8 88 45 97";
    private const string ArcadeMenuCall = "E8 ?? ?? ?? ?? 0F B6 D8 E9 ?? ?? ?? ?? 49 8B D6 48 8B CE E8 ?? ?? ?? ?? 0F B6 D8 E9 ?? ?? ?? ?? C7 86 98 00 00 00 14 00 00 00";

    [Function(CallingConventions.Microsoft)]
    public delegate void SetPauseMenuTypeFn(nint menu, int menuType);

    [Function(CallingConventions.Microsoft)]
    public delegate void CreateHudFn(nint hud);

    [Function(CallingConventions.Microsoft)]
    public delegate byte SetUpArcadeOpponentFn(nint arcade);

    [Function(CallingConventions.Microsoft)]
    public delegate byte ShouldHideButtonHelpFn();

    [Function(CallingConventions.Microsoft)]
    public delegate void SetVersionVisibilityFn(nint widget, byte visible);

    private sealed record StageText(int Id, HemisphereText Text);

    // The wait function of the game's fibers (+1767CF0: fiber, frames); the function the after-battle menus report a choice
    // with (+6037090: choice); the one they restart the match with (+5C7A750: scene, fiber, whether settings changed); the
    // rules object of the running battle (+5A1FF00: game context) and the choice made in it so far (+58E5930: rules).
    internal const string FiberWait = "40 53 48 83 EC 20 48 8B D9 48 8B 49 20 89 51 18";
    private const string SetAfterBattleChoice = "40 53 48 83 EC 20 8B D9 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 48 85 C0 74 0A";
    private const string Rematch = "40 53 55 41 54 41 56 41 57 48 83 EC 40 48 8B 1D ?? ?? ?? ??";
    private const string GetBattleRules = "40 53 48 83 EC 20 48 8B D9 E8 ?? ?? ?? ?? 48 85 C0 74 12 48 8B CB E8 ?? ?? ?? ?? 48 8B 40 30";
    private const string GetAfterBattleChoice = "48 8B 49 38 48 85 C9 74 0A 48 8B 01 48 FF A0 88 00 00 00";

    // The choices the menus report.
    private const int MenuChoiceNone = 0;
    private const int MenuChoiceMainMenu = 2;
    private const int MenuChoiceCharacterSelect = 5;
    private const int MenuChoiceStageSelect = 6;

    private enum MatchEndCommand
    {
        None,
        Menu,
        Rematch,
        End,
    }

    /// <summary>What the native match end function reads and writes; it lies right before its code.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MatchEndState
    {
        /// <summary>The after-battle menu the match would have had.</summary>
        public nint Menu;

        public nint Wait;
        public nint SetChoice;
        public nint Rematch;

        /// <summary>What to do. Set it last; the function takes it and puts <see cref="MatchEndCommand.None"/> back.</summary>
        public MatchEndCommand Command;

        /// <summary>For <see cref="MatchEndCommand.End"/>: the choice to report.</summary>
        public int Choice;

        /// <summary>1 while the function waits for <see cref="Command"/>.</summary>
        public int IsWaiting;
    }

    private Hook<SetPauseMenuTypeFn>? _pauseMenuTypeHook;
    private Hook<CreateHudFn>? _createHudHook;
    private Hook<SetUpArcadeOpponentFn>? _arcadeOpponentHook;
    private Hook<ShouldHideButtonHelpFn>? _buttonHelpHook;
    private Hook<SetVersionVisibilityFn>? _versionHook;

    // The status object that the scene update switched off, and whether it was on.
    private BattleStatusEvents* _hiddenStatus;
    private bool _statusWasEnabled;
    private delegate* unmanaged<nint, nint> _weakGet;

    // The game's allocator: size, and pointer and size.
    private delegate* unmanaged<nuint, nint> _gameAlloc;
    private delegate* unmanaged<nint, nint, void> _gameFree;

    private nint _versusMenuCall;
    private int _versusMenuOffset;
    private int _arcadeMenuOffset;
    private int _patchedMenuOffset;
    private int _matchEndOffset;
    private MatchEndState* _matchEnd;
    private DecidedMatch? _decidedMatch;
    private Task? _deciding;
    private delegate* unmanaged<GameContext*, nint> _battleRules;
    private delegate* unmanaged<nint, int> _afterBattleChoice;

    private int _stageTextId;
    private volatile StageText? _stageText;

    // Weak pointer to the widget of a HUD that was just created and may need a stage text.
    private long _newHudWidget;

    /// <summary>The setup of the running match of a custom mode, or null.</summary>
    private BattleSetup? CurrentSetup => (_session?.Current as ModeStep.Battle)?.Setup;

    /// <summary>The running match of a custom mode asked for Arcade's menus.</summary>
    private bool WantsArcadeMenus => _session?.Current is ModeStep.Battle { Setup.Menus: BattleMenus.Arcade };

    private void InstallBattleUi(MainMenuHooks text, SigScanner scanner, GameAddresses addresses)
    {
        var pauseMenuType = PauseMenuObject.Addresses.SetMenuType.Value;
        var arcadeOpponent = ArcadeState.Addresses.SetUpOpponent.Value;
        if (pauseMenuType == 0 || arcadeOpponent == 0
            || !scanner.TryScan(VersusMenuCall, out var versusCall) || !scanner.TryScan(ArcadeMenuCall, out var arcadeCall))
        {
            Logger.Warning("No battle menu functions on this game version: custom modes always get Versus's menus.");
        }
        else
        {
            _versusMenuCall = versusCall;
            _versusMenuOffset = *(int*)(versusCall + 1);
            _patchedMenuOffset = _versusMenuOffset;
            _arcadeMenuOffset = (int)(scanner.ResolveRelative(arcadeCall, 1, 5) - (versusCall + 5));
            _pauseMenuTypeHook = new Hook<SetPauseMenuTypeFn>((nint)pauseMenuType, OnSetPauseMenuType);
            _pauseMenuTypeHook.Enable();
            _arcadeOpponentHook = new Hook<SetUpArcadeOpponentFn>((nint)arcadeOpponent, OnSetUpArcadeOpponent);
            _arcadeOpponentHook.Enable();
            BuildMatchEnd(scanner);
            InstallPostMenu(text);
            BuildEndMenu(text, scanner, addresses);
            BuildPauseMenu(text, scanner, addresses);
            BuildVideoMenu();
        }

        InstallHudParts();

        var createHud = BattleHud.Addresses.CreateWidget.Value;
        if (createHud == 0 || BattleHudWidget.Addresses.SetStage.Value == 0
            || !addresses.TryGet(GameAddress.WeakObjectPtrGet, out var weakGet))
        {
            Logger.Warning("No battle HUD functions on this game version: custom modes cannot show a stage text.");
            return;
        }

        _weakGet = (delegate* unmanaged<nint, nint>)weakGet;
        text.AddTextSource(StageTextIdPrefix, id => _stageText is { } current && current.Id == id ? current.Text.Resolve() : null);
        _createHudHook = new Hook<CreateHudFn>((nint)createHud, OnCreateHud);
        _createHudHook.Enable();
    }

    /// <summary>Right before the loading screen of a custom mode's match.</summary>
    private void PrepareBattleUi(ModeSession session, ModeStep.Battle step)
    {
        if (_pauseMenuState == null && step.Setup.PauseMenu is { Count: > 0 })
        {
            session.Log.Warning($"{nameof(BattleSetup.PauseMenu)} is not available on this game version; the match has the original pause menu.");
        }

        if (_matchEnd == null && step.HasHandler)
        {
            session.Log.Warning($"{nameof(BattleSetup.OnCompleted)} is not available on this game version; the match shows the menu.");
        }

        if (step.Setup.Menus != BattleMenus.Arcade)
        {
            return;
        }

        if (_versusMenuCall == 0)
        {
            session.Log.Warning("Arcade's menus are not available on this game version; the match has Versus's.");
            return;
        }

        var context = GameContext.Instance();
        if (context != null && context->Arcade != null)
        {
            // The win window and the lose menu look at these; a real Arcade run may have left them set.
            context->Arcade->IsGhostOpponent = false;
            context->Arcade->IsBossOpponent = false;
            session.Difficulty = Math.Clamp(context->Arcade->Difficulty, 0, 2);
        }

        KeepDifficulty(session);
    }

    // Characters that a std::string holds itself, in its 0x20 bytes: the text, the length at +0x10, the capacity at +0x18. A
    // plain copy of such a string is one too.
    private const int ShortStringCapacity = 0xF;

    private static void WriteShortString(byte* text, ReadOnlySpan<byte> value)
    {
        new Span<byte>(text, 0x20).Clear();
        value.CopyTo(new Span<byte>(text, ShortStringCapacity));
        *(long*)(text + 0x10) = value.Length;
        *(long*)(text + 0x18) = ShortStringCapacity; // this marks it as short
    }

    /// <summary>Each scene update: points the after-battle menu call where the running match wants it.</summary>
    private void UpdateBattleMenus(GameSequence* sequence)
    {
        var wanted = WantsArcadeMenus ? _arcadeMenuOffset : _versusMenuOffset;
        if (_matchEnd != null)
        {
            _matchEnd->Menu = _versusMenuCall + 5 + (_endMenu is null ? wanted : _versusMenuOffset);
            UpdateMatchEnd(sequence);
            if (_session?.Current is ModeStep.Battle { HasHandler: true })
            {
                wanted = _matchEndOffset;
            }
        }

        if (_versusMenuCall == 0 || wanted == _patchedMenuOffset)
        {
            return;
        }

        Span<byte> offset = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(offset, wanted);
        if (!WriteCode(_versusMenuCall + 1, offset))
        {
            Logger.Warning("Could not change the after-battle menu.");
            return;
        }

        _patchedMenuOffset = wanted;
    }

    /// <summary>While the match end function waits: runs the plugin's handler and post menu, then passes on how it ended the
    /// match.</summary>
    private void UpdateMatchEnd(GameSequence* sequence)
    {
        if (sequence->CurrentScene != SceneId.Battle)
        {
            // The scene may have been left while the function was waiting.
            _matchEnd->IsWaiting = 0;
            _matchEnd->Command = MatchEndCommand.None;
            _deciding = null;
            _decidedMatch = null;
            ClosePostMenu();
            CloseEndMenu();
            return;
        }

        if (_matchEnd->IsWaiting == 0 || _matchEnd->Command != MatchEndCommand.None)
        {
            UpdateEndMenu();
            return;
        }

        CloseEndMenu(); // of the match before a rematch

        if (_session is not { Current: ModeStep.Battle step } session)
        {
            // The mode ended in the meantime; the match goes on as an ordinary one.
            _deciding = null;
            _decidedMatch = null;
            ClosePostMenu();
            _matchEnd->Command = MatchEndCommand.Menu;
            return;
        }

        if (session.ExitRequested)
        {
            _deciding = null;
            _decidedMatch = null;
            ClosePostMenu();
            EndMatch(step, MatchEnding.MainMenu, MenuChoiceMainMenu);
            return;
        }

        if (_deciding is null)
        {
            var rules = _battleRules(GameContext.Instance());
            if (rules != 0 && _afterBattleChoice(rules) is MenuChoiceMainMenu or MenuChoiceCharacterSelect or MenuChoiceStageSelect)
            {
                // The player left from the pause menu. Arcade's menu checks this too.
                _matchEnd->Command = MatchEndCommand.Menu;
                return;
            }

            step.IsRematching = false;
            _decidedMatch = ReadFinishedMatch(step);
            var decided = _decidedMatch;
            _deciding = session.Owner.FinishMatch(step.Setup, decided, (options, cursor) => ShowPostMenu(decided, options, cursor));
        }

        UpdatePostMenu();
        if (!_deciding.IsCompleted)
        {
            return;
        }

        var match = _decidedMatch!;
        var ending = match.Ending;
        _deciding = null;
        _decidedMatch = null;
        ClosePostMenu();
        var isEdited = ending is null && OpenEditedEndMenu(session, step, match);
        Logger.Info($"Custom mode '{session.Id}': the match ends with "
                    + $"{ending?.ToString() ?? (isEdited ? "the edited menu" : "the original menu")}.");
        switch (ending)
        {
            case MatchEnding.Rematch:
                step.IsRematching = true;
                session.PlayerWon = null;
                _matchEnd->Command = MatchEndCommand.Rematch;
                break;

            case MatchEnding.End:
                EndMatch(step, MatchEnding.End, MenuChoiceNone);
                break;

            case MatchEnding.MainMenu:
                EndMatch(step, MatchEnding.MainMenu, MenuChoiceMainMenu);
                break;

            default:
                if (isEdited)
                {
                    // Also in place of Arcade's menus: this one knows every option.
                    _matchEnd->Menu = _versusMenuCall + 5 + _versusMenuOffset;
                }

                _matchEnd->Command = MatchEndCommand.Menu;
                break;
        }
    }

    private DecidedMatch ReadFinishedMatch(ModeStep.Battle step)
    {
        var battle = BattleModule.Instance();
        int? winner = battle != null && battle->WinnerSide <= 1 ? battle->WinnerSide : null;
        var player1 = step.Options.Player1Side == PlayerSide.P2 ? 1 : 0;
        var playerWon = winner == player1;
        return new DecidedMatch(winner, playerWon, BattleWatcher.GetHealth(player1), BattleWatcher.GetHealth(1 - player1),
            CreateEndMenu(step, playerWon));
    }

    private void EndMatch(ModeStep.Battle step, MatchEnding ending, int choice)
    {
        step.Ended = ending;
        _matchEnd->Choice = choice;
        _matchEnd->Command = MatchEndCommand.End;
    }

    /// <summary>
    /// Writes the function that takes the place of the after-battle menu when the match has a
    /// <see cref="BattleSetup.OnCompleted"/> handler. Like the menus it gets the battle scene and the fiber it runs in, and returns 1
    /// for a rematch, otherwise 0. It is native code because it waits inside the fiber.
    /// </summary>
    private void BuildMatchEnd(SigScanner scanner)
    {
        if (!scanner.TryScan(FiberWait, out var wait) || !scanner.TryScan(SetAfterBattleChoice, out var setChoice)
            || !scanner.TryScan(Rematch, out var rematch) || !scanner.TryScan(GetBattleRules, out var rules)
            || !scanner.TryScan(GetAfterBattleChoice, out var getChoice))
        {
            Logger.Warning($"No match end functions on this game version: {nameof(BattleSetup.OnCompleted)} will not run.");
            return;
        }

        // The state is at 0, the unwind data at 30h (RUNTIME_FUNCTION, then UNWIND_INFO at 3Ch), the code at 50h.
        // The game cancels a fiber by throwing a C++ exception out of the wait, which has to pass through this function.
        ReadOnlySpan<byte> code =
        [
            0x53,                                                        // 50 push rbx
            0x56,                                                        // 51 push rsi
            0x48, 0x83, 0xEC, 0x28,                                      // 52 sub rsp, 28h
            0x48, 0x8B, 0xD9,                                            // 56 mov rbx, rcx
            0x48, 0x8B, 0xF2,                                            // 59 mov rsi, rdx
            0xC7, 0x05, 0xC2, 0xFF, 0xFF, 0xFF, 0x01, 0x00, 0x00, 0x00,  // 5C mov dword [IsWaiting], 1
            0x48, 0x8B, 0xCE,                                            // 66 wait: mov rcx, rsi
            0xBA, 0x01, 0x00, 0x00, 0x00,                                // 69 mov edx, 1
            0xFF, 0x15, 0x94, 0xFF, 0xFF, 0xFF,                          // 6E call [Wait]
            0x33, 0xC0,                                                  // 74 xor eax, eax
            0x87, 0x05, 0xA4, 0xFF, 0xFF, 0xFF,                          // 76 xchg [Command], eax
            0x85, 0xC0,                                                  // 7C test eax, eax
            0x74, 0xE6,                                                  // 7E je wait
            0xC7, 0x05, 0x9E, 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00,  // 80 mov dword [IsWaiting], 0
            0x48, 0x8B, 0xCB,                                            // 8A mov rcx, rbx
            0x48, 0x8B, 0xD6,                                            // 8D mov rdx, rsi
            0x83, 0xF8, 0x02,                                            // 90 cmp eax, Rematch
            0x74, 0x0A,                                                  // 93 je rematch
            0x77, 0x13,                                                  // 95 ja end
            0xFF, 0x15, 0x63, 0xFF, 0xFF, 0xFF,                          // 97 call [Menu]
            0xEB, 0x1D,                                                  // 9D jmp return
            0x45, 0x33, 0xC0,                                            // 9F rematch: xor r8d, r8d
            0xFF, 0x15, 0x70, 0xFF, 0xFF, 0xFF,                          // A2 call [Rematch]
            0xEB, 0x12,                                                  // A8 jmp return
            0x8B, 0x0D, 0x74, 0xFF, 0xFF, 0xFF,                          // AA end: mov ecx, [Choice]
            0x85, 0xC9,                                                  // B0 test ecx, ecx
            0x74, 0x06,                                                  // B2 je none
            0xFF, 0x15, 0x56, 0xFF, 0xFF, 0xFF,                          // B4 call [SetChoice]
            0x33, 0xC0,                                                  // BA none: xor eax, eax
            0x48, 0x83, 0xC4, 0x28,                                      // BC return: add rsp, 28h
            0x5E,                                                        // C0 pop rsi
            0x5B,                                                        // C1 pop rbx
            0xC3,                                                        // C2 ret
        ];
        ReadOnlySpan<byte> unwind =
        [
            0x01, 0x06, 0x03, 0x00, // version 1, 6 bytes of prolog, 3 codes
            0x06, 0x42,             // sub rsp, 28h
            0x02, 0x60,             // push rsi
            0x01, 0x30,             // push rbx
            0x00, 0x00,
        ];

        const int functionTable = 0x30;
        const int unwindInfo = 0x3C;
        const int codeStart = 0x50;
        var memory = AllocateNear(_versusMenuCall, codeStart + code.Length);
        if (memory == 0)
        {
            Logger.Warning($"Could not allocate the match end function: {nameof(BattleSetup.OnCompleted)} will not run.");
            return;
        }

        code.CopyTo(new Span<byte>((void*)(memory + codeStart), code.Length));
        unwind.CopyTo(new Span<byte>((void*)(memory + unwindInfo), unwind.Length));
        var function = (uint*)(memory + functionTable);
        function[0] = codeStart;
        function[1] = (uint)(codeStart + code.Length);
        function[2] = unwindInfo;
        if (!RtlAddFunctionTable((nint)function, 1, (ulong)memory))
        {
            Logger.Warning($"Could not register the match end function: {nameof(BattleSetup.OnCompleted)} will not run.");
            return;
        }

        _battleRules = (delegate* unmanaged<GameContext*, nint>)rules;
        _afterBattleChoice = (delegate* unmanaged<nint, int>)getChoice;
        _matchEndOffset = (int)(memory + codeStart - (_versusMenuCall + 5));
        _matchEnd = (MatchEndState*)memory;
        *_matchEnd = new MatchEndState { Wait = wait, SetChoice = setChoice, Rematch = rematch };
    }

    /// <summary>Executable memory that a 32-bit call at the address can reach; 0 when there is none.</summary>
    internal static nint AllocateNear(nint address, int size)
    {
        const long granularity = 0x10000;
        const long reach = 0x7FF00000;
        for (var distance = granularity; distance < reach; distance += granularity)
        {
            var below = (address & ~(nint)(granularity - 1)) - (nint)distance;
            if (below <= 0)
            {
                break;
            }

            var memory = VirtualAlloc(below, (nuint)size, 0x3000, PageExecuteReadWrite);
            if (memory != 0)
            {
                return memory;
            }
        }

        return 0;
    }

    [DllImport("kernel32.dll")]
    private static extern nint VirtualAlloc(nint address, nuint size, uint type, uint protect);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool RtlAddFunctionTable(nint functionTable, uint count, ulong baseAddress);

    private void OnSetPauseMenuType(nint menu, int menuType)
    {
        if (menuType is PauseMenuVersus or PauseMenuVersusCpu && _versusMenuCall != 0 && WantsArcadeMenus)
        {
            menuType = PauseMenuArcade;
        }

        _pauseMenuTypeHook!.Original(menu, menuType);
        _livePauseMenu = (PauseMenuObject*)menu; // this runs in a fiber, so the rest waits for the scene update
    }

    /// <summary>The lose menu sets up Arcade's opponent again after a difficulty change, which would break a Versus
    /// match.</summary>
    private byte OnSetUpArcadeOpponent(nint arcade) =>
        WantsArcadeMenus ? (byte)0 : _arcadeOpponentHook!.Original(arcade);

    private void OnCreateHud(nint hud)
    {
        _createHudHook!.Original(hud);
        _newHudWidget = ((BattleHud*)hud)->Widget;
    }

    /// <summary>Each scene update: sets the stage text on a HUD that was just created.</summary>
    private void UpdateStageText()
    {
        if (_newHudWidget == 0)
        {
            return;
        }

        var weak = _newHudWidget;
        _newHudWidget = 0;
        if (_session?.Current is not ModeStep.Battle { Setup.StageText: { Entries.Count: > 0 } text })
        {
            return;
        }

        var widget = (BattleHudWidget*)_weakGet((nint)(&weak));
        if (widget == null)
        {
            return;
        }

        // A new ID each time, so that nothing keeps showing an earlier text.
        var current = new StageText(++_stageTextId, text);
        _stageText = current;
        var textId = $"{StageTextIdPrefix}{current.Id}";
        fixed (char* data = textId)
        {
            // The game copies the string.
            var length = textId.Length + 1; // with the terminator
            var value = new FString { Chars = new TArray<char> { Data = data, Num = length, Max = length } };
            widget->SetStage(&value);
        }
    }

    private void InstallHudParts()
    {
        var buttonHelp = BattleUiChecks.Addresses.ShouldHideButtonHelp.Value;
        if (buttonHelp == 0)
        {
            Logger.Warning($"No button help check on this game version: {nameof(BattleSetup.HideButtonHelp)} has no effect.");
        }
        else
        {
            _buttonHelpHook = new Hook<ShouldHideButtonHelpFn>((nint)buttonHelp, OnShouldHideButtonHelp);
            _buttonHelpHook.Enable();
        }

        var version = BattleHudWidget.Addresses.SetVersionVisibility.Value;
        if (version == 0)
        {
            Logger.Warning($"No version text function on this game version: {nameof(BattleSetup.HideVersionInfo)} has no effect.");
        }
        else
        {
            _versionHook = new Hook<SetVersionVisibilityFn>((nint)version, OnSetVersionVisibility);
            _versionHook.Enable();
        }

        if (GameContext.Addresses.GetBattleHub.Value == 0)
        {
            Logger.Warning($"No battle event hub on this game version: {nameof(BattleSetup.HideBattleStatus)} has no effect.");
        }
    }

    /// <summary>In a custom mode's match the player's "Hide Button Help During Matches" only counts with
    /// <see cref="BattleSetup.TournamentModeEnabled"/>.</summary>
    private byte OnShouldHideButtonHelp()
    {
        var hide = _buttonHelpHook!.Original();
        if (CurrentSetup is not { } setup)
        {
            return hide;
        }

        return (byte)(setup.HideButtonHelp || (setup.TournamentModeEnabled && hide != 0) ? 1 : 0);
    }

    /// <summary>The same for "Hide Version Info In Battle".</summary>
    private void OnSetVersionVisibility(nint widget, byte visible)
    {
        if (CurrentSetup is { } setup)
        {
            var hide = setup.HideVersionInfo || (setup.TournamentModeEnabled && visible == 0);
            visible = (byte)(hide ? 0 : 1);
        }

        _versionHook!.Original(widget, visible);
    }

    /// <summary>Each scene update: keeps the in-battle status display from getting events while the match wants it hidden,
    /// and gives it back its switch afterwards.</summary>
    private void UpdateBattleStatus(GameSequence* sequence)
    {
        if (GameContext.Addresses.GetBattleHub.Value == 0)
        {
            return;
        }

        var context = GameContext.Instance();
        var hub = context == null ? null : context->GetBattleHub();
        var status = hub == null ? null : hub->Status;
        var wanted = sequence->CurrentScene == SceneId.Battle && CurrentSetup is { HideBattleStatus: true };
        if (_hiddenStatus != null && (!wanted || status != _hiddenStatus))
        {
            if (status == _hiddenStatus)
            {
                status->IsEnabled = _statusWasEnabled;
            }

            _hiddenStatus = null;
        }

        if (!wanted || status == null)
        {
            return;
        }

        if (_hiddenStatus == null)
        {
            _hiddenStatus = status;
            _statusWasEnabled = status->IsEnabled;
        }

        status->IsEnabled = false;
    }

    /// <summary>Arcade's lose menu can change the difficulty before the player continues. The level set for the CPU wins
    /// over the game's difficulty, so move it along: in the settings, and in the running match that is retried.</summary>
    private static void FollowDifficulty(ModeSession session)
    {
        var context = GameContext.Instance();
        var settings = MatchSettings.Instance();
        var players = PlayerInfoList.Instance();
        if (context == null || context->Arcade == null || settings == null || players == null)
        {
            return;
        }

        var difficulty = Math.Clamp(context->Arcade->Difficulty, 0, 2);
        var opponent = players->Find(OpponentSlot);
        if (difficulty == session.Difficulty || opponent == null)
        {
            return;
        }

        var side = (byte)(opponent->Side == 1 ? 1 : 0);
        var change = (difficulty - session.Difficulty) * LevelsPerDifficulty;
        var level = Math.Clamp(settings->Players[side].CpuLevel + change, 0, 4);
        settings->SetCpuLevel(side, level);

        var manager = PlayerManager.Instance();
        var player = manager == null ? null : manager->GetPlayer(side);
        if (player != null)
        {
            *Player.GetCpuLevel(player) = level;
        }

        session.Difficulty = difficulty;
        Logger.Info($"Game flow: the player changed the difficulty to {(ModeDifficulty)difficulty}, CPU level {level}.");
    }
}
