using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>The game itself: its language, version and connection. Can be used from any thread.</summary>
public interface IGame : IHemisphereService
{
    /// <summary>Removes every handler this plugin added to this service's events. The events keep working, so handlers
    /// can be added again afterwards.</summary>
    void UnbindAll();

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
}
