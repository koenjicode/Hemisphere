using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Flow;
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
/// Layouts are from static analysis of the game build with PE timestamp 1794591136.
/// </summary>
internal sealed unsafe class GameFlowHooks
{
    // Main menu item modes (ItemDef +0) and parameters (+4) of the items that open character select. The main menu
    // scene turns them into game modes: Versus 6 -> 0x1A/0x1B/0x1C, Tekken Ball 0x24 -> 0x22/0x23, Practice 7 -> 0x1E.
    private const int MenuVersus = 6;
    private const int MenuTekkenBall = 0x24;
    private const int MenuPractice = 7;

    [Function(CallingConventions.Microsoft)]
    public delegate void UpdateSceneFn(nint sequence, nint control);

    private sealed class Request(CharacterSelectOptions options, IPluginLog log)
    {
        public CharacterSelectOptions Options { get; } = options;
        public IPluginLog Log { get; } = log;
        public TaskCompletionSource<bool> Completion { get; } = new();
    }

    private readonly Lock _gate = new();
    private Request? _pending;
    private Hook<UpdateSceneFn>? _hook;
    private Framework.Framework? _framework;
    private MainMenuHooks? _mainMenu;
    private SceneId _lastScene;

    public bool IsInstalled { get; private set; }

    public int CurrentMode { get; private set; }

    public GameScreen CurrentScreen { get; private set; }

    /// <summary>Raised on the game thread (from the framework queue, outside the game's fibers).</summary>
    public event Action<GameScreen>? ScreenChanged;

    public void Install(Framework.Framework framework, MainMenuHooks mainMenu)
    {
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
        _hook!.Original(sequence, control);
        try
        {
            if (sequence != 0)
            {
                Track((GameSequence*)sequence);
                Apply((GameSequence*)sequence);
            }
        }
        catch (Exception ex)
        {
            // Never let an exception unwind into the game.
            Logger.Error("Game flow update failed.", ex);
        }
    }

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

        Logger.Info($"Game flow: leaving the main menu for {options.Mode} character select ({options.Type}).");
        Complete(request, true);
    }
}
