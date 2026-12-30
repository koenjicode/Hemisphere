using Hemisphere.Data;
using Hemisphere.GameModes;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Data;
using PolarisStructs.Tekken.Flow;
using PolarisStructs.Tekken.Match;
using GameMode = Hemisphere.Data.GameMode;
using FlowMode = PolarisStructs.Tekken.Flow.GameMode;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Custom game modes (<see cref="IGame.StartMode"/>), run on a Versus Player vs CPU sequence.
/// <para>
/// Each screen is one of the game's scenes. A scene reports its result in <see cref="SequenceControl.SceneResult"/>,
/// and the sequence reads it right after <see cref="GameSequence.UpdateScene"/> to change scene. The hook on that
/// function takes the result first, hands it to the mode and clears it, so Versus stays where it is. Until the mode asks
/// for its next screen the scene update is skipped: a finished scene would otherwise start over on its next update.
/// Nothing waits inside the game's fibers.
/// </para>
/// <para>
/// Character select is created with Arcade's mode ID. The scene takes its setup only from that ID, and Arcade's has
/// one cursor, on 1P's side, and is done after one pick, which it writes to 1P's slot. Versus's has 1P pick for the CPU
/// too. Going back still follows Versus: 2P is the CPU, so it returns to side select.
/// </para>
/// </summary>
internal sealed unsafe partial class GameFlowHooks
{
    // SequenceControl.SceneResult.
    private const int ResultBack = 1;
    private const int ResultDone = 2;

    // SequenceControl.SceneResultParam of a finished battle, as Versus's update (+5D676A0) reads them.
    private const int AfterBattleMainMenu = 2;
    private const int AfterBattleCharacterSelect = 9;
    private const int AfterBattleStageSelect = 10;
    private const int AfterBattleMainMenu2 = 0x13;

    // Arcade's win window sets no parameter. A retry doesn't either: the game has then already restarted the match by itself.
    private const int AfterBattleNoChoice = 0;

    private const FlowMode SessionMode = FlowMode.VersusPlayerVsCpu;

    private ModeSession? _session;

    public bool IsSessionRunning => _session is not null;

    /// <summary>Starts a session. Null when one is running, the main menu is not open, or something it needs is missing
    /// on this game version. Game thread only.</summary>
    public ModeSession? StartSession(string id, CustomGameModes owner, IPluginLog log)
    {
        if (_session is not null)
        {
            log.Warning($"'{id}' was not started: custom mode '{_session.Id}' is running.");
            return null;
        }

        if (!IsInstalled || _mainMenu?.IsInstalled != true || _sideSelectHook is null || _characterSelectHook is null)
        {
            log.Warning($"'{id}' was not started: custom modes are not available on this game version.");
            return null;
        }

        if (CurrentScreen != GameScreen.MainMenu)
        {
            log.Warning($"'{id}' was not started: custom modes can only start on the main menu.");
            return null;
        }

        Logger.Info($"Custom mode '{id}' started.");
        return _session = new ModeSession(id, owner, log);
    }

    /// <summary>Asks for a screen of the session. Game thread only.</summary>
    public Task<T> RequestStep<T>(ModeSession session, ModeStep<T> step)
    {
        if (session != _session || session.ExitRequested)
        {
            step.Cancel();
            return step.Task;
        }

        if (session.Pending is not null || session.Current is not null)
        {
            throw new InvalidOperationException("The custom mode asked for a screen while another one is open.");
        }

        if (step is ModeStep.Difficulty && (GameSequence.Addresses.ChangeToDifficultySelect.Value == 0
            || SaveData.Addresses.Instance.Value == 0 || GameContext.Instance() == null
            || GameContext.Instance()->Arcade == null))
        {
            throw new NotSupportedException("The difficulty select is not available on this game version.");
        }

        session.Pending = step;
        return step.Task;
    }

    /// <summary>The mode returned or failed: back to the main menu now, or once the open screen is done. Game thread
    /// only.</summary>
    public void FinishSession(ModeSession session)
    {
        if (session != _session)
        {
            return;
        }

        if (!session.Launched)
        {
            // Still on the main menu.
            EndSession(session, "finished");
            return;
        }

        session.Pending?.Cancel();
        session.Pending = null;
        session.Current?.Cancel();
        session.ExitRequested = true;
    }

