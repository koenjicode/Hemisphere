using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="ICustomGameModes"/>. Disposing it ends the plugin's running mode.</summary>
[ScopedService(typeof(ICustomGameModes))]
internal sealed class CustomGameModes : ICustomGameModes, IDisposable
{
    private readonly GameFlowHooks _hooks;
    private readonly Framework _framework;
    private readonly IPluginLog _log;
    private readonly CancellationTokenSource _disposed = new();

    private ModeSession? _session;

    [ServiceConstructor]
    public CustomGameModes(GameFlowHooks hooks, Framework framework, IPluginLog log)
    {
        _hooks = hooks;
        _framework = framework;
        _log = log;
    }

    public bool IsRunning => _hooks.IsSessionRunning;

    /// <summary>Runs the match's handler and the post menu it set, if any. What comes next is in
    /// <see cref="DecidedMatch.Ending"/> then. Never fails. Game thread only.</summary>
    /// <param name="setup">The setup with the handler.</param>
    /// <param name="match">The match.</param>
    /// <param name="showMenu">Shows the options, with the cursor on the given one. Returns the picked one, or -1 when the
    /// menu cannot be shown.</param>
    public async Task FinishMatch(BattleSetup setup, DecidedMatch match,
        Func<IReadOnlyList<SelectableOption>, int, Task<int>> showMenu)
    {
        try
        {
            await _framework.Run(() => Decide(setup, match, showMenu), _disposed.Token).WaitAsync(_disposed.Token);
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            // The plugin was unloaded: the original menu.
        }
        catch (Exception ex)
        {
            _log.Error("The end of the match failed; it shows the original menu.", ex);
        }
    }

    private async Task<bool> Decide(BattleSetup setup, DecidedMatch match,
        Func<IReadOnlyList<SelectableOption>, int, Task<int>> showMenu)
    {
        await RunCompleted(setup, match);

        var cursor = 0;
        while (match.Ending is null && match.PostMenu is { Count: > 0 } menu)
        {
            SelectableOption[] options = [.. menu];
            cursor = await showMenu(options, Math.Min(cursor, options.Length - 1));
            if (cursor < 0)
            {
                break;
            }

            try
            {
                await options[cursor].OnSelected();
            }
            catch (Exception ex)
            {
                _log.Error($"The bind of post menu option '{options[cursor].Text}' threw; the match shows the original menu.", ex);
                break;
            }
        }

        return true;
    }

    private async Task RunCompleted(BattleSetup setup, FinishedMatch match)
    {
        try
        {
            setup.OnCompleted?.Invoke(match);
            if (setup.OnCompletedAsync is { } handler)
            {
                await handler(match);
            }
        }
        catch (Exception ex)
        {
            _log.Error($"{nameof(BattleSetup.OnCompleted)} handler threw.", ex);
        }
    }

    public Task<bool> Start(CustomGameMode mode)
    {
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentException.ThrowIfNullOrWhiteSpace(mode.Id);
        return _framework.Run(() => RunMode(mode), CancellationToken.None);
    }

    private async Task<bool> RunMode(CustomGameMode mode)
    {
        if (mode.Base != GameMode.Versus)
        {
            _log.Warning($"'{mode.Id}' was not started: custom modes can only be based on Versus for now, not {mode.Base}.");
            return false;
        }

        if (_hooks.StartSession(mode.Id, this, _log) is not { } session)
        {
            return false;
        }

        _session = session;
        try
        {
            await mode.RunAsync(new Context(session, this));
        }
        catch (OperationCanceledException) when (session.Ended.IsCancellationRequested)
        {
            // The player left the mode some other way.
        }
        catch (Exception ex)
        {
            _log.Error($"Custom mode '{mode.Id}' failed.", ex);
        }
        finally
        {
            // The mode may have come back on another thread.
            await _framework.RunOnGameThread(() => _hooks.FinishSession(session));
            _session = null;
        }

        return true;
    }

    public void Dispose()
    {
        _disposed.Cancel();
        if (_session is { } session)
        {
            _ = _framework.RunOnGameThread(() => _hooks.FinishSession(session));
        }
    }

    private sealed class Context(ModeSession session, CustomGameModes owner) : ModeContext
    {
        public override CancellationToken Ended => session.Ended;

        public override ModeDifficulty Difficulty => (ModeDifficulty)session.Difficulty;

        public override Task<ModeDifficulty?> DifficultySelect() => Request(new ModeStep.Difficulty());

        public override Task<CharacterPick?> CharacterSelect(bool showSideSelect = true) =>
            Request(new ModeStep.CharacterSelect(showSideSelect));

        public override Task Battle(BattleOptions options, BattleSetup? setup = null)
        {
            ArgumentNullException.ThrowIfNull(options);
            return Request(new ModeStep.Battle(options, setup ?? new BattleSetup()));
        }

        private Task<T> Request<T>(ModeStep<T> step) =>
            owner._framework.RunOnGameThread(() => owner._hooks.RequestStep(session, step)).Unwrap();
    }
}

/// <summary>How a match ended: what the plugin called, or what the pick on the original menu stands for.</summary>
internal enum MatchEnding
{
    Rematch,
    End,
    MainMenu,
}

/// <inheritdoc/>
internal sealed class DecidedMatch(int? winnerIndex, bool playerWon, float player1Health, float player2Health) : FinishedMatch
{
    // A MatchEnding, or -1. The plugin may set it from any thread.
    private int _ending = -1;

    public override int? WinnerIndex => winnerIndex;

    public override bool PlayerWon => playerWon;

    public override float Player1Health => player1Health;

    public override float Player2Health => player2Health;

    /// <summary>How the plugin ended the match; null when it did not.</summary>
    public MatchEnding? Ending => Volatile.Read(ref _ending) is >= 0 and var ending ? (MatchEnding)ending : null;

    public override void Rematch() => Decide(MatchEnding.Rematch);

    public override void End() => Decide(MatchEnding.End);

    public override void MainMenu() => Decide(MatchEnding.MainMenu);

    private void Decide(MatchEnding ending) => Interlocked.CompareExchange(ref _ending, (int)ending, -1);
}
