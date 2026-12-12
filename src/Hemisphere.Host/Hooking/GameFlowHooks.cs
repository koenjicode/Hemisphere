using System.Runtime.InteropServices;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Flow;
using PolarisStructs.Tekken.Match;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Host-wide side of <see cref="IGameFlow"/>, on the game's sequence system (see PolarisStructs.Tekken.Flow).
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
internal sealed unsafe class GameFlowHooks
{
    // Main menu item modes (ItemDef +0) and parameters (+4) of the items that open character select. The main menu
    // scene turns them into game modes: Versus 6 -> 0x1A/0x1B/0x1C, Tekken Ball 0x24 -> 0x22/0x23, Practice 7 -> 0x1E.
    private const int MenuVersus = 6;
    private const int MenuTekkenBall = 0x24;
    private const int MenuPractice = 7;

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
    public delegate void ChangeSceneFn(nint sequence, GameMode* mode);

    private sealed class Request(CharacterSelectOptions options, IPluginLog log)
    {
        public CharacterSelectOptions Options { get; } = options;
        public IPluginLog Log { get; } = log;
        public TaskCompletionSource<bool> Completion { get; } = new();
    }

    private readonly Lock _gate = new();
    private Request? _pending;
    private Hook<UpdateSceneFn>? _hook;
    private Hook<ChangeSceneFn>? _sideSelectHook;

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
    private SceneId _lastScene;

    public bool IsInstalled { get; private set; }

    public int CurrentMode { get; private set; }

    public GameScreen CurrentScreen { get; private set; }

    /// <summary>Raised on the game thread (from the framework queue, outside the game's fibers).</summary>
    public event Action<GameScreen>? ScreenChanged;

    public void Install(Framework.Framework framework, MainMenuHooks mainMenu, SigScanner scanner)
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
        _mainMenu = mainMenu;
        var updateScene = GameSequence.Addresses.UpdateScene.Value;
        if (updateScene == 0)
        {
            Logger.Warning("No sequence scene update on this game version: IGameFlow will not work.");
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
    private static (int Mode, int Param)? ToMenuChoice(CharacterSelectOptions options) => options.Mode switch
    {
        CharacterSelectMode.Versus => options.Type switch
        {
            VersusType.PlayerVsPlayer => (MenuVersus, 1),
            VersusType.PlayerVsCpu => (MenuVersus, 2),
            VersusType.CpuVsCpu => (MenuVersus, 3),
            _ => null,
        },
        CharacterSelectMode.TekkenBall => options.Type switch
        {
            VersusType.PlayerVsPlayer => (MenuTekkenBall, 1),
            VersusType.PlayerVsCpu => (MenuTekkenBall, 2),
            _ => null,
        },
        CharacterSelectMode.Practice => (MenuPractice, 0),
        _ => null,
    };

    private void Complete(Request request, bool result)
    {
        // Continuations run from the framework queue, outside the game's fibers.
        if (_framework is null)
        {
            request.Completion.TrySetResult(result);
        }
        else
        {
            _ = _framework.RunOnGameThread(() => request.Completion.TrySetResult(result));
        }
    }

    private void OnUpdateScene(nint sequence, nint control)
    {
        _lastControl = control;
        if (_pendingSide is { } side && sequence != 0)
        {
            ApplyPendingSide(sequence, side);
        }

        _hook!.Original(sequence, control);
        try
        {
            if (sequence != 0)
            {
                Track((GameSequence*)sequence);
                KeepSkipState((GameSequence*)sequence);
                Apply((GameSequence*)sequence);
            }
        }
        catch (Exception ex)
        {
            // Never let an exception unwind into the game.
            Logger.Error("Game flow update failed.", ex);
        }
    }

    private void OnChangeToSideSelect(nint sequence, GameMode* mode)
    {
        try
        {
            if (sequence != 0 && ((GameSequence*)sequence)->Mode == GameMode.VersusPlayerVsCpu)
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
                    control->NextMode = GameMode.MainMenu;
                    control->RecreateSequence = true;
                    control->ChangeMode = true;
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
        if (_armedSide is not null && mode != GameMode.MainMenu && mode != GameMode.VersusPlayerVsCpu)
        {
            _armedSide = null;
        }

        if (_skipSequence == 0)
        {
            return;
        }

        if ((nint)sequence != _skipSequence || mode != GameMode.VersusPlayerVsCpu)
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

        if (!VirtualProtect(_backPromptJump, 2, PageExecuteReadWrite, out var old))
        {
            Logger.Warning("Could not unprotect the character select back prompt check.");
            return;
        }

        (patched ? BackPromptNoJump : BackPromptJump).CopyTo(target);
        VirtualProtect(_backPromptJump, 2, old, out _);
        FlushInstructionCache(GetCurrentProcess(), _backPromptJump, 2);
        _backPromptPatched = patched;
    }

    private const uint PageExecuteReadWrite = 0x40;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtect(nint address, nuint size, uint newProtect, out uint oldProtect);

    [DllImport("kernel32.dll")]
    private static extern bool FlushInstructionCache(nint process, nint address, nuint size);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    private void Track(GameSequence* sequence)
    {
        CurrentMode = (int)sequence->Mode;
        var scene = sequence->CurrentScene;
        if (scene == _lastScene)
        {
            return;
        }

        _lastScene = scene;
        var screen = ToScreen(scene);
        if (screen == CurrentScreen)
        {
            return;
        }

        CurrentScreen = screen;
        Logger.Info($"Game flow: mode 0x{CurrentMode:X}, screen {screen} (scene 0x{(uint)scene:X8}).");
        _framework?.RunOnGameThread(() => ScreenChanged?.Invoke(screen));
    }

    private static GameScreen ToScreen(SceneId scene) => scene switch
    {
        SceneId.Title => GameScreen.Title,
        SceneId.MainMenu => GameScreen.MainMenu,
        SceneId.SideSelect => GameScreen.SideSelect,
        SceneId.CharacterSelect => GameScreen.CharacterSelect,
        SceneId.StageSelect => GameScreen.StageSelect,
        SceneId.Makuai => GameScreen.Loading,
        SceneId.Battle => GameScreen.Battle,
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

        _armedSide = options.DisableSideSelect && options.Mode == CharacterSelectMode.Versus
            && options.Type == VersusType.PlayerVsCpu
            ? options.PreferredSide
            : null;
        Logger.Info($"Game flow: leaving the main menu for {options.Mode} character select ({options.Type}"
            + (_armedSide is { } side ? $", side select skipped, 1P on {side})." : ")."));
        Complete(request, true);
    }
}
