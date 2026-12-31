using System.Diagnostics;
using Hemisphere.Data;
using Hemisphere.GameModes;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary><see cref="IGame"/>, read from the game each time except for the version.</summary>
[ScopedService(typeof(IGame))]
internal sealed unsafe class Game : IGame, IDisposable
{

    private static readonly Lazy<string> ExeVersion = new(ReadVersion);

    private readonly IFramework _framework;
    private readonly GameStates _states;
    private readonly GameFlowHooks _flow;
    private readonly IPluginLog _log;
    private readonly CustomGameModes _modes;
    private readonly ScopedEvent _loggedIn;
    private readonly ScopedEvent _disconnected;
    private readonly ScopedEvent<GameScreen> _screenChanged;
    private readonly ScopedEvent<OnlineState> _onlineStateChanged;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _gate = new();
    private GameLanguage? _pendingLanguage;
    private bool _waiting;

    [ServiceConstructor]
    public Game(IFramework framework, Framework hostFramework, GameStates states, GameFlowHooks flow, IPluginLog log, PluginIdentity identity)
    {
        _framework = framework;
        _states = states;
        _flow = flow;
        _log = log;
        _modes = new CustomGameModes(flow, hostFramework, log, identity);
        _loggedIn = new(h => states.LoggedIn += h, h => states.LoggedIn -= h, nameof(LoggedIn), log);
        _disconnected = new(h => states.Disconnected += h, h => states.Disconnected -= h, nameof(Disconnected), log);
        _screenChanged = new(h => flow.ScreenChanged += h, h => flow.ScreenChanged -= h, nameof(ScreenChanged), log);
        _onlineStateChanged = new(h => flow.OnlineStateChanged += h, h => flow.OnlineStateChanged -= h, nameof(OnlineStateChanged), log);
    }

    public GameLanguage Language => Read().Language;

    public string LanguageCode => Read().Code;

    public bool IsLoggedIn => _states.IsLoggedIn;

    [Obsolete("Use IsLoggedIn.")]
    public bool IsConnectedOnline => IsLoggedIn;

    public event Action? LoggedIn
    {
        add => _loggedIn.Add(value);
        remove => _loggedIn.Remove(value);
    }

    public event Action? Disconnected
    {
        add => _disconnected.Add(value);
        remove => _disconnected.Remove(value);
    }

    public bool HasReached(GameState state) => _states.HasReached(state);

    public Task WhenReached(GameState state, CancellationToken cancellationToken = default)
    {
        if (!cancellationToken.CanBeCanceled)
        {
            return _states.WhenReached(state, _lifetime.Token);
        }

        // Also cancelled when this plugin unloads.
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var task = _states.WhenReached(state, linked.Token);
        task.ContinueWith(static (_, l) => ((CancellationTokenSource)l!).Dispose(), linked,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    public string Version => ExeVersion.Value;

    public int CurrentMode => _flow.CurrentMode;

    public GameScreen CurrentScreen => _flow.CurrentScreen;

    public event Action<GameScreen>? ScreenChanged
    {
        add => _screenChanged.Add(value);
        remove => _screenChanged.Remove(value);
    }

    public OnlineMatchType OnlineMatch => _flow.Online.Match;

    public bool IsSpectating => _flow.Online.IsSpectating;

    public bool IsQueuePaused => _flow.IsQueuePaused();

    public event Action<OnlineState>? OnlineStateChanged
    {
        add => _onlineStateChanged.Add(value);
        remove => _onlineStateChanged.Remove(value);
    }

    public Task<bool> OpenCharacterSelect(CharacterSelectOptions? options = null) =>
        _flow.OpenCharacterSelect(options ?? new CharacterSelectOptions(), _log);

    public Task<bool> StartBattle(BattleOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return _flow.CreateBattle(options, _log);
    }

    public bool IsCustomModeRunning => _modes.IsRunning;

    public Task<bool> StartMode(CustomGameMode mode) => _modes.Start(mode);

    public bool IsLanguageReady => GameLanguageSwitch.IsReady;

    public void SetLanguage(GameLanguage language)
    {
        if (language == GameLanguage.Unknown || !Enum.IsDefined(language))
        {
            throw new ArgumentOutOfRangeException(nameof(language), language, "Not a language the game has.");
        }

        if (!GameLanguageSwitch.IsInstalled)
        {
            Logger.Warning($"Can't switch the game language to {language} on this game version.");
            return;
        }

        lock (_gate)
        {
            _pendingLanguage = language;
            if (_waiting)
            {
                return;
            }

            // Applied from the frame handler, so on the game thread's own stack and only once the game is ready.
            _waiting = true;
            _framework.Update += ApplyPending;
        }
    }

    public void Dispose()
    {
        _framework.Update -= ApplyPending;
        _loggedIn.Dispose();
        _disconnected.Dispose();
        _screenChanged.Dispose();
        _onlineStateChanged.Dispose();
        _modes.Dispose();
        if (!_lifetime.IsCancellationRequested)
        {
            _lifetime.Cancel();
        }
    }

    private void ApplyPending(FrameworkUpdate _)
    {
        if (!GameLanguageSwitch.IsReady)
        {
            return;
        }

        GameLanguage language;
        lock (_gate)
        {
            if (_pendingLanguage is not { } pending)
            {
                return;
            }

            language = pending;
            _pendingLanguage = null;
            _waiting = false;
            _framework.Update -= ApplyPending;
        }

        GameLanguageSwitch.Apply(language);
    }

    /// <summary>The game's language right now, for code without an <see cref="IGame"/>, such as hooks.</summary>
    internal static GameLanguage CurrentLanguage => Read().Language;

    private static (GameLanguage Language, string Code) Read()
    {
        var save = SaveData.Addresses.Instance.Value == 0 ? null : SaveData.Instance();
        return save == null
            ? (GameLanguage.Unknown, string.Empty)
            : save->TextLanguage switch
            {
                TextLanguage.Arabic => (GameLanguage.Arabic, "ar"),
                TextLanguage.German => (GameLanguage.German, "de"),
                TextLanguage.English => (GameLanguage.English, "en"),
                TextLanguage.Spanish => (GameLanguage.Spanish, "es"),
                TextLanguage.SpanishLatinAmerica => (GameLanguage.SpanishLatinAmerica, "es-419"),
                TextLanguage.French => (GameLanguage.French, "fr"),
                TextLanguage.Italian => (GameLanguage.Italian, "it"),
                TextLanguage.Japanese => (GameLanguage.Japanese, "ja"),
                TextLanguage.Korean => (GameLanguage.Korean, "ko"),
                TextLanguage.Polish => (GameLanguage.Polish, "pl"),
                TextLanguage.PortugueseBrazil => (GameLanguage.PortugueseBrazil, "pt-BR"),
                TextLanguage.Russian => (GameLanguage.Russian, "ru"),
                TextLanguage.Thai => (GameLanguage.Thai, "th"),
                TextLanguage.ChineseSimplified => (GameLanguage.ChineseSimplified, "zh-Hans"),
                TextLanguage.ChineseTraditional => (GameLanguage.ChineseTraditional, "zh-Hant"),
                _ => (GameLanguage.Unknown, string.Empty),
            };
    }

    /// <summary>The product version in the exe's file details.</summary>
    private static string ReadVersion()
    {
        try
        {
            return Environment.ProcessPath is { } path
                ? FileVersionInfo.GetVersionInfo(path).ProductVersion?.Trim() ?? string.Empty
                : string.Empty;
        }
        catch (FileNotFoundException)
        {
            return string.Empty;
        }
    }
}
