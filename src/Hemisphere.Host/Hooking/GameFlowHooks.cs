using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.GameModes;
using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Flow;
using PolarisStructs.Tekken.Match;
using Reloaded.Hooks.Definitions.X64;
using GameMode = Hemisphere.Data.GameMode;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Host-wide side of <see cref="IGame"/>, on the game's sequence system (see PolarisStructs.Tekken.Flow).
/// <para>
/// Every game mode is a sequence that owns its screens (scenes). Each frame the sequence manager calls the current
/// sequence's update, which runs the current scene through <see cref="GameSequence.UpdateScene"/>. That function is
/// hooked to report the current mode and screen, and to apply a pending request on the game thread.
/// </para>
/// <para>
/// Opening character select follows the game's own path from the main menu's items: the menu controller is given
/// the choice from <see cref="CharacterSelectOptions"/> (<see cref="MainMenuHooks.TryDecide"/>), so the menu plays
/// its exit, the main menu scene asks for the mode, and the mode runs its usual screens (in Versus, side select first
/// for Player vs CPU, then character select). Jumping into a mode from outside that path skipped the menu's exit and
/// left its widgets and text behind, so requests are only taken on the main menu for now.
/// </para>
/// <para>
/// <see cref="CharacterSelectOptions.DisableSideSelect"/> hooks the change to side select (+5CFF2B0). Versus Player vs
/// CPU calls it twice: when it starts, and when character select is left with Back while 2P is the CPU and 1P isn't
/// (the same check also sets <see cref="CharacterSelectController.BackReturnsToSideSelect"/>, which lets 1P
/// pick for the CPU). In a Versus started with the skip, the first becomes the change to character select, and the
/// second becomes what Player vs Player does there: a change to the main menu. The sides are set as side select
/// would on the mode's first update, since its start runs the versus player setup again (+5D5BF90, 1P on the left).
/// </para>
/// <para>
/// Character select's back confirmation (+5E432F0) runs the same check to pick its question: "chasel_msg_037"
/// (return to side selection) when 2P is the CPU and 1P isn't, else "chasel_msg_036" (return to the main menu), the
/// question Player vs Player asks. While a skipped Versus runs, the jump to the side selection question is patched
/// out (<see cref="BackPromptCheck"/>). <see cref="CharacterSelectController.BackReturnsToSideSelect"/> is left as
/// the game sets it: character select also uses it to hand 1P the CPU's pick, and clearing it left the screen
/// waiting for a second player.
/// </para>
/// Layouts are from static analysis of the game build with PE timestamp 1794591136.
/// </summary>
internal sealed unsafe partial class GameFlowHooks
{
    // Main menu item modes (ItemDef +0) and parameters (+4) of the items that open character select. The main menu
    // scene turns them into game modes: Versus 6 -> 0x1A/0x1B/0x1C, Tekken Ball 0x24 -> 0x22/0x23, Practice 7 -> 0x1E.
    private const int MenuVersus = 6;
    private const int MenuTekkenBall = 0x24;
    private const int MenuPractice = 7;

    // Arena, for a battle that names no stage.
    private const int DefaultStageId = 0;

    /// <summary>In the back confirmation: <c>cmp [rax+0xC], ebp ; je side_select_question</c> (2P's control type is
    /// the CPU), then the controller's +0x49 / +0x4A tests. The <c>je</c> (2 bytes at +3) is replaced with NOPs
    /// while side select is skipped.</summary>
    private const string BackPromptCheck = "39 68 0C 74 53 41 80 7E 49 00 74 0E 41 80 7E 4A 00";
    private const int BackPromptJumpOffset = 3;
    private static readonly byte[] BackPromptJump = [0x74, 0x53];
    private static readonly byte[] BackPromptNoJump = [0x90, 0x90];

    [Function(CallingConventions.Microsoft)]
    public delegate void UpdateSceneFn(nint sequence, nint control);

    [Function(CallingConventions.Microsoft)]
    public delegate void ChangeSceneFn(nint sequence, PolarisStructs.Tekken.Flow.GameMode* mode);

    [Function(CallingConventions.Microsoft)]
    public delegate void OpenSceneFn(nint sequence);

    private sealed class Request(CharacterSelectOptions options, IPluginLog log)
    {
        public CharacterSelectOptions Options { get; } = options;
        public IPluginLog Log { get; } = log;
        public TaskCompletionSource<bool> Completion { get; } = new();
    }

    private sealed class BattleRequest(BattleOptions options, IPluginLog log)
    {
        public BattleOptions Options { get; } = options;
        public IPluginLog Log { get; } = log;
        public TaskCompletionSource<bool> Completion { get; } = new();
    }

    private readonly Lock _gate = new();
    private Request? _pending;
    private BattleRequest? _pendingBattle;
    private Hook<UpdateSceneFn>? _hook;
    private Hook<ChangeSceneFn>? _sideSelectHook;
    private Hook<ChangeSceneFn>? _characterSelectHook;
    private Hook<OpenSceneFn>? _practiceSideSelectHook;

