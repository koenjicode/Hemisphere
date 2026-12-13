using System.Collections.Immutable;
using System.Text.Json;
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
    private readonly IModalGui _modal;
    private readonly IPluginLog _log;
    private readonly ModeStorage _storage;
    private readonly CancellationTokenSource _disposed = new();

    // Replaced as a whole when a handler is added or removed, which can happen on any thread.
    private ImmutableArray<Func<FinishedMatch, Task>> _matchFinished = [];

    private ModeSession? _session;

    [ServiceConstructor]
    public CustomGameModes(GameFlowHooks hooks, Framework framework, IModalGui modal, IPluginLog log, PluginIdentity identity)
    {
        _hooks = hooks;
        _framework = framework;
        _modal = modal;
        _log = log;
        _storage = new ModeStorage(Path.Combine(identity.Directory, "modes.json"), log);
    }

    public bool IsRunning => _hooks.IsSessionRunning;

    public event Func<FinishedMatch, Task>? OnMatchFinished
    {
        add
        {
            if (value is not null)
            {
                ImmutableInterlocked.Update(ref _matchFinished, static (handlers, added) => handlers.Add(added), value);
            }
        }
        remove
        {
            if (value is not null)
            {
                ImmutableInterlocked.Update(ref _matchFinished, static (handlers, removed) =>
                    handlers.LastIndexOf(removed) is >= 0 and var index ? handlers.RemoveAt(index) : handlers, value);
            }
        }
    }

    public bool HasMatchFinishedHandlers => !_matchFinished.IsEmpty;

    /// <summary>Runs the <see cref="OnMatchFinished"/> handlers and the post menu they set, if any. What comes next is in
    /// <see cref="DecidedMatch.Ending"/> then. Never fails. Game thread only.</summary>
    /// <param name="match">The match.</param>
    /// <param name="showMenu">Shows the options, with the cursor on the given one. Returns the picked one, or -1 when the
    /// menu cannot be shown.</param>
    public async Task FinishMatch(DecidedMatch match, Func<IReadOnlyList<SelectableOption>, int, Task<int>> showMenu)
    {
        try
        {
            await _framework.Run(() => Decide(match, showMenu), _disposed.Token).WaitAsync(_disposed.Token);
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

    private async Task<bool> Decide(DecidedMatch match, Func<IReadOnlyList<SelectableOption>, int, Task<int>> showMenu)
    {
        await Task.WhenAll(_matchFinished.Select(handler => RunMatchFinished(handler, match)));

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

    private async Task RunMatchFinished(Func<FinishedMatch, Task> handler, FinishedMatch match)
    {
        try
        {
            await handler(match);
        }
        catch (Exception ex)
        {
            _log.Error($"{nameof(OnMatchFinished)} handler threw.", ex);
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
        _matchFinished = [];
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

        public override BattleResult? LastBattle => session.LastBattle;

        public override async Task ShowHelpOnce(HelpModal help)
        {
            ArgumentNullException.ThrowIfNull(help);
            if (owner._storage.IsHelpSeen(session.Id))
            {
                return;
            }

            await owner._modal.ShowHelp(help).WaitAsync(session.Ended);
            owner._storage.SetHelpSeen(session.Id);
        }

        public override Task<ModeDifficulty?> DifficultySelect() => Request(new ModeStep.Difficulty());

        public override Task<CharacterPick?> CharacterSelect(bool showSideSelect = true) =>
            Request(new ModeStep.CharacterSelect(showSideSelect));

        public override Task<AfterBattleChoice> Battle(BattleOptions options, BattleUi? ui = null)
        {
            ArgumentNullException.ThrowIfNull(options);
            return Request(new ModeStep.Battle(options, ui ?? new BattleUi()));
        }

        private Task<T> Request<T>(ModeStep<T> step) =>
            owner._framework.RunOnGameThread(() => owner._hooks.RequestStep(session, step)).Unwrap();
    }
}

/// <summary>How a plugin ended a match.</summary>
internal enum MatchEnding
{
    Rematch,
    Continue,
    CharacterSelect,
    StageSelect,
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

    public override void Rematch() => End(MatchEnding.Rematch);

    public override void Continue() => End(MatchEnding.Continue);

    public override void CharacterSelect() => End(MatchEnding.CharacterSelect);

    public override void StageSelect() => End(MatchEnding.StageSelect);

    public override void MainMenu() => End(MatchEnding.MainMenu);

    private void End(MatchEnding ending) => Interlocked.CompareExchange(ref _ending, (int)ending, -1);
}

/// <summary>What Hemisphere remembers about a plugin's custom modes, by mode ID, in a JSON file.</summary>
internal sealed class ModeStorage(string path, IPluginLog log)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly Lock _gate = new();
    private Dictionary<string, ModeRecord>? _records;

    public bool IsHelpSeen(string id)
    {
        lock (_gate)
        {
            return Load().TryGetValue(id, out var record) && record.HelpSeen;
        }
    }

    public void SetHelpSeen(string id)
    {
        lock (_gate)
        {
            Load()[id] = new ModeRecord { HelpSeen = true };
            try
            {
                File.WriteAllText(path, JsonSerializer.Serialize(_records, Json));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Error($"Could not save {path}; the help will show again next time.", ex);
            }
        }
    }

    private Dictionary<string, ModeRecord> Load()
    {
        if (_records is not null)
        {
            return _records;
        }

        try
        {
            if (File.Exists(path))
            {
                _records = JsonSerializer.Deserialize<Dictionary<string, ModeRecord>>(File.ReadAllText(path));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Error($"Could not read {path}; starting over.", ex);
        }

        return _records ??= [];
    }

    private sealed class ModeRecord
    {
        public bool HelpSeen { get; set; }
    }
}
