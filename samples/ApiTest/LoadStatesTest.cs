using Hemisphere;
using Hemisphere.IoC;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace ApiTest;

/// <summary>A second plugin in the ApiTest assembly that tries plugin load states: it waits for the main menu before it
/// initialises, logs login and disconnect, a screen method, and a <see cref="IGame.WhenReached"/> wait. Results go to
/// <c>Hemisphere.log</c>; check by eye.</summary>
/// <remarks>Expected: "waiting for MainMenuReached" at start-up, then "Initialize ran" when the main menu first shows,
/// followed at once by "main menu opened"; logging in later logs "OnLogin" and "WhenReached(LoggedIn) completed",
/// and pulling the network logs "OnDisconnected".</remarks>
[LoadWhen(GameState.MainMenuReached)]
public sealed class LoadStatesTest : IHemispherePlugin
{
    [PluginService] private IPluginLog Log { get; set; } = null!;
    [PluginService] private IFramework Framework { get; set; } = null!;
    [PluginService] private IGame Game { get; set; } = null!;

    public string Name => "API Test: load states";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        Log.Info($"Load states: Initialize ran. TextReady {Game.HasReached(GameState.TextReady)}, " +
                 $"TitleReached {Game.HasReached(GameState.TitleReached)}, " +
                 $"MainMenuReached {Game.HasReached(GameState.MainMenuReached)}, logged in {Game.IsLoggedIn}.");
        Game.OnLogin += LogLogin;
        Game.OnDisconnected += LogDisconnected;

        _ = Framework.Run(async () =>
        {
            await Game.WhenReached(GameState.LoggedIn);
            Log.Info($"Load states: WhenReached(LoggedIn) completed; on the game thread {Framework.IsGameThread}.");
        });
    }

    private void LogLogin() => Log.Info("Load states: OnLogin.");

    private void LogDisconnected() => Log.Info("Load states: OnDisconnected.");

    [ScreenOpened(GameScreen.MainMenu)]
    private void OnMainMenuOpened() => Log.Info("Load states: main menu opened.");

    [ScreenClosed(GameScreen.MainMenu)]
    private void OnMainMenuClosed(GameScreen screen) => Log.Info($"Load states: left the main menu ({screen}).");

    public void Dispose()
    {
        // Also runs when Initialize never did (the main menu never showed); removing handlers never added is harmless.
        Game.OnLogin -= LogLogin;
        Game.OnDisconnected -= LogDisconnected;
    }
}