    private void EndSession(ModeSession session, string reason)
    {
        _session = null;
        ClosePostMenu();
        RestoreDifficulty(session);
        Logger.Info($"Custom mode '{session.Id}' ended ({reason}).");
        session.End();
    }

    /// <summary>Before the scene update. True when it must be skipped.</summary>
    private bool UpdateSessionBefore(GameSequence* sequence, SequenceControl* control)
    {
        if (_session is not { } session || session.Sequence != (nint)sequence)
        {
            return false;
        }

        if (session.FillOnUpdate)
        {
            session.FillOnUpdate = false;
            var first = ((ModeStep.Battle)session.Current!).Options;
            if (!FillBattle(first, session.Log, sequence->Mode))
            {
                LeaveToMainMenu(control);
                EndSession(session, "its battle could not be set up");
                return true;
            }

            ApplyTournamentFlags(((ModeStep.Battle)session.Current!).Setup);
            PrepareLoading(sequence, first);
            return false;
        }

        if (!session.IsHolding)
        {
            return false;
        }

        // The sequence reads the result after this; a scene change ends the old scene with the task context.
        control->SceneResult = 0;
        sequence->TaskContext = control->TaskContext;

        if (session.ExitRequested)
        {
            LeaveToMainMenu(control);
            EndSession(session, "finished");
            return true;
        }

        if (session.Pending is not { } step)
        {
            return true;
        }

        session.Pending = null;
        session.Current = step;
        session.IsHolding = false;
        var battle = (step as ModeStep.Battle)?.Options;
        if (battle is not null && !FillBattle(battle, session.Log, sequence->Mode))
        {
            LeaveToMainMenu(control);
            EndSession(session, "its battle could not be set up");
            return true;
        }

        OpenStep(session, step, sequence);
        if (battle is not null)
        {
            ApplyTournamentFlags(((ModeStep.Battle)step).Setup);
            PrepareLoading(sequence, battle);
        }

        return true;
    }

    /// <summary>Replaces the Tournament Settings of the match, which Versus took from the player's when it started. Call it
    /// before <see cref="PrepareLoading"/>, where the game reads "Fixed Rules". The game clears them when the mode ends.</summary>
    private static void ApplyTournamentFlags(BattleSetup setup)
    {
        var pauseMenu = setup.PauseMenuType;
        var flags = MatchTournamentFlags.None;
        if (setup.HideWinStreak)
        {
            flags |= MatchTournamentFlags.HideWinStreak;
        }

        if (setup.DisableIntroAndOutroSkipping)
        {
            flags |= MatchTournamentFlags.DisableIntroSkip;
        }

        if (setup.TournamentModeEnabled)
        {
            // Hide Button Help and Hide Version Info are read from the save by the HUD; see InstallHudParts.
            if (!PlayerSettings.TryReadTournament(out var player))
            {
                Logger.Warning("The player's Tournament Settings are not available on this game version.");
            }

            flags |= (player.IsEnabled ? MatchTournamentFlags.Enabled : 0)
                | (player.FixedRules ? MatchTournamentFlags.FixedRules : 0)
                | (player.ConfirmRematch ? MatchTournamentFlags.ConfirmRematch : 0)
                | (player.HideWinStreak ? MatchTournamentFlags.HideWinStreak : 0)
                | (player.DisableIntroAndOutroSkipping ? MatchTournamentFlags.DisableIntroSkip : 0)
                | (player.RandomStageRematch ? MatchTournamentFlags.RandomStageRematch : 0);
            if (player.PauseMenu != PauseMenuType.Enabled)
            {
                pauseMenu = player.PauseMenu;
            }
        }

        flags |= pauseMenu switch
        {
            PauseMenuType.Hold => MatchTournamentFlags.PauseHold,
            PauseMenuType.Disabled => MatchTournamentFlags.PauseDisabled,
            _ => 0,
        };

        // Without this flag the game ignores the others.
        MatchSettings.Instance()->TournamentFlags = flags == 0 ? flags : flags | MatchTournamentFlags.Enabled;
    }

