using Hemisphere.Data;
using Hemisphere.Host.Hooking;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;

namespace Hemisphere.Host.Framework;

/// <summary>The running battle's round, time and mode behind <see cref="IBattle"/>. Nothing is cached. Game thread only.</summary>
internal sealed unsafe class BattleState(Framework framework, GameFlowHooks flow)
{
    private const double FramesPerSecond = 60;

    /// <summary>False on the screens between battles, in case the game still has the last battle there. The loading screen
    /// counts as battle: the first intro starts a few frames before the game leaves it.</summary>
    public bool IsBattleScreen
    {
        get
        {
            ThrowIfNotGameThread();
            return flow.CurrentScreen is not (GameScreen.Title or GameScreen.MainMenu or GameScreen.SideSelect
                or GameScreen.CharacterSelect or GameScreen.StageSelect);
        }
    }

    /// <summary>Whether this is an online match, or someone else's match being watched.</summary>
    public bool IsOnline => flow.IsOnline();

    /// <summary>Whether a menu has paused the game.</summary>
    public bool IsPaused
    {
        get
        {
            var context = GameContext.Instance();
            return context != null && (context->PauseFlags & GamePauseFlags.Menu) != 0;
        }
    }

    public int CurrentRound
    {
        get
        {
            var battle = FindBattle();
            return battle == null ? 0 : battle->Round;
        }
    }

    public int RoundCount
    {
        get
        {
            var rules = FindRules();
            return rules == null ? 0 : Math.Max(0, rules->RoundsToWin);
        }
    }

    public TimeSpan? Time
    {
        get
        {
            var battle = FindBattle();
            var rules = FindRules();
            return battle == null || rules == null || rules->RoundFrames <= 0
                ? null
                : TimeSpan.FromSeconds(Math.Max(0, battle->FramesLeft) / FramesPerSecond);
        }
    }

    public GameMode? Mode => FindBattle() == null
        ? null
        : (PolarisStructs.Tekken.Flow.GameMode)flow.CurrentMode switch
        {
            PolarisStructs.Tekken.Flow.GameMode.VersusPlayerVsPlayer
                or PolarisStructs.Tekken.Flow.GameMode.VersusPlayerVsCpu
                or PolarisStructs.Tekken.Flow.GameMode.VersusCpuVsCpu => GameMode.Versus,
            PolarisStructs.Tekken.Flow.GameMode.TekkenBallPlayerVsPlayer
                or PolarisStructs.Tekken.Flow.GameMode.TekkenBallPlayerVsCpu => GameMode.TekkenBall,
            PolarisStructs.Tekken.Flow.GameMode.Practice => GameMode.Practice,
            PolarisStructs.Tekken.Flow.GameMode.Arcade => GameMode.Arcade,
            PolarisStructs.Tekken.Flow.GameMode.Story or PolarisStructs.Tekken.Flow.GameMode.StoryDlc => GameMode.Story,
            _ => GameMode.Other,
        };

    private BattleModule* FindBattle() => IsBattleScreen ? BattleModule.Instance() : null;

    private StageModule* FindRules() => IsBattleScreen ? StageModule.Instance() : null;

    private void ThrowIfNotGameThread()
    {
        if (framework.HasGameThread && !framework.IsGameThread)
        {
            throw new InvalidOperationException(
                "A battle can only be read on the game thread. Use IFramework.RunOnGameThread.");
        }
    }
}
