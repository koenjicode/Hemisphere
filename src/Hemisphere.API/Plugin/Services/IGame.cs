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

    /// <summary>The game is connected to its online service, so the main menu's online entries can be used. This does not
    /// mean that an online match is running.</summary>
    bool IsConnectedOnline { get; }

    /// <summary>The game's version, such as <c>3.03</c>. Empty when it can't be read.</summary>
    string Version { get; }
}