    // CreateBattle with a mode switch: armed when the switch is requested. When the mode starts it opens
    // the loading screen in place of its first screen, and the match is filled in on the sequence's first update
    // (its start runs the player setup again after the constructor). Game thread only.
    private BattleRequest? _armedBattle;
    private PolarisStructs.Tekken.Flow.GameMode _armedBattleMode;
    private PolarisStructs.Tekken.Flow.GameMode _armedBattleFrom;
    private nint _battleSequence;

    // Skip side select: armed when the main menu is given a Versus Player vs CPU choice with the skip; the Versus
    // sequence that then starts is remembered until another mode runs. Game thread only.
    private PlayerSide? _armedSide;
    private nint _skipSequence;
    private nint _lastControl;
    private PlayerSide? _pendingSide;
    private nint _backPromptJump;
    private bool _backPromptPatched;
    private Framework.Framework? _framework;
    private MainMenuHooks? _mainMenu;
    private GameData? _gameData;
    private SceneId _lastScene;
    private delegate* unmanaged<int*> _onlineMatchState;

    // Online sequences (GameSequence.Mode) and the spectating scene; see TrackOnline.
    private const int ModeWatching = 0x0E;
    private const int ModePlayerMatchRoom = 0x12;
    private const int ModeOnlineMatch = 0x13;
    private const int ModePlayerMatch = 0x14;
    private const int ModeOnlineMatchFromPractice = 0x17;
    private const uint SceneWatchingBattle = 0x0FC8A48B;

    // Second int of the online match state: how matching started (2 normal, 3 group matching in the lobby).
    private const int MatchStartGroup = 3;

    // A match made here wrote the health settings.
    private bool _healthWritten;

    public bool IsInstalled { get; private set; }

    public int CurrentMode { get; private set; }

    public GameScreen CurrentScreen { get; private set; }

    /// <summary>Raised on the game thread (from the framework queue, outside the game's fibers).</summary>
    public event Action<GameScreen>? ScreenChanged;

    public OnlineState Online { get; private set; }

    /// <summary>Raised on the game thread (from the framework queue, outside the game's fibers).</summary>
    public event Action<OnlineState>? OnlineStateChanged;

    public void Install(Framework.Framework framework, MainMenuHooks mainMenu, GameData gameData, WidgetStore widgets, SigScanner scanner, GameAddresses addresses)
    {
        if (scanner.TryScan(BackPromptCheck, out var check))
        {
            _backPromptJump = check + BackPromptJumpOffset;
        }
        else
        {
            Logger.Warning("No character select back prompt check on this game version: with SkipSideSelect the "
                + "prompt will still ask to return to side selection.");
        }

        _framework = framework;
        _gameData = gameData;
        _mainMenu = mainMenu;
        _widgets = widgets;
        if (addresses.TryGet(GameAddress.OnlineMatchState, out var onlineMatchState))
        {
            _onlineMatchState = (delegate* unmanaged<int*>)onlineMatchState;
        }
        else
        {
            Logger.Warning("No online match state on this game version: IGame.OnlineMatch reports Ranked, Quick "
                + "and Group matches as Other.");
        }

        var updateScene = GameSequence.Addresses.UpdateScene.Value;
        if (updateScene == 0)
        {
            Logger.Warning("No sequence scene update on this game version: IGame will not work.");
            return;
        }

        _hook = new Hook<UpdateSceneFn>((nint)updateScene, OnUpdateScene);
        _hook.Enable();
        IsInstalled = true;

        var sideSelect = GameSequence.Addresses.ChangeToSideSelect.Value;
        if (sideSelect == 0)
        {
            Logger.Warning("No side select change on this game version: SkipSideSelect will not work.");
        }
        else
        {
            _sideSelectHook = new Hook<ChangeSceneFn>((nint)sideSelect, OnChangeToSideSelect);
            _sideSelectHook.Enable();
        }

        var characterSelect = GameSequence.Addresses.ChangeToCharacterSelect.Value;
        if (characterSelect == 0)
        {
            Logger.Warning("No character select change on this game version: CreateBattle cannot switch modes.");
        }
        else
        {
            _characterSelectHook = new Hook<ChangeSceneFn>((nint)characterSelect, OnChangeToCharacterSelect);
            _characterSelectHook.Enable();
        }

        var practiceSideSelect = PracticeSequence.Addresses.OpenSideSelect.Value;
        if (practiceSideSelect == 0 || PracticeSequence.Addresses.OpenMakuai.Value == 0)
        {
            Logger.Warning("No Practice screen changes on this game version: CreateBattle cannot start Practice.");
        }
        else
        {
            _practiceSideSelectHook = new Hook<OpenSceneFn>((nint)practiceSideSelect, OnPracticeSideSelect);
            _practiceSideSelectHook.Enable();
        }

        InstallBattleUi(mainMenu, scanner, addresses);
        Logger.Info("Game flow hook installed.");
    }

