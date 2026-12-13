using System.Text.Json;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IGameModes"/>. Disposing it ends the plugin's running mode.</summary>
[ScopedService(typeof(IGameModes))]
internal sealed class GameModes : IGameModes, IDisposable
{
    private readonly GameFlowHooks _hooks;
    private readonly Framework _framework;
    private readonly IModalGui _modal;
    private readonly IPluginLog _log;
    private readonly ModeStorage _storage;
    private ModeSession? _session;

    [ServiceConstructor]
    public GameModes(GameFlowHooks hooks, Framework framework, IModalGui modal, IPluginLog log, PluginIdentity identity)
    {
        _hooks = hooks;
        _framework = framework;
        _modal = modal;
        _log = log;
        _storage = new ModeStorage(Path.Combine(identity.Directory, "modes.json"), log);
    }

    public bool IsRunning => _hooks.IsSessionRunning;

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

        if (_hooks.StartSession(mode.Id, _log) is not { } session)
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
        if (_session is { } session)
        {
            _ = _framework.RunOnGameThread(() => _hooks.FinishSession(session));
        }
    }

    private sealed class Context(ModeSession session, GameModes owner) : ModeContext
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
