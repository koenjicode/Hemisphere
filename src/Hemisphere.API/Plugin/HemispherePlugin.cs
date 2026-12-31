using System.ComponentModel;
using Hemisphere.Data;
using Hemisphere.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Plugin;

/// <summary>
/// The class to start a plugin from. Every service is ready on it (type <c>MainMenu.</c> or <c>Battle.</c> to see what it can
/// do), and it has methods to override for the moments a plugin reacts to, such as <see cref="OnLoad"/> and
/// <see cref="OnUpdate"/>.
/// </summary>
/// <remarks>
/// <para>Hemisphere creates one of each public class made from this one. All the methods here run on the game thread, and only
/// the ones a plugin overrides are connected, so the others cost nothing. An exception in one is written to the log and does
/// not stop the game or other plugins; in <see cref="OnLoad"/> it also turns the plugin off.</para>
/// <para>What a plugin adds through its services (menu entries, event handlers, option rows, widget changes, hooks) is removed
/// automatically when it unloads.</para>
/// <para>The plugin's name comes from <c>Name</c> in its project file. Hooks and memory (<see cref="IGameMemory"/>) are not
/// on this class: ask for them with a <see cref="PluginServiceAttribute"/> property. To start later, once the game is further
/// along, add <see cref="LoadWhenAttribute"/> to the class.</para>
/// </remarks>
/// <example><code>public sealed class MyPlugin : HemispherePlugin
/// {
///     protected override void OnLoad() => Log.Info("Hello from my plugin!");
///
///     protected override void OnRoundStarted(int round) => Log.Info($"Round {round} started.");
/// }</code></example>
public abstract class HemispherePlugin : IHemispherePlugin
{
    // Set by Hemisphere before the plugin's constructor runs, so this must not have an initializer.
    private IPluginServices? _services;
    private bool _loadCalled;

    /// <summary>All the services in one object, to pass to your own classes.</summary>
    protected IPluginServices Services => _services ?? throw new InvalidOperationException(
        $"{GetType().Name} has no services, because it was not created by Hemisphere. Hemisphere creates plugin classes itself.");

    /// <inheritdoc cref="IPluginServices.Plugin"/>
    protected IHemispherePluginInterface Plugin => Services.Plugin;

    /// <inheritdoc cref="IPluginServices.Log"/>
    protected IPluginLog Log => Services.Log;

    /// <inheritdoc cref="IPluginServices.Framework"/>
    protected IFramework Framework => Services.Framework;

    /// <inheritdoc cref="IPluginServices.Game"/>
    protected IGame Game => Services.Game;

    /// <inheritdoc cref="IPluginServices.GameData"/>
    protected IGameData GameData => Services.GameData;

    /// <inheritdoc cref="IPluginServices.Battle"/>
    protected IBattle Battle => Services.Battle;

    /// <inheritdoc cref="IPluginServices.Profile"/>
    protected IProfile Profile => Services.Profile;

    /// <inheritdoc cref="IPluginServices.Audio"/>
    protected IAudio Audio => Services.Audio;

    /// <inheritdoc cref="IPluginServices.MainMenu"/>
    protected IMainMenu MainMenu => Services.MainMenu;

    /// <inheritdoc cref="IPluginServices.PracticeMenu"/>
    protected IPracticeMenu PracticeMenu => Services.PracticeMenu;

    /// <inheritdoc cref="IPluginServices.OptionsMenu"/>
    protected IOptionsMenu OptionsMenu => Services.OptionsMenu;

    /// <inheritdoc cref="IPluginServices.NavBar"/>
    protected INavBar NavBar => Services.NavBar;

    /// <inheritdoc cref="IPluginServices.Modal"/>
    protected IModalGui Modal => Services.Modal;

    /// <inheritdoc cref="IPluginServices.Widgets"/>
    protected IWidgets Widgets => Services.Widgets;

    /// <inheritdoc cref="IPluginServices.Pad"/>
    protected IPadState Pad => Services.Pad;

    /// <summary>Runs once, when the plugin starts. Add menu entries and event handlers here.</summary>
    protected virtual void OnLoad()
    {
    }

    /// <summary>Runs once, when the plugin is turned off, reloaded or removed. Stop what the plugin started on its own here,
    /// such as threads, timers and connections to other programs. What it added through its services is removed for it.</summary>
    /// <remarks>Also runs when <see cref="OnLoad"/> failed part way, so check for null what OnLoad sets up. Does not run when
    /// OnLoad never did. The services still work here.</remarks>
    protected virtual void OnUnload()
    {
    }

    /// <summary>Runs every frame, also in menus and loading screens (<see cref="IFramework.Update"/>).</summary>
    /// <remarks>Keep it short, as the game waits for it. Looking for widgets here is slow: do that in
    /// <see cref="OnScreenOpened"/>.</remarks>
    /// <param name="update">The frame's number, and the time since the last one.</param>
    protected virtual void OnUpdate(FrameworkUpdate update)
    {
    }