    /// <summary>After the scene update, before the sequence reads its result.</summary>
    private void UpdateSessionAfter(GameSequence* sequence, SequenceControl* control)
    {
        if (_session is not { } session)
        {
            return;
        }

        if (session.Sequence == 0)
        {
            LaunchSession(session, sequence);
            return;
        }

        if (session.Sequence != (nint)sequence || sequence->Mode != SessionMode)
        {
            EndSession(session, "the game went to another mode");
            return;
        }

        if (session.Current is ModeStep.Battle { Setup.Menus: BattleMenus.Arcade })
        {
            FollowDifficulty(session);
        }

        if (session.Current is ModeStep.Battle fought && sequence->CurrentScene == SceneId.Battle)
        {
            TrackWinner(session, fought.Options);
        }

        if (control->SceneResult == 0)
        {
            return;
        }

        var result = control->SceneResult;
        switch (sequence->CurrentScene, result)
        {
            case (SceneId.DifficultySelect, ResultDone or ResultBack) when session.Current is ModeStep.Difficulty step:
                var choice = TakeDifficulty(session);
                Hold(session, control);
                step.Complete(result == ResultBack ? null : choice);
                break;

            case (SceneId.SideSelect, ResultBack) when session.Current is ModeStep.CharacterSelect step:
                Hold(session, control);
                step.Complete(null);
                break;

            case (SceneId.CharacterSelect, ResultDone) when session.Current is ModeStep.CharacterSelect step:
                Hold(session, control);
                step.Complete(ReadPick());
                break;

            case (SceneId.Battle, ResultDone) when session.Current is ModeStep.Battle step
                && ToMatchEnding(session, step, control->SceneResultParam) is { } ending:
                Hold(session, control);
                if (ending == MatchEnding.MainMenu)
                {
                    // The next scene update leaves and ends the session, which cancels the step.
                    session.Current = step;
                    session.ExitRequested = true;
                }
                else
                {
                    step.Complete(true);
                }

                break;
        }
    }

    /// <summary>Remembers who won, because the game may reset it before the scene is done.</summary>
    private static void TrackWinner(ModeSession session, BattleOptions options)
    {
        var battle = BattleModule.Instance();
        if (battle != null && battle->WinnerSide != BattleModule.NoWinner)
        {
            session.PlayerWon = battle->WinnerSide == (options.Player1Side == PlayerSide.P2 ? 1 : 0);
        }
    }

    private static void Hold(ModeSession session, SequenceControl* control)
    {
        control->SceneResult = 0;
        session.Current = null;
        session.IsHolding = true;
    }

    /// <summary>On the main menu, with the mode's first screen known: leaves for the base mode, through the menu's own
    /// choice. The first screen opens when that mode starts (<see cref="OpenFirstStep"/>).</summary>
    private void LaunchSession(ModeSession session, GameSequence* sequence)
    {
        if (sequence->Mode != FlowMode.MainMenu)
        {
            // The base mode's constructor has opened the first screen by its first update, so this is another mode.
            EndSession(session, "the game went to another mode");
            return;
        }

        if (session.Launched || session.Pending is not { } step)
        {
            return;
        }

        if (sequence->CurrentScene != SceneId.MainMenu
            || ToMenuChoice(GameMode.Versus, VersusType.PlayerVsCpu) is not { } choice
            || !_mainMenu!.TryDecide(choice.Mode, choice.Param, null))
        {
            session.Log.Warning($"'{session.Id}' could not leave the main menu.");
            EndSession(session, "the main menu had already made a choice");
            return;
        }

        session.Pending = null;
        session.Current = step;
        session.Launched = true;
    }

    /// <summary>When the base mode opens its side select (in its constructor): opens the mode's first screen instead.</summary>
    private bool OpenFirstStep(GameSequence* sequence)
    {
        if (_session is not { Launched: true, Sequence: 0, Current: { } step } session || sequence->Mode != SessionMode)
        {
            return false;
        }

        session.Sequence = (nint)sequence;
        session.FillOnUpdate = step is ModeStep.Battle;
        OpenStep(session, step, sequence);
        return true;
    }

