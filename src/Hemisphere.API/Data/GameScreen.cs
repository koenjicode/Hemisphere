using Hemisphere.Plugin.Services;

namespace Hemisphere.Data;

/// <summary>Screens of the game that <see cref="IGame"/> reports. <see cref="Other"/> covers every screen
/// without a name here.</summary>
public enum GameScreen
{
    Other,
    Title,
    MainMenu,
    SideSelect,
    CharacterSelect,
    StageSelect,

    /// <summary>The loading screen between the selection screens and the battle.</summary>
    Loading,

    /// <summary>A battle, including the one of Practice.</summary>
    Battle,
}
