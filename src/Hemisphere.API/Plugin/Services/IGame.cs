using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>The game itself: its language, version and connection. Can be used from any thread.</summary>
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

    /// <summary>The game is connected to its online service, so the main menu's online entries can be used. This does not
    /// mean that an online match is running.</summary>
    bool IsConnectedOnline { get; }

    /// <summary>The game's version, such as <c>3.03</c>. Empty when it can't be read.</summary>
    string Version { get; }
}