    private void OpenStep(ModeSession session, ModeStep step, GameSequence* sequence)
    {
        var mode = sequence->Mode;
        switch (step)
        {
            case ModeStep.Difficulty:
                KeepDifficulty(session);
                sequence->ChangeToDifficultySelect(&mode);
                break;

            case ModeStep.CharacterSelect { ShowSideSelect: true }:
                _sideSelectHook!.Original((nint)sequence, &mode);
                break;

            case ModeStep.CharacterSelect:
                OpenSinglePickSelect((nint)sequence);
                break;

            case ModeStep.Battle battle:
                session.PlayerWon = null;
                PrepareBattleUi(session, battle);
                OpenLoading(sequence);
                break;

            case ModeStep.Video video:
                StartVideo(session, video);
                break;
        }
    }

    private void OpenSinglePickSelect(nint sequence)
    {
        var mode = FlowMode.Arcade;
        _characterSelectHook!.Original(sequence, &mode);
    }

    /// <summary>The difficulty select saves its choice as Arcade's; remembers what the player had.</summary>
    private static void KeepDifficulty(ModeSession session)
    {
        var save = SaveData.Instance();
        if (session.SavedDifficulty is null && save != null)
        {
            session.SavedDifficulty = save->ArcadeDifficulty;
        }
    }

    /// <summary>Reads the choice and puts the player's saved Arcade difficulty back.</summary>
    private static ModeDifficulty TakeDifficulty(ModeSession session)
    {
        RestoreDifficulty(session);
        session.Difficulty = Math.Clamp(GameContext.Instance()->Arcade->Difficulty, 0, 2);
        return (ModeDifficulty)session.Difficulty;
    }

    /// <summary>Arcade reads its difficulty from the save data when it starts, so only that is put back. Also needed when
    /// the mode ends: Arcade's lose menu can change it too. The game may already have saved the choice to disk; its next
    /// save writes the old value again.</summary>
    private static void RestoreDifficulty(ModeSession session)
    {
        var save = SaveData.Instance();
        if (session.SavedDifficulty is { } saved && save != null)
        {
            save->ArcadeDifficulty = saved;
        }
    }

    private CharacterPick? ReadPick()
    {
        var players = PlayerInfoList.Instance();
        var user = players == null ? null : players->Find(1);
        if (user == null || user->Selection == null)
        {
            Logger.Warning("Character select finished without a player slot.");
            return null;
        }

        if (_gameData?.Fighters.TryGetById(user->FighterId, out var fighter) != true)
        {
            Logger.Warning($"Character select finished with fighter {user->FighterId}, which is not in the game data.");
            return null;
        }

        return new CharacterPick(fighter!, user->Selection->CostumeType, user->Selection->CustomizeSlot,
            user->Side == 1 ? PlayerSide.P2 : PlayerSide.P1);
    }

    /// <summary>What the result of a finished battle scene stands for. A mode has no use for the character and stage select of
    /// the original menus, so those go to the main menu too. Null for a retry: the same match goes on, and must not be replaced
    /// while the game restarts it.</summary>
    private static MatchEnding? ToMatchEnding(ModeSession session, ModeStep.Battle step, int param) => param switch
    {
        _ when step.Ended is { } ended => ended,
        AfterBattleNoChoice when step.IsRematching => null,
        AfterBattleMainMenu or AfterBattleMainMenu2 or AfterBattleCharacterSelect or AfterBattleStageSelect => MatchEnding.MainMenu,
        AfterBattleNoChoice when step.Setup.Menus == BattleMenus.Arcade && session.PlayerWon == true => MatchEnding.End,
        _ => null,
    };

    private static void LeaveToMainMenu(SequenceControl* control)
    {
        control->SceneResult = 0;
        control->NextMode = FlowMode.MainMenu;
        control->RecreateSequence = true;
        control->ChangeMode = true;
    }
}