    public Task<bool> OpenCharacterSelect(CharacterSelectOptions options, IPluginLog log)
    {
        var request = new Request(options, log);
        if (!IsInstalled || _mainMenu?.IsInstalled != true)
        {
            log.Warning("The game flow is not available on this game version; character select was not opened.");
            return Task.FromResult(false);
        }

        Request? replaced;
        lock (_gate)
        {
            replaced = _pending;
            _pending = request;
        }

        if (replaced is not null)
        {
            replaced.Log.Warning("A character select request was replaced by a newer one.");
            Complete(replaced, false);
        }

        return request.Completion.Task;
    }

    /// <summary>The main menu item (mode, parameter) for these options; null when the mode has no such type.</summary>
    private static (int Mode, int Param)? ToMenuChoice(CharacterSelectOptions options)
        => ToMenuChoice(options.Mode, options.Type);

    private static (int Mode, int Param)? ToMenuChoice(GameMode mode, VersusType type) => mode switch
    {
        GameMode.Versus => type switch
        {
            VersusType.PlayerVsPlayer => (MenuVersus, 1),
            VersusType.PlayerVsCpu => (MenuVersus, 2),
            VersusType.CpuVsCpu => (MenuVersus, 3),
            _ => null,
        },
        GameMode.TekkenBall => type switch
        {
            VersusType.PlayerVsPlayer => (MenuTekkenBall, 1),
            VersusType.PlayerVsCpu => (MenuTekkenBall, 2),
            _ => null,
        },
        GameMode.Practice => (MenuPractice, 0),
        _ => null,
    };

    /// <summary>The game mode the main menu starts for a mode and type; null when the mode has no such type.</summary>
    private static PolarisStructs.Tekken.Flow.GameMode? ToGameMode(GameMode mode, VersusType type) => (mode, type) switch
    {
        (GameMode.Versus, VersusType.PlayerVsPlayer) => PolarisStructs.Tekken.Flow.GameMode.VersusPlayerVsPlayer,
        (GameMode.Versus, VersusType.PlayerVsCpu) => PolarisStructs.Tekken.Flow.GameMode.VersusPlayerVsCpu,
        (GameMode.Versus, VersusType.CpuVsCpu) => PolarisStructs.Tekken.Flow.GameMode.VersusCpuVsCpu,
        (GameMode.TekkenBall, VersusType.PlayerVsPlayer) => PolarisStructs.Tekken.Flow.GameMode.TekkenBallPlayerVsPlayer,
        (GameMode.TekkenBall, VersusType.PlayerVsCpu) => PolarisStructs.Tekken.Flow.GameMode.TekkenBallPlayerVsCpu,
        (GameMode.Practice, _) => PolarisStructs.Tekken.Flow.GameMode.Practice,
        _ => null,
    };

    /// <summary>The kind of mode a game mode is; null for modes CreateBattle doesn't know.</summary>
    private static GameMode? ToSelectMode(PolarisStructs.Tekken.Flow.GameMode mode) => mode switch
    {
        PolarisStructs.Tekken.Flow.GameMode.VersusPlayerVsPlayer or PolarisStructs.Tekken.Flow.GameMode.VersusPlayerVsCpu or PolarisStructs.Tekken.Flow.GameMode.VersusCpuVsCpu
            => GameMode.Versus,
        PolarisStructs.Tekken.Flow.GameMode.TekkenBallPlayerVsPlayer or PolarisStructs.Tekken.Flow.GameMode.TekkenBallPlayerVsCpu => GameMode.TekkenBall,
        PolarisStructs.Tekken.Flow.GameMode.Practice => GameMode.Practice,
        _ => null,
    };

    public Task<bool> CreateBattle(BattleOptions options, IPluginLog log)
    {
        var request = new BattleRequest(options, log);
        if (!IsInstalled)
        {
            log.Warning("The game flow is not available on this game version; the battle was not created.");
            return Task.FromResult(false);
        }

        BattleRequest? replaced;
        lock (_gate)
        {
            replaced = _pendingBattle;
            _pendingBattle = request;
        }

        if (replaced is not null)
        {
            replaced.Log.Warning("A battle request was replaced by a newer one.");
            Complete(replaced.Completion, false);
        }

        return request.Completion.Task;
    }

    private void Complete(Request request, bool result) => Complete(request.Completion, result);

    private void Complete(TaskCompletionSource<bool> completion, bool result)
    {
        // Continuations run from the framework queue, outside the game's fibers.
        if (_framework is null)
        {
            completion.TrySetResult(result);
        }
        else
        {
            _ = _framework.RunOnGameThread(() => completion.TrySetResult(result));
        }
    }

