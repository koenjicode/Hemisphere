using Hemisphere.Data;
using Hemisphere.GameModes;
using Hemisphere.Menus;

namespace Hemisphere.Plugin.Services;

/// <summary>The game itself: its language, version and connection, the mode and screen running now, and starting battles and
/// game modes. Can be used from any thread.</summary>
public interface IGame : IHemisphereService
{
    /// <summary>The language of the game's texts. It comes from the game's language in Steam each time the game starts.
    /// </summary>
    GameLanguage Language { get; }

    /// <summary><see cref="Language"/> as a culture code, such as <c>en</c>, <c>pt-BR</c> or <c>zh-Hans</c>. Works with
    /// <see cref="System.Globalization.CultureInfo.GetCultureInfo(string)"/>. Empty when the language is not known.</summary>
    string LanguageCode { get; }

    /// <summary>The game has loaded its texts and set the language it starts in (from Steam). Before that,
    /// <see cref="Language"/> can still change by itself.</summary>
    bool IsLanguageReady { get; }

    /// <summary>Switches the game's texts to <paramref name="language"/>, as the game does itself: the text tables, the
    /// text on screen and the Unreal culture. Text the game has already put on screen may only change when its screen
    /// opens again.</summary>
    /// <remarks>Can be called from any thread, also from <c>Initialize</c>: while the game is still loading its texts or
    /// setting its own language (from Steam), the switch waits and happens once the game is ready. The game starts in its
    /// Steam language each time, so a plugin that keeps a choice sets it again on every start. A later call replaces a
    /// switch that is still waiting.</remarks>
    /// <param name="language">Any language but <see cref="GameLanguage.Unknown"/>.</param>
    void SetLanguage(GameLanguage language);

    /// <summary>The game is logged in to its online service, so the main menu's online entries can be used. This does
    /// not mean that an online match is running. The same check the main menu makes.</summary>
    bool IsLoggedIn { get; }

    /// <summary>Old name of <see cref="IsLoggedIn"/>.</summary>
    [Obsolete("Use IsLoggedIn. IsConnectedOnline will be removed in a later version.")]
    bool IsConnectedOnline { get; }

    /// <summary>Raised on the game thread when the game logs in to its online service (<see cref="IsLoggedIn"/> turns
    /// true).</summary>
    /// <remarks>Not raised for a login that happened before the handler was added: check <see cref="IsLoggedIn"/> too,
    /// or use <see cref="WhenReached"/> with <see cref="GameState.LoggedIn"/>.</remarks>
    event Action? OnLogin;

    /// <summary>Raised on the game thread when the game loses its online login (<see cref="IsLoggedIn"/> turns false
    /// after having been true). Not raised at start when the game never logged in.</summary>
    /// <remarks>Read from the same status the main menu checks, once a frame. A short drop the game recovers from shows
    /// as <see cref="OnDisconnected"/> followed by <see cref="OnLogin"/>.</remarks>
    event Action? OnDisconnected;

    /// <summary>True when the game has reached <paramref name="state"/> (for <see cref="GameState.LoggedIn"/>: is
    /// logged in now).</summary>
    bool HasReached(GameState state);

    /// <summary>Completes once the game has reached <paramref name="state"/>: at once when it already has, otherwise on
    /// the game thread on the frame it does.</summary>
    /// <remarks>The "ready now, else wait" check in one call. Cancelled by <paramref name="cancellationToken"/> and
    /// when the plugin unloads. Inside <see cref="IFramework.Run(Func{Task}, CancellationToken)"/> the code after
    /// <c>await</c> runs on the game thread.</remarks>
    Task WhenReached(GameState state, CancellationToken cancellationToken = default);

    /// <summary>The game's version, such as <c>3.03</c>. Empty when it can't be read.</summary>
    string Version { get; }

    /// <summary>The game mode running now, as the game's mode ID (0 before the first update).</summary>
    int CurrentMode { get; }

    /// <summary>The screen running now.</summary>
    GameScreen CurrentScreen { get; }

