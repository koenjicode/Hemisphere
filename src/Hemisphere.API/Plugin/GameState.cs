using Hemisphere.Plugin.Services;

namespace Hemisphere.Plugin;

/// <summary>
/// Points in the game's start-up and online status that a plugin can wait for, with <see cref="LoadWhenAttribute"/>
/// before <see cref="IHemispherePlugin.Initialize"/> runs, or with <see cref="IGame.WhenReached"/> afterwards.
/// </summary>
/// <remarks>Every state but <see cref="LoggedIn"/> stays reached once it has been reached.</remarks>
public enum GameState
{
    /// <summary>The game thread is running: the first engine tick. Plugins without <see cref="LoadWhenAttribute"/>
    /// start here.</summary>
    GameThread,

    /// <summary>The game has loaded its text tables in the language it starts in (from Steam), so
    /// <see cref="IGame.Language"/> is final, <see cref="IGame.SetLanguage"/> sticks and game text lookups
    /// (<c>HemisphereText.Game</c>) resolve. Same as <see cref="IGame.IsLanguageReady"/>.</summary>
    TextReady,

    /// <summary>The title screen has been shown (or the game went past it to the main menu).</summary>
    TitleReached,

    /// <summary>The main menu has been shown.</summary>
    MainMenuReached,

    /// <summary>The game is logged in to its online service now (<see cref="IGame.IsLoggedIn"/>). Unlike the other
    /// states this one can be lost again; see <see cref="IGame.OnDisconnected"/>.</summary>
    LoggedIn,
}
