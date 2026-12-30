using System.Diagnostics.CodeAnalysis;
using Hemisphere.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Plugin;

/// <summary>
/// Everything Hemisphere gives one plugin, in one object: <see cref="HemispherePlugin.Services"/>. Pass it to your own classes,
/// such as a game mode or a screen, and they can use every service the plugin can.
/// </summary>
/// <remarks>What a class registers through it belongs to the plugin, and is removed when the plugin unloads.</remarks>
/// <example><code>public sealed class SurvivalMode(IPluginServices services) : CustomGameMode { ... }</code></example>
public interface IPluginServices
{
    /// <summary>The plugin itself: its name, its folder and the keys it saves.</summary>
    IHemispherePluginInterface Plugin { get; }

    /// <summary>Writes to <c>Hemisphere.log</c>.</summary>
    IPluginLog Log { get; }

    /// <summary>The game loop: a call each frame, and running code on the game thread.</summary>
    IFramework Framework { get; }

    /// <summary>The game itself: its language, screen and login, and starting battles and game modes.</summary>
    IGame Game { get; }

    /// <summary>The game's fighters and stages.</summary>
    IGameData GameData { get; }

    /// <summary>The running battle: its fighters, round and time, and what happens in it.</summary>
    IBattle Battle { get; }

    /// <summary>The player's options and stats.</summary>
    IProfile Profile { get; }

    /// <summary>Music and menu sounds.</summary>
    IAudio Audio { get; }

    /// <summary>Entries and tabs in the main menu.</summary>
    IMainMenu MainMenu { get; }

    /// <summary>Entries in the menu of Practice mode.</summary>
    IPracticeMenu PracticeMenu { get; }

    /// <summary>Rows and pages in the Options menu.</summary>
    IOptionsMenu OptionsMenu { get; }

    /// <summary>Button prompts along the bottom of the screen.</summary>
    INavBar NavBar { get; }

    /// <summary>The game's own message boxes, text entry, and character and stage lists.</summary>
    IModalGui Modal { get; }

    /// <summary>The game's widgets, and screens of the plugin's own.</summary>
    IWidgets Widgets { get; }

    /// <summary>The menu buttons being pressed.</summary>
    IPadState Pad { get; }

    /// <summary>Gets a service by its type. For the ones without a property here, such as <see cref="IGameMemory"/>, and for
    /// services a plugin can do without.</summary>
    /// <returns>False when this version of Hemisphere does not provide it.</returns>
    /// <remarks>A plugin class can also ask for one with a <see cref="PluginServiceAttribute"/> property.</remarks>
    /// <example><code>if (Services.TryGetService&lt;IGameMemory&gt;(out var memory)) { ... }</code></example>
    bool TryGetService<T>([NotNullWhen(true)] out T? service) where T : class, IHemisphereService;
}