    /// <summary>Raised on the game thread when <see cref="CurrentScreen"/> changes.</summary>
    event Action<GameScreen>? ScreenChanged;

    /// <summary>
    /// The online match the player is in: <see cref="OnlineMatchType.None"/> offline and in the online lobby, the kind
    /// of match from when the game moves to it until the player is back in the lobby or the menus. Read from the
    /// game's own matching state, so it covers the match's loading screen, battles and rematches.
    /// </summary>
    OnlineMatchType OnlineMatch { get; }

    /// <summary>The player is watching someone else's online match (spectating), not playing in it.</summary>
    bool IsSpectating { get; }

    /// <summary>Raised on the game thread when <see cref="OnlineMatch"/> or <see cref="IsSpectating"/> changes.</summary>
    event Action<OnlineState>? OnlineStateChanged;

    /// <summary>
    /// Opens character select from the main menu: the menu plays its exit, the game switches to the mode
    /// <paramref name="options"/> picks, and that mode sets up the players and opens its first screen.
    /// </summary>
    /// <param name="options">The choices; null uses the defaults (Versus, Player vs CPU, the game's own Assist Setting prompt).</param>
    /// <remarks>
    /// Character select opens the way the main menu's own items open it (the select sound and short wait have already
    /// happened when a menu entry's handler runs): the menu plays its exit, then the chosen mode runs its own screens
    /// (in Versus Player vs CPU, side select comes first, then character select, stage select, the loading screen, the
    /// battle and the after-battle menu). For now this only works while the main menu is shown. The request is applied
    /// on the game's next screen update; the task completes with true once the menu was given the choice, or false when
    /// it could not be (not on the main menu, a type the mode doesn't have, the menu already made a choice, a newer
    /// request replaced it, or the game version is not supported). The task completes on the game thread.
    /// </remarks>
    Task<bool> OpenCharacterSelect(CharacterSelectOptions? options = null);

    /// <summary>
    /// Sets up a match and starts it: fills both players' fighters, the sides and the stage into the player slots and
    /// the match settings (as character select and stage select do), then changes to the loading screen and fills
    /// the mode's rules, as the mode itself does after its selection screens. The loading screen loads both fighters and the stage, then
    /// the battle starts; afterwards the mode carries on as usual (after-battle menu, rematch).
    /// </summary>
    /// <remarks>
    /// Works on the main menu, and on character select or stage select in Versus, Tekken Ball and Practice; Practice
    /// can only be started from the main menu or from Practice itself. From the main menu, or when
    /// <see cref="BattleOptions.Mode"/> and <see cref="BattleOptions.Type"/> don't match what is running, the game first
    /// switches to that mode, which then starts on the loading screen instead of side select or character select. The request is applied on the
    /// game's next screen update; the task completes with true once the match was filled in and the loading screen
    /// opened, false otherwise (another screen or mode, a newer request replaced it, or the game version is not
    /// supported). The IDs are not checked against the game's lists.
    /// </remarks>
    Task<bool> StartBattle(BattleOptions options);

    /// <summary>Whether a custom mode, from any plugin, is running.</summary>
    bool IsCustomModeRunning { get; }

    /// <summary>
    /// Starts <paramref name="mode"/>, usually from a main menu entry's <see cref="IMainMenuItem.OnTriggered"/>. The
    /// main menu stays open until the mode asks for its first screen.
    /// </summary>
    /// <remarks>
    /// One custom mode runs at a time. The mode ends when <see cref="CustomGameMode.RunAsync"/> returns, which takes the
    /// player back to the main menu, or when the player leaves for another game mode. Can be called from any thread.
    /// </remarks>
    /// <returns>A task that completes when the mode has ended: true, or false when it could not start (another custom
    /// mode is running, the main menu is not open, its <see cref="CustomGameMode.Base"/> is not supported yet, or the game
    /// version is not supported). Errors in the mode are logged, not thrown here.</returns>
    Task<bool> StartMode(CustomGameMode mode);
}
