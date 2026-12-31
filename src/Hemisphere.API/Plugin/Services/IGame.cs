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

    /// <summary>Switches the game's texts to <paramref name="language"/>. Text that is already on screen may only change when
    /// its screen opens again.</summary>
    /// <remarks>Can be called from any thread, also while the game is starting: the switch then waits until the game is ready,
    /// and a later call replaces it. The game starts in its Steam language each time, so set a saved choice again on every
    /// start.</remarks>
    /// <param name="language">Any language but <see cref="GameLanguage.Unknown"/>.</param>
    void SetLanguage(GameLanguage language);

    /// <summary>The game is logged in to its online service, so the main menu's online entries can be used. This does
    /// not mean that an online match is running. The same check the main menu makes.</summary>
    bool IsLoggedIn { get; }

    /// <summary>Old name of <see cref="IsLoggedIn"/>.</summary>
    [Obsolete("Use IsLoggedIn. IsConnectedOnline will be removed in a later version.")]
    bool IsConnectedOnline { get; }

    /// <summary>Raised on the game thread when the game logs in to its online service.</summary>
    /// <remarks>Not raised for a login that happened before the handler was added: check <see cref="IsLoggedIn"/> too, or use
    /// <see cref="WhenReached"/> with <see cref="GameState.LoggedIn"/>.</remarks>
    event Action? LoggedIn;

    /// <summary>Raised on the game thread when the game loses its online login.</summary>
    /// <remarks>A short drop the game recovers from shows as this event followed by <see cref="LoggedIn"/>.</remarks>
    event Action? Disconnected;

    /// <summary>True when the game has reached <paramref name="state"/> (for <see cref="GameState.LoggedIn"/>: is
    /// logged in now).</summary>
    bool HasReached(GameState state);

    /// <summary>Completes once the game has reached <paramref name="state"/>, on the game thread; at once when it already
    /// has.</summary>
    /// <remarks>Cancelled by <paramref name="cancellationToken"/> and when the plugin unloads.</remarks>
    Task WhenReached(GameState state, CancellationToken cancellationToken = default);

    /// <summary>The game's version, such as <c>3.03</c>. Empty when it can't be read.</summary>
    string Version { get; }

    /// <summary>The game mode running now, as the game's mode ID (0 before the first update). PolarisStructs'
    /// <c>GameMode</c> has names for the known ones.</summary>
    int CurrentMode { get; }

    /// <summary>The screen running now.</summary>
    GameScreen CurrentScreen { get; }

    /// <summary>Raised on the game thread when <see cref="CurrentScreen"/> changes.</summary>
    event Action<GameScreen>? ScreenChanged;

    /// <summary>The online match the player is in, from when the game moves to it until the player is back in the lobby or the
    /// menus, loading screens and rematches included. <see cref="OnlineMatchType.None"/> offline and in the lobby.</summary>
    OnlineMatchType OnlineMatch { get; }

    /// <summary>The player is watching someone else's online match (spectating), not playing in it.</summary>
    bool IsSpectating { get; }

    /// <summary>The player is looking for an online match, and the search is paused: the Practice menu is open while waiting in
    /// Practice, or the game paused the search in the Fight Lounge. False when there is no search. Use it on the game
    /// thread.</summary>
    /// <remarks>If the Practice menu opens when an opponent was already found, the match can still start.</remarks>
    bool IsQueuePaused { get; }

    /// <summary>Raised on the game thread when <see cref="OnlineMatch"/> or <see cref="IsSpectating"/> changes.</summary>
    event Action<OnlineState>? OnlineStateChanged;

    /// <summary>Opens character select from the main menu, as the game's own entry for that mode does: the menu closes, and
    /// the mode runs its usual screens.</summary>
    /// <param name="options">The choices; null uses the defaults (Versus, Player vs CPU).</param>
    /// <remarks>Only works while the main menu is shown.</remarks>
    /// <returns>A task that completes on the game thread: true once the menu has taken the choice, or false when it can't.
    /// That is when another screen is open, the mode doesn't have that type, the menu already made a choice, a newer request
    /// replaced this one, or the game version is not supported.</returns>
    Task<bool> OpenCharacterSelect(CharacterSelectOptions? options = null);

    /// <summary>Starts a match without the selection screens. The game goes to the loading screen, then the battle, and
    /// carries on as usual after it.</summary>
    /// <remarks>Works on the main menu, and on character select or stage select in Versus, Tekken Ball and Practice. Practice
    /// can only be started from the main menu or from Practice itself. The IDs are not checked against the game's
    /// lists.</remarks>
    /// <returns>A task that completes with true once the loading screen opens, or false when it can't: on another screen or
    /// mode, when a newer request replaced this one, or on a game version that is not supported.</returns>
    Task<bool> StartBattle(BattleOptions options);

    /// <summary>Whether a custom mode, from any plugin, is running.</summary>
    bool IsCustomModeRunning { get; }

    /// <summary>Starts <paramref name="mode"/>, usually from a main menu entry's <see cref="IMainMenuItem.Triggered"/>. The
    /// main menu stays open until the mode asks for its first screen. Can be called from any thread.</summary>
    /// <remarks>The mode ends when <see cref="CustomGameMode.RunAsync"/> returns, which takes the player back to the main
    /// menu, or when the player leaves for another game mode. Errors in the mode are logged, not thrown here.</remarks>
    /// <returns>A task that completes with true when the mode has ended, or false when it could not start: another custom mode
    /// is running, the main menu is not open, or its <see cref="CustomGameMode.Base"/> or the game version is not
    /// supported.</returns>
    Task<bool> StartMode(CustomGameMode mode);
}
