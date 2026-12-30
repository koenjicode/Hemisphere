using Hemisphere.Data;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Host-wide tracking of the <see cref="GameState"/>s plugins wait for, and of the online login. Checked once a frame on
/// the game thread, so one check serves every plugin; <see cref="Changed"/>, <see cref="LoggedIn"/> and
/// <see cref="Disconnected"/> are raised from there.
/// </summary>
/// <remarks>Not a Hemisphere service itself: plugins reach it through their <see cref="IGame"/>.</remarks>
internal sealed class GameStates
{
    private readonly Framework _framework;
    private readonly GameFlowHooks _flow;
    private readonly MainMenuHooks _mainMenu;
    private readonly List<Waiter> _waiters = [];
    private readonly Lock _gate = new();
    private volatile bool _textReady;
    private volatile bool _titleReached;
    private volatile bool _mainMenuReached;
    private volatile bool _loggedIn;
    private bool _warnedNoText;

    private sealed record Waiter(GameState State, TaskCompletionSource Completion, CancellationTokenRegistration Registration);

    public GameStates(Framework framework, GameFlowHooks flow, MainMenuHooks mainMenu)
    {
        _framework = framework;
        _flow = flow;
        _mainMenu = mainMenu;
        framework.Update += Tick;
    }

    /// <summary>Raised on the game thread after a frame in which any state changed.</summary>
    public event Action? Changed;

    /// <summary>Raised on the game thread when the game logs in.</summary>
    public event Action? LoggedIn;

    /// <summary>Raised on the game thread when the game loses its login.</summary>
    public event Action? Disconnected;

    public bool IsLoggedIn => _mainMenu.IsOnline();

    /// <summary>The state now. Sticky states are also checked live, so this is right before the first frame too.</summary>
    public bool HasReached(GameState state) => state switch
    {
        GameState.GameThread => _framework.HasGameThread,
        GameState.TextReady => _textReady || IsTextReadyNow(),
        GameState.TitleReached => _titleReached || _mainMenuReached || _flow.CurrentScreen is GameScreen.Title or GameScreen.MainMenu,
        GameState.MainMenuReached => _mainMenuReached || _flow.CurrentScreen == GameScreen.MainMenu,
        GameState.LoggedIn => IsLoggedIn,
        _ => false,
    };

    /// <summary>Completes once <paramref name="state"/> holds; see <see cref="IGame.WhenReached"/>.</summary>
    public Task WhenReached(GameState state, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "Not a game state.");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        if (HasReached(state))
        {
            return Task.CompletedTask;
        }

        // Continuations go through the game thread's context (or the pool), never inline inside Tick.
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            var registration = cancellationToken.Register(() =>
            {
                lock (_gate)
                {
                    _waiters.RemoveAll(w => w.Completion == completion);
                }

                completion.TrySetCanceled(cancellationToken);
            });
            _waiters.Add(new Waiter(state, completion, registration));
        }

        return completion.Task;
    }

    private void Tick(FrameworkUpdate _)
    {
        var changed = false;
        if (!_textReady && IsTextReadyNow())
        {
            _textReady = true;
            changed = true;
            Logger.Info("Game state: text ready.");
        }

        var screen = _flow.CurrentScreen;
        if (!_titleReached && screen is GameScreen.Title or GameScreen.MainMenu)
        {
            _titleReached = true;
            changed = true;
            Logger.Info("Game state: title reached.");
        }

        if (!_mainMenuReached && screen == GameScreen.MainMenu)
        {
            _mainMenuReached = true;
            changed = true;
            Logger.Info("Game state: main menu reached.");
        }

        var loggedIn = IsLoggedIn;
        if (loggedIn != _loggedIn)
        {
            _loggedIn = loggedIn;
            changed = true;
            Logger.Info(loggedIn ? "Game state: logged in." : "Game state: login lost.");
            Raise(loggedIn ? LoggedIn : Disconnected, loggedIn ? nameof(LoggedIn) : nameof(Disconnected));
        }

        if (!changed)
        {
            return;
        }

        CompleteWaiters();
        Raise(Changed, nameof(Changed));
    }

    /// <summary>The language switch's own check. On a game version without it, the title screen stands in, as the
    /// game loads its texts before it.</summary>
    private bool IsTextReadyNow()
    {
        if (GameLanguageSwitch.IsInstalled)
        {
            return GameLanguageSwitch.IsReady;
        }

        if (!_warnedNoText)
        {
            _warnedNoText = true;
            Logger.Warning("No text manager on this game version: GameState.TextReady is taken from the title screen.");
        }

        return _titleReached || _mainMenuReached;
    }

    private void CompleteWaiters()
    {
        List<Waiter> done = [];
        lock (_gate)
        {
            for (var i = _waiters.Count - 1; i >= 0; i--)
            {
                if (HasReached(_waiters[i].State))
                {
                    done.Add(_waiters[i]);
                    _waiters.RemoveAt(i);
                }
            }
        }

        foreach (var waiter in done)
        {
            waiter.Registration.Dispose();
            waiter.Completion.TrySetResult();
        }
    }

    private static void Raise(Action? handlers, string name)
    {
        // Plugin handlers are wrapped by ScopedEvent; this only guards the host's own.
        try
        {
            handlers?.Invoke();
        }
        catch (Exception ex)
        {
            Logger.Error($"Game state {name} handler threw.", ex);
        }
    }
}