    private void OnUpdateScene(nint sequence, nint control)
    {
        _lastControl = control;
        if (_pendingSide is { } side && sequence != 0)
        {
            ApplyPendingSide(sequence, side);
        }

        if (_armedBattle is not null && sequence != 0)
        {
            StartArmedBattle((GameSequence*)sequence);
        }

        if (!SkipForHold(sequence, control) && !SkipForSession(sequence, control))
        {
            _hook!.Original(sequence, control);
        }

        try
        {
            if (sequence != 0)
            {
                UpdateSessionAfter((GameSequence*)sequence, (SequenceControl*)control);
                UpdateBattleMenus((GameSequence*)sequence);
                if (_isVideoDialogOpen)
                {
                    UpdatePostMenu();
                }

                UpdatePauseMenu((GameSequence*)sequence);
                UpdateStageText();
                UpdateBattleStatus((GameSequence*)sequence);
                Track((GameSequence*)sequence);
                KeepSkipState((GameSequence*)sequence);
                Apply((GameSequence*)sequence);
                KeepArmedBattle((GameSequence*)sequence);
                ApplyBattle((GameSequence*)sequence, control);
            }
        }
        catch (Exception ex)
        {
            // Never let an exception unwind into the game.
            Logger.Error("Game flow update failed.", ex);
        }
    }

    /// <summary>Asked before each scene update with the scene's ID: true keeps the scene from running this frame. Runs inside the
    /// game's sequence update, so it must be quick and not throw.</summary>
    public Func<uint, bool>? HoldScene { get; set; }

    private bool SkipForHold(nint sequence, nint control)
    {
        if (HoldScene is not { } hold || sequence == 0 || control == 0 || !hold((uint)((GameSequence*)sequence)->CurrentScene))
        {
            return false;
        }

        // What the skipped update would have done for the sequence: no result, and the task context for a scene change.
        ((SequenceControl*)control)->SceneResult = 0;
        ((GameSequence*)sequence)->TaskContext = ((SequenceControl*)control)->TaskContext;
        return true;
    }

    private bool SkipForSession(nint sequence, nint control)
    {
        try
        {
            return sequence != 0 && control != 0
                && UpdateSessionBefore((GameSequence*)sequence, (SequenceControl*)control);
        }
        catch (Exception ex)
        {
            Logger.Error("Custom mode update failed.", ex);
            if (_session is { } session)
            {
                LeaveToMainMenu((SequenceControl*)control);
                EndSession(session, "error");
            }

            return true;
        }
    }

