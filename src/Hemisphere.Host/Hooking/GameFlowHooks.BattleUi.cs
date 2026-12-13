using System.Buffers.Binary;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Flow;
using PolarisStructs.Tekken.Match;
using PolarisStructs.Unreal.Core;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// The menus and HUD text of a custom mode's match (<see cref="BattleUi"/>). The match itself stays a Versus one.
/// <para>
/// Pause menu: the game picks a list of entries from the match type, through <see cref="PauseMenu.SetMenuType"/>; the hook
/// changes Versus's lists to Arcade's.
/// </para>
/// <para>
/// After-battle menu: the battle task (+5C79090) calls one function per kind of menu. These run inside the task's fiber and
/// wait there, so a managed hook on them is not safe. Instead the call to Versus's menu is pointed at Arcade's, which takes
/// the same arguments, while such a match runs.
/// </para>
/// <para>
/// Stage text: Arcade's HUD calls <see cref="BattleHudWidget.SetStage"/> with a text ID when it is created. Versus's doesn't,
/// so this does it with an ID of our own. The HUD is created inside one of the game's fibers, where an exception in managed
/// code can take the whole game down, so the hook only remembers the widget and the next scene update sets the text.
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

    private sealed record StageText(int Id, string Text);

    private Hook<SetPauseMenuTypeFn>? _pauseMenuTypeHook;
    private Hook<CreateHudFn>? _createHudHook;
    private Hook<SetUpArcadeOpponentFn>? _arcadeOpponentHook;
    private delegate* unmanaged<nint, nint> _weakGet;

    private nint _versusMenuCall;
    private int _versusMenuOffset;
    private int _arcadeMenuOffset;
    private bool _arcadeMenuPatched;

    private int _stageTextId;
    private volatile StageText? _stageText;

    // Weak pointer to the widget of a HUD that was just created and may need a stage text.
    private long _newHudWidget;

    /// <summary>The running match of a custom mode asked for Arcade's menus.</summary>
    private bool WantsArcadeMenus => _session?.Current is ModeStep.Battle { Ui.Menus: BattleMenus.Arcade };

    private void InstallBattleUi(MainMenuHooks text, SigScanner scanner, GameAddresses addresses)
    {
        var pauseMenuType = PauseMenu.Addresses.SetMenuType.Value;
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
            _arcadeMenuOffset = (int)(scanner.ResolveRelative(arcadeCall, 1, 5) - (versusCall + 5));
            _pauseMenuTypeHook = new Hook<SetPauseMenuTypeFn>((nint)pauseMenuType, OnSetPauseMenuType);
            _pauseMenuTypeHook.Enable();
            _arcadeOpponentHook = new Hook<SetUpArcadeOpponentFn>((nint)arcadeOpponent, OnSetUpArcadeOpponent);
            _arcadeOpponentHook.Enable();
        }

        var createHud = BattleHud.Addresses.CreateWidget.Value;
        if (createHud == 0 || BattleHudWidget.Addresses.SetStage.Value == 0
            || !addresses.TryGet(GameAddress.WeakObjectPtrGet, out var weakGet))
        {
            Logger.Warning("No battle HUD functions on this game version: custom modes cannot show a stage text.");
            return;
        }

        _weakGet = (delegate* unmanaged<nint, nint>)weakGet;
        text.AddTextSource(StageTextIdPrefix, id => _stageText is { } current && current.Id == id ? current.Text : null);
        _createHudHook = new Hook<CreateHudFn>((nint)createHud, OnCreateHud);
        _createHudHook.Enable();
    }

    /// <summary>Right before the loading screen of a custom mode's match.</summary>
    private void PrepareBattleUi(ModeSession session, BattleUi ui)
    {
        if (ui.Menus != BattleMenus.Arcade)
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

    /// <summary>Each scene update: points the after-battle menu call where the running match wants it.</summary>
    private void UpdateBattleMenus()
    {
        var wanted = WantsArcadeMenus;
        if (_versusMenuCall == 0 || wanted == _arcadeMenuPatched)
        {
            return;
        }

        Span<byte> offset = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(offset, wanted ? _arcadeMenuOffset : _versusMenuOffset);
        if (!WriteCode(_versusMenuCall + 1, offset))
        {
            Logger.Warning("Could not change the after-battle menu.");
            return;
        }

        _arcadeMenuPatched = wanted;
    }

    private void OnSetPauseMenuType(nint menu, int menuType)
    {
        if (menuType is PauseMenuVersus or PauseMenuVersusCpu && _versusMenuCall != 0 && WantsArcadeMenus)
        {
            menuType = PauseMenuArcade;
        }

        _pauseMenuTypeHook!.Original(menu, menuType);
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
        if (_session?.Current is not ModeStep.Battle { Ui.StageText: { Length: > 0 } text })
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