    /// <summary>Runs after each frame of a battle, when its results can be read (<see cref="IBattle.PostBattleFrame"/>).</summary>
    /// <remarks>In online matches the game can go back and run a frame again, so the same frame can come more than
    /// once.</remarks>
    protected virtual void OnBattleFrame(BattleFrameUpdate frame)
    {
    }

    /// <summary>Runs when a battle starts, before the intros. Also for a rematch, a restart and Practice
    /// (<see cref="IBattle.BattleStarted"/>).</summary>
    protected virtual void OnBattleStarted()
    {
    }

    /// <summary>Runs when the battle is over, or was left (<see cref="IBattle.BattleEnded"/>).</summary>
    /// <param name="result">Who won, and whether the match was fought to the end.</param>
    protected virtual void OnBattleEnded(BattleEndedEvent result)
    {
    }

    /// <summary>Runs when a round is set up and the fighters are back in their places, before "Fight"
    /// (<see cref="IBattle.RoundStarted"/>).</summary>
    /// <param name="round">The round, from 1.</param>
    protected virtual void OnRoundStarted(int round)
    {
    }

    /// <summary>Runs when the game opens a screen, and once right after <see cref="OnLoad"/> with the screen that is already
    /// open.</summary>
    /// <remarks>For one screen only, <see cref="ScreenOpenedAttribute"/> on a method of your own does the same.</remarks>
    /// <param name="screen">The screen. <see cref="GameScreen.Other"/> for all the ones without a name.</param>
    protected virtual void OnScreenOpened(GameScreen screen)
    {
    }

    /// <summary>Runs when the game leaves a screen, before <see cref="OnScreenOpened"/> runs for the next one.</summary>
    /// <param name="screen">The screen that was left.</param>
    protected virtual void OnScreenClosed(GameScreen screen)
    {
    }

    // The members of IHemispherePlugin, for Hemisphere to call. They are public so that a plugin that writes its own by habit gets
    // a compiler warning (it hides an inherited member) instead of a method that never runs.

    /// <summary>The plugin's name, from its project file.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public string Name => Plugin.Name;

    /// <summary>Called by Hemisphere. Override <see cref="OnLoad"/> instead.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        if (_loadCalled)
        {
            throw new InvalidOperationException("Hemisphere calls Initialize itself, once.");
        }

        _loadCalled = true;
        OnLoad();
        ConnectOverrides();
    }

    /// <summary>Called by Hemisphere. Override <see cref="OnUnload"/> instead.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void Dispose()
    {
        if (_loadCalled)
        {
            _loadCalled = false;
            OnUnload();
        }
    }

    /// <summary>Called by the host before the plugin's constructor.</summary>
    internal void SetServices(IPluginServices services) => _services = services;

    /// <summary>Connects the methods the plugin overrides. The handlers belong to the plugin's services, which remove
    /// them.</summary>
    private void ConnectOverrides()
    {
        if (IsOverridden(OnUpdate))
        {
            Framework.Update += OnUpdate;
        }

        if (IsOverridden(OnBattleFrame))
        {
            Battle.PostBattleFrame += OnBattleFrame;
        }

        if (IsOverridden(OnBattleStarted))
        {
            Battle.BattleStarted += OnBattleStarted;
        }

        if (IsOverridden(OnBattleEnded))
        {
            Battle.BattleEnded += OnBattleEnded;
        }

        if (IsOverridden(OnRoundStarted))
        {
            Battle.RoundStarted += OnRoundStarted;
        }

        var opened = IsOverridden(OnScreenOpened);
        if (!opened && !IsOverridden(OnScreenClosed))
        {
            return;
        }

        var current = Game.CurrentScreen;
        Game.ScreenChanged += screen =>
        {
            var previous = current;
            current = screen;
            if (previous != screen)
            {
                CallScreenMethod(OnScreenClosed, previous);
                CallScreenMethod(OnScreenOpened, screen);
            }
        };

        if (opened)
        {
            CallScreenMethod(OnScreenOpened, current);
        }
    }

    /// <summary>Whether <paramref name="method"/>, one of the virtual methods above, is the plugin's own version.</summary>
    private static bool IsOverridden(Delegate method) => method.Method.DeclaringType != typeof(HemispherePlugin);

    /// <summary>Calls it and logs an exception, so that a failing OnScreenClosed doesn't hold back OnScreenOpened.</summary>
    private void CallScreenMethod(Action<GameScreen> method, GameScreen screen)
    {
        try
        {
            method(screen);
        }
        catch (Exception ex)
        {
            Log.Error($"{method.Method.Name}({screen}) threw.", ex);
        }
    }
}