    private void OnChangeToCharacterSelect(nint sequence, PolarisStructs.Tekken.Flow.GameMode* mode)
    {
        try
        {
            if (OpenArmedBattle((GameSequence*)sequence, mode))
            {
                return;
            }

            if (_session is { } session && session.Sequence == sequence)
            {
                OpenSinglePickSelect(sequence);
                return;
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Starting the battle's mode failed.", ex);
        }

        _characterSelectHook!.Original(sequence, mode);
    }

    private void OnPracticeSideSelect(nint sequence)
    {
        try
        {
            if (OpenArmedBattle((GameSequence*)sequence, null))
            {
                return;
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Starting the battle's mode failed.", ex);
        }

        _practiceSideSelectHook!.Original(sequence);
    }

    /// <summary>When the armed mode opens its first screen (in its constructor or start): opens the loading screen in place of the first screen.</summary>
    private bool OpenArmedBattle(GameSequence* sequence, PolarisStructs.Tekken.Flow.GameMode* mode)
    {
        if (_armedBattle is null || _battleSequence != 0 || sequence == null || sequence->Mode != _armedBattleMode)
        {
            return false;
        }

        _battleSequence = (nint)sequence;
        OpenLoading(sequence);
        return true;
    }

    /// <summary>Fills in the armed match on its sequence's first update, before the loading screen's first one.</summary>
    private void StartArmedBattle(GameSequence* sequence)
    {
        if (_armedBattle is not { } request)
        {
            return;
        }

        // Practice opens the loading screen by itself when it is set to start with the last picks.
        var opened = (nint)sequence == _battleSequence
            || (_battleSequence == 0 && sequence->Mode == _armedBattleMode && sequence->CurrentScene == SceneId.Makuai);
        if (!opened)
        {
            return;
        }

        _armedBattle = null;
        _battleSequence = 0;
        var started = false;
        try
        {
            started = FillBattle(request.Options, request.Log, sequence->Mode);
            if (started)
            {
                PrepareLoading(sequence, request.Options);
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Filling in the battle failed.", ex);
        }

        Complete(request.Completion, started);
    }

    /// <summary>Gives up on an armed battle when the game went to another mode, or the armed mode runs without
    /// having opened the loading screen.</summary>
    private void KeepArmedBattle(GameSequence* sequence)
    {
        if (_armedBattle is not { } request || sequence->Mode == _armedBattleFrom || _battleSequence != 0)
        {
            return;
        }

        _armedBattle = null;
        _battleSequence = 0;
        request.Log.Warning("The game did not start the battle's mode as expected; the battle was not created.");
        Complete(request.Completion, false);
    }

    private void OnChangeToSideSelect(nint sequence, PolarisStructs.Tekken.Flow.GameMode* mode)
    {
        try
        {
            if (OpenArmedBattle((GameSequence*)sequence, mode) || OpenFirstStep((GameSequence*)sequence))
            {
                return;
            }

            if (sequence != 0 && ((GameSequence*)sequence)->Mode == PolarisStructs.Tekken.Flow.GameMode.VersusPlayerVsCpu)
            {
                if (_armedSide is { } side)
                {
                    _armedSide = null;
                    _skipSequence = sequence;
                    SetBackPromptPatch(true);
                    // The sequence's start (after this constructor call) runs the versus player setup again,
                    // which puts 1P back on the left; the side is applied on its first update instead.
                    _pendingSide = side;

                    Logger.Info($"Game flow: skipping side select, 1P on the {side} side.");
                    ((GameSequence*)sequence)->ChangeToCharacterSelect(mode);
                    return;
                }

                if (sequence == _skipSequence && _lastControl != 0)
                {
                    // Back from character select: Player vs Player goes to the main menu here.
                    var control = (SequenceControl*)_lastControl;
                    LeaveToMainMenu(control);
                    Logger.Info("Game flow: back from character select to the main menu (side select skipped).");
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Skipping side select failed.", ex);
        }

        _sideSelectHook!.Original(sequence, mode);
    }

    /// <summary>
    /// Applies a <see cref="CreateBattle"/> request: the steps character select and stage select take on decide, then
    /// the change the mode makes when its selection screens are done. The selection screens normally preload the picks, so the
    /// loading screen is told to load everything again (<see cref="MakuaiScene.ReloadAll"/>, as Arcade does).
    /// </summary>
    private void ApplyBattle(GameSequence* sequence, nint control)
    {
        BattleRequest? request;
        lock (_gate)
        {
            request = _pendingBattle;
            _pendingBattle = null;
        }

        if (request is null)
        {
            return;
        }

        if (_session is { } session)
        {
            request.Log.Warning($"The battle was not created: custom mode '{session.Id}' is running.");
            Complete(request.Completion, false);
            return;
        }

        var mode = sequence->Mode;
        var scene = sequence->CurrentScene;
        var onMenu = mode == PolarisStructs.Tekken.Flow.GameMode.MainMenu && scene == SceneId.MainMenu;
        var running = ToSelectMode(mode);
        if (!onMenu && (running is null || scene is not (SceneId.CharacterSelect or SceneId.StageSelect)))
        {
            request.Log.Warning("A battle can only be created on the main menu, or on character select or stage "
                + "select in Versus, Tekken Ball or Practice, for now.");
            Complete(request.Completion, false);
            return;
        }

        var selectMode = request.Options.Mode ?? running ?? GameMode.Versus;
        var type = request.Options.Type ?? VersusType.PlayerVsCpu;
        var target = request.Options.Type is null && selectMode == running ? mode : ToGameMode(selectMode, type);
        if (target is null)
        {
            request.Log.Warning($"{selectMode} has no {type} type; the battle was not created.");
            Complete(request.Completion, false);
            return;
        }

        if (target != mode)
        {
            SwitchModeForBattle(request, mode, target.Value, ToMenuChoice(selectMode, type),
                (SequenceControl*)control);
            return;
        }

        if (!FillBattle(request.Options, request.Log, mode))
        {
            Complete(request.Completion, false);
            return;
        }

        OpenLoading(sequence);
        PrepareLoading(sequence, request.Options);
        Complete(request.Completion, true);
    }

    /// <summary>Asks the game for the battle's mode: through the main menu's own choice, or from another mode's
    /// selection screens through the sequence control. The match is filled in once that mode starts.</summary>
    private void SwitchModeForBattle(BattleRequest request, PolarisStructs.Tekken.Flow.GameMode from, PolarisStructs.Tekken.Flow.GameMode target,
        (int Mode, int Param)? menuChoice, SequenceControl* control)
    {
        if (target == PolarisStructs.Tekken.Flow.GameMode.Practice && from != PolarisStructs.Tekken.Flow.GameMode.MainMenu)
        {
            // Practice takes the mode it returns to from the main menu's start.
            request.Log.Warning("Practice can only be started from the main menu; the battle was not created.");
            Complete(request.Completion, false);
            return;
        }

        var ready = target == PolarisStructs.Tekken.Flow.GameMode.Practice
            ? _practiceSideSelectHook is not null
            : _characterSelectHook is not null && _sideSelectHook is not null;
        if (ready && from == PolarisStructs.Tekken.Flow.GameMode.MainMenu)
        {
            ready = menuChoice is { } choice && _mainMenu?.IsInstalled == true
                && _mainMenu.TryDecide(choice.Mode, choice.Param, false);
        }
        else if (ready)
        {
            ready = control != null && !control->ChangeMode;
            if (ready)
            {
                control->NextMode = target;
                control->RecreateSequence = true;
                control->ChangeMode = true;
            }
        }

        if (!ready)
        {
            request.Log.Warning("The game could not switch to the battle's mode; the battle was not created.");
            Complete(request.Completion, false);
            return;
        }

        if (_armedBattle is { } replaced)
        {
            replaced.Log.Warning("A battle request was replaced by a newer one.");
            Complete(replaced.Completion, false);
        }

        _armedBattle = request;
        _armedBattleMode = target;
        _armedBattleFrom = from;
        _battleSequence = 0;
        Logger.Info($"Game flow: switching to {target} for a battle.");
    }

    /// <summary>Changes to the loading screen the way the sequence's mode does.</summary>
    private static void OpenLoading(GameSequence* sequence)
    {
        var mode = sequence->Mode;
        if (mode == PolarisStructs.Tekken.Flow.GameMode.Practice)
        {
            ((PracticeSequence*)sequence)->OpenMakuai();
        }
        else
        {
            sequence->ChangeToMakuai(&mode);
        }
    }

    /// <summary>The rest of the change to the loading screen: the mode's rules, and loading everything again.</summary>
    private void PrepareLoading(GameSequence* sequence, BattleOptions options)
    {
        var mode = ToSelectMode(sequence->Mode);
        switch (mode)
        {
            case GameMode.Versus:
                sequence->PrepareVersusMatch();
                break;

            case GameMode.TekkenBall:
                // Also sets the mode's own stage.
                var work = ((TekkenBallSequence*)sequence)->Work;
                if (work != null && work->Players != null)
                {
                    work->Players->PrepareMatch();
                }

                break;

            case GameMode.Practice:
                // The match type is already set when the mode starts.
                MatchSettings.Instance()->Unk2B0 = 0;
                MatchSettings.Instance()->IsReverse = false;
                break;
        }

        // The mode's rules above put the player's own round count there, or that of "Fixed Rules", which a custom mode's match
        // keeps.
        var hasFixedRules = _session is not null
            && MatchSettings.Instance()->TournamentFlags.HasFlag(MatchTournamentFlags.FixedRules);
        if (options.RoundCount is { } rounds && !hasFixedRules && mode is GameMode.Versus or GameMode.TekkenBall)
        {
            MatchSettings.Instance()->RoundsToWin = Math.Clamp(rounds, 1, MatchSettings.MaxRoundsToWin);
        }

        // After the mode's rules: Tekken Ball's write the health too.
        var side1 = options.Player1Side == PlayerSide.P2 ? 1 : 0;
        SetHealth(side1, options.Player1);
        SetHealth(1 - side1, options.Player2);
        _healthWritten = true;

        var makuai = (MakuaiScene*)sequence->FindScene(SceneId.Makuai);
        if (makuai != null)
        {
            makuai->ReloadAll = true;
        }
    }

    /// <summary>Writes a player's health settings. Always, because Versus never does: what the last match had would stay.</summary>
    private static void SetHealth(int side, BattleFighter? fighter)
    {
        var player = (MatchPlayerSetup*)Unsafe.AsPointer(ref MatchSettings.Instance()->Players[side]);
        var max = Math.Clamp(fighter?.MaxHealth ?? MatchPlayerSetup.DefaultMaxHealth, 1, MaxHealthLimit);
        player->MaxHealth = max;
        player->MaxHealth2 = max;
        var start = fighter?.StartHealth ?? 100;
        player->StartHealthPercent = float.IsNaN(start) ? 100 : Math.Clamp(start, 1, 100);
    }

    /// <summary>Back on a menu or selection screen: the next match is the game's own, with normal health.</summary>
    private void RestoreHealth(SceneId scene)
    {
        if (!_healthWritten || ToScreen(scene) is GameScreen.Loading or GameScreen.Battle or GameScreen.Other
            || MatchSettings.Instance() == null)
        {
            return;
        }

        _healthWritten = false;
        SetHealth(0, null);
        SetHealth(1, null);
    }

    /// <summary>Writes the request into the player slots and match settings; false when they don't exist.</summary>
    private static bool FillBattle(BattleOptions options, IPluginLog log, PolarisStructs.Tekken.Flow.GameMode mode)
    {
        var players = PlayerInfoList.Instance();
        var settings = MatchSettings.Instance();
        if (players == null || settings == null)
        {
            log.Warning("The player slots or match settings are not available; the battle was not created.");
            return false;
        }

        var user = players->FindOrCreate(1);
        var opponent = players->FindOrCreate(mode == PolarisStructs.Tekken.Flow.GameMode.Practice ? 0 : 2);
        if (user == null || opponent == null || user->Selection == null || opponent->Selection == null)
        {
            log.Warning("The player slots are not set up; the battle was not created.");
            return false;
        }

        var side1 = (byte)(options.Player1Side == PlayerSide.P2 ? 1 : 0);
        var side2 = (byte)(1 - side1);
        SetPlayer(user, settings, options.Player1, side1);
        SetPlayer(opponent, settings, options.Player2, side2);

        var stageId = options.Stage?.Id ?? DefaultStageId;
        user->StageId = stageId;
        opponent->StageId = stageId;
        user->AllowRandomSide = false;
        user->Selection->SideSelectChoice = side1;
        settings->SetStageId(stageId);
        settings->SetLocalSide(side1);

        if (ToSelectMode(mode) == GameMode.TekkenBall)
        {
            // Character select writes these two for Tekken Ball only.
            if (settings->TekkenBallId is 0 or -1)
            {
                settings->TekkenBallId = MatchSettings.DefaultTekkenBallId;
            }

            if (options.BallDamage is { } damage)
            {
                settings->TekkenBallDamage = (byte)Math.Clamp(damage, 50, 250);
            }
            else if (settings->TekkenBallDamage < 50)
            {
                settings->TekkenBallDamage = 100;
            }
        }

        Logger.Info($"Game flow: {mode} battle filled in, fighters {options.Player1.Fighter} (1P, {options.Player1Side}) "
            + $"vs {options.Player2.Fighter}, stage {options.Stage?.Code ?? "Arena"}.");
        return true;
    }

    /// <summary>What character select writes for one pick: the player slot and the match settings of its side.</summary>
    private static void SetPlayer(PlayerInfo* player, MatchSettings* settings, BattleFighter fighter, byte side)
    {
        player->SetSide(side);
        player->SetFighter(fighter.Fighter.Id);
        player->Selection->CostumeType = fighter.CostumeType;
        player->Selection->CustomizeSlot = fighter.CustomizeSlot;
        settings->SetFighterId(side, fighter.Fighter.Id);
        settings->SetCostumeType(side, fighter.CostumeType);
        settings->SetCustomizeSlot(side, fighter.CustomizeSlot);

        var level = MatchPlayerSetup.NoCpuLevel;
        if (player->ControlType == (int)PlayerControlType.Cpu)
        {
            var current = settings->Players[side].CpuLevel;
            level = fighter.CpuLevel is { } wanted ? Math.Clamp(wanted, 0, 4) : current is >= 0 and <= 4 ? current : 2;
        }

        settings->SetCpuLevel(side, level);
    }

    /// <summary>Sets the sides as side select would, on the skipped Versus's first update (before its scene runs).</summary>
    private void ApplyPendingSide(nint sequence, PlayerSide side)
    {
        try
        {
            if (sequence != _skipSequence)
            {
                if (_skipSequence == 0)
                {
                    _pendingSide = null;
                }

                return;
            }

            _pendingSide = null;
            var players = PlayerInfoList.Instance();
            if (players != null)
            {
                players->SetLocalUserSide((byte)(side == PlayerSide.P2 ? 1 : 0));
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Setting the side failed.", ex);
        }
    }

    /// <summary>Drops the skip (and restores the back prompt) once another mode runs.</summary>
    private void KeepSkipState(GameSequence* sequence)
    {
        var mode = sequence->Mode;
        if (_armedSide is not null && mode != PolarisStructs.Tekken.Flow.GameMode.MainMenu && mode != PolarisStructs.Tekken.Flow.GameMode.VersusPlayerVsCpu)
        {
            _armedSide = null;
        }

        if (_skipSequence == 0)
        {
            return;
        }

        if ((nint)sequence != _skipSequence || mode != PolarisStructs.Tekken.Flow.GameMode.VersusPlayerVsCpu)
        {
            _skipSequence = 0;
            _pendingSide = null;
            SetBackPromptPatch(false);
        }
    }

    /// <summary>Patches the back confirmation's side select question out (or restores it). Game thread only.</summary>
    private void SetBackPromptPatch(bool patched)
    {
        if (_backPromptJump == 0 || _backPromptPatched == patched)
        {
            return;
        }

        var expected = patched ? BackPromptJump : BackPromptNoJump;
        var target = new Span<byte>((void*)_backPromptJump, 2);
        if (!target.SequenceEqual(expected))
        {
            Logger.Warning("The character select back prompt check has unexpected bytes; it was not patched.");
            _backPromptJump = 0;
            return;
        }

        if (!WriteCode(_backPromptJump, patched ? BackPromptNoJump : BackPromptJump))
        {
            Logger.Warning("Could not unprotect the character select back prompt check.");
            return;
        }

        _backPromptPatched = patched;
    }

    internal static bool WriteCode(nint address, ReadOnlySpan<byte> code)
    {
        var size = (nuint)code.Length;
        if (!VirtualProtect(address, size, PageExecuteReadWrite, out var old))
        {
            return false;
        }

        code.CopyTo(new Span<byte>((void*)address, code.Length));
        VirtualProtect(address, size, old, out _);
        FlushInstructionCache(GetCurrentProcess(), address, size);
        return true;
    }

    // Far below what the game's 28-bit fixed-point health can hold, also after its own scaling.
    private const int MaxHealthLimit = 1000;

    private const uint PageExecuteReadWrite = 0x40;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtect(nint address, nuint size, uint newProtect, out uint oldProtect);

    [DllImport("kernel32.dll")]
    private static extern bool FlushInstructionCache(nint process, nint address, nuint size);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    private void Track(GameSequence* sequence)
    {
        var mode = (int)sequence->Mode;
        var modeChanged = mode != CurrentMode;
        CurrentMode = mode;
        var scene = sequence->CurrentScene;
        if (modeChanged || scene != _lastScene)
        {
            TrackOnline(mode, scene);
        }

        if (scene == _lastScene)
        {
            return;
        }

        _lastScene = scene;
        RestoreHealth(scene);
        var screen = ToScreen(scene);
        if (screen == CurrentScreen)
        {
            return;
        }

        CurrentScreen = screen;
        Logger.Info($"Game flow: mode 0x{CurrentMode:X}, screen {screen} (scene 0x{(uint)scene:X8}).");
        _framework?.RunOnGameThread(() => ScreenChanged?.Invoke(screen));
    }

    /// <summary>
    /// Online matches run in sequences of their own (found from the sequence factory at +5D419E0 and the online lobby
    /// menu's mode changes at +5CD6E60, 3.03): <see cref="ModeOnlineMatch"/> for matches made in the lobby (Ranked,
    /// Quick, Group), <see cref="ModeOnlineMatchFromPractice"/> for matches found while waiting in Practice (its start at +5D35490 reads
    /// the same matching state), <see cref="ModePlayerMatchRoom"/> and <see cref="ModePlayerMatch"/> for Player Match, and
    /// <see cref="ModeWatching"/> for spectating (its sequence ends with WatchingEndScene). Ranked and Quick while
    /// waiting for a match run Practice (mode 0x1E) with the match type already set, so the type alone is not enough.
    /// </summary>
    private void TrackOnline(int mode, SceneId scene)
    {
        var match = mode switch
        {
            ModePlayerMatchRoom or ModePlayerMatch => OnlineMatchType.Player,
            ModeOnlineMatch or ModeOnlineMatchFromPractice => ReadMatchType(),
            _ => OnlineMatchType.None,
        };
        var state = new OnlineState(match, mode == ModeWatching || (uint)scene == SceneWatchingBattle);
        if (state == Online)
        {
            return;
        }

        Online = state;
        Logger.Info($"Online: {state.Match}, spectating {state.IsSpectating} (mode 0x{mode:X}).");
        _framework?.RunOnGameThread(() => OnlineStateChanged?.Invoke(state));
    }

    private OnlineMatchType ReadMatchType()
    {
        if (_onlineMatchState == null)
        {
            return OnlineMatchType.Other;
        }

        var state = _onlineMatchState();
        if (state == null)
        {
            return OnlineMatchType.Other;
        }

        // Neither is made by group matching, so what the second value says is from an earlier match.
        switch (state[0])
        {
            case 0:
                // Not named anywhere. The setup gives it no rounds to win and it waits in Practice, which fits only this.
                return OnlineMatchType.Practice;
            case 6:
                return OnlineMatchType.TekkenBall;
        }

        if (state[1] == MatchStartGroup)
        {
            return OnlineMatchType.Group;
        }

        return state[0] switch
        {
            1 => OnlineMatchType.Ranked,
            2 => OnlineMatchType.Quick,
            3 => OnlineMatchType.Player,
            _ => OnlineMatchType.Other,
        };
    }

    private static GameScreen ToScreen(SceneId scene) => scene switch
    {
        SceneId.Title => GameScreen.Title,
        SceneId.MainMenu => GameScreen.MainMenu,
        SceneId.SideSelect => GameScreen.SideSelect,
        SceneId.CharacterSelect => GameScreen.CharacterSelect,
        SceneId.StageSelect => GameScreen.StageSelect,
        SceneId.Makuai => GameScreen.Loading,
        SceneId.Battle or SceneId.PracticeBattle => GameScreen.Battle,
        _ => GameScreen.Other,
    };

    private void Apply(GameSequence* sequence)
    {
        Request? request;
        lock (_gate)
        {
            request = _pending;
            _pending = null;
        }

        if (request is null)
        {
            return;
        }

        if (_session is { } session)
        {
            request.Log.Warning($"Character select was not opened: custom mode '{session.Id}' is running.");
            Complete(request, false);
            return;
        }

        if (sequence->CurrentScene != SceneId.MainMenu)
        {
            request.Log.Warning("Character select can only be opened from the main menu for now.");
            Complete(request, false);
            return;
        }

        var options = request.Options;
        if (ToMenuChoice(options) is not { } choice)
        {
            request.Log.Warning($"{options.Mode} has no {options.Type} mode; character select was not opened.");
            Complete(request, false);
            return;
        }

        if (!_mainMenu!.TryDecide(choice.Mode, choice.Param, options.ShowAssistSetting))
        {
            request.Log.Warning("The main menu has already made a choice; character select was not opened.");
            Complete(request, false);
            return;
        }

        _armedSide = options.DisableSideSelect && options.Mode == GameMode.Versus
            && options.Type == VersusType.PlayerVsCpu
            ? options.PreferredSide
            : null;
        Logger.Info($"Game flow: leaving the main menu for {options.Mode} character select ({options.Type}"
            + (_armedSide is { } side ? $", side select skipped, 1P on {side})." : ")."));
        Complete(request, true);
    }
}
