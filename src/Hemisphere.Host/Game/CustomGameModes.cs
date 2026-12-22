using Hemisphere.Data;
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
    private readonly string _directory;
    private readonly CancellationTokenSource _disposed = new();

    private ModeSession? _session;

    [ServiceConstructor]
    public CustomGameModes(GameFlowHooks hooks, Framework framework, IPluginLog log, PluginIdentity identity)
    {
        _hooks = hooks;
        _framework = framework;
        _log = log;
        _directory = identity.Directory;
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

    /// <summary>Runs what the plugin bound to a picked end menu option, if anything. False when that failed. Never throws. Game
    /// thread only.</summary>
    public Task<bool> RunEndMenuBind(EndMenuOption option) =>
        option.OnSelected is { } bind ? RunBind(bind, $"end menu option '{option}'") : Task.FromResult(true);

    /// <summary>Runs what the plugin bound to a picked pause menu option. False when that failed. Never throws. Game thread
    /// only.</summary>
    public Task<bool> RunPauseMenuBind(PauseMenuOption option, PausedMatch match) =>
        option.OnSelected is { } bind ? RunBind(() => bind(match), $"pause menu option '{option}'") : Task.FromResult(true);

    private async Task<bool> RunBind(Func<Task> bind, string name)
    {
        try
        {
            return await _framework.Run(async () =>
            {
                await bind();
                return true;
            }, _disposed.Token).WaitAsync(_disposed.Token);
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            // The plugin was unloaded.
            return false;
        }
        catch (Exception ex)
        {
            _log.Error($"The bind of {name} threw.", ex);
            return false;
        }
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

        public override Task PlayVideo(string path, VideoSetup? setup = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            var full = Path.GetFullPath(path, owner._directory);
            CheckVideo(full);
            return Request(new ModeStep.Video(full, setup ?? new VideoSetup()));
        }

        /// <summary>Finds the usual mistakes before the mode leaves the screen it is on.</summary>
        private static void CheckVideo(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"There is no video at '{path}'.", path);
            }

            using var file = File.OpenRead(path);
            Span<byte> start = stackalloc byte[4];
            if (file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length || !start.SequenceEqual("CRID"u8))
            {
                throw new InvalidDataException($"'{path}' is not a CRI Sofdec video (.usm). The game can't play other formats.");
            }
        }

        public override bool ApplyExtraProperty(BattlePlayer player, int propertyId, int value = 0)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (owner._framework.HasGameThread && !owner._framework.IsGameThread)
            {
                throw new InvalidOperationException(
                    "Extra properties can only be applied on the game thread. Use IFramework.RunOnGameThread.");
            }

            return owner._hooks.ApplyExtraProperty(session, player, propertyId, value, owner._log);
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
internal sealed class DecidedMatch : FinishedMatch
{
    private readonly int? _winnerIndex;
    private readonly bool _playerWon;
    private readonly float _player1Health;
    private readonly float _player2Health;

    // A MatchEnding, or -1. The plugin may set it from any thread.
    private int _ending = -1;

    /// <param name="winnerIndex">See <see cref="WinnerIndex"/>.</param>
    /// <param name="playerWon">See <see cref="PlayerWon"/>.</param>
    /// <param name="player1Health">See <see cref="Player1Health"/>.</param>
    /// <param name="player2Health">See <see cref="Player2Health"/>.</param>
    /// <param name="endMenu">The menu the game would show.</param>
    public DecidedMatch(int? winnerIndex, bool playerWon, float player1Health, float player2Health, EndMenu endMenu)
    {
        _winnerIndex = winnerIndex;
        _playerWon = playerWon;
        _player1Health = player1Health;
        _player2Health = player2Health;
        OriginalEndMenu = endMenu;
        EndMenu = [.. endMenu];
    }

    public override int? WinnerIndex => _winnerIndex;

    public override bool PlayerWon => _playerWon;

    public override float Player1Health => _player1Health;

    public override float Player2Health => _player2Health;

    /// <summary><see cref="FinishedMatch.EndMenu"/> as the plugin got it.</summary>
    public EndMenu OriginalEndMenu { get; }

    /// <summary>How the plugin ended the match; null when it did not.</summary>
    public MatchEnding? Ending => Volatile.Read(ref _ending) is >= 0 and var ending ? (MatchEnding)ending : null;

    public override void Rematch() => Decide(MatchEnding.Rematch);

    public override void End() => Decide(MatchEnding.End);

    public override void MainMenu() => Decide(MatchEnding.MainMenu);

    private void Decide(MatchEnding ending) => Interlocked.CompareExchange(ref _ending, (int)ending, -1);
}
