using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>The character and stage lists of the game's Quick Select, for choosing one on any screen. These are not the full
/// character select and stage select screens; <see cref="IGameFlow.OpenCharacterSelect"/> opens those.</summary>
/// <example><code>
/// var fighter = await QuickSelect.ShowCharacterList(new CharacterListOptions { Selected = GameData.Fighters["ANT"] });
/// if (fighter is not null)
/// {
///     Log.Info($"Chose {fighter.Name}.");
/// }
/// </code></example>
/// <remarks>The lists only return the choice. They don't change the player's character or stage, or the running match. The screen
/// they are opened from takes no input meanwhile, and the Practice menu hides. Only one list can be open at a time, including the
/// one of <see cref="IJukebox"/>. Characters and stages the player can't use yet are shown, but can't be chosen.</remarks>
public interface IQuickSelect : IHemisphereService
{
    /// <summary>Opens the character list. Use it on the game thread.</summary>
    /// <returns>The chosen fighter, or null when the player went back. It is also null when the list had to close because the game
    /// went to another screen.</returns>
    /// <exception cref="InvalidOperationException">A list is already open, or the game's is not available.</exception>
    Task<Fighter?> ShowCharacterList(CharacterListOptions options);

    /// <summary>Opens the stage list. Use it on the game thread.</summary>
    /// <returns>The chosen stage, or null when the player went back. It is also null when the list had to close because the game
    /// went to another screen.</returns>
    /// <exception cref="InvalidOperationException">A list is already open, or the game's is not available.</exception>
    Task<Stage?> ShowStageList(StageListOptions options);
}

/// <summary>How <see cref="IQuickSelect.ShowCharacterList"/> looks.</summary>
public sealed class CharacterListOptions
{
    /// <summary>The fighter the cursor starts on. Null or a fighter that isn't in the list starts on the first one.</summary>
    public Fighter? Selected { get; init; }

    /// <summary>The cursor to show. Whoever is using the menus moves it, whichever it is.</summary>
    public CharacterListCursor Cursor { get; init; } = CharacterListCursor.Player1;

    /// <summary>Whether the list is in the centre of the screen instead of in its usual place.</summary>
    public bool IsCentered { get; init; }
}

/// <summary>The two cursors of the character list.</summary>
public enum CharacterListCursor
{
    /// <summary>The 1P cursor.</summary>
    Player1,

    /// <summary>The 2P cursor.</summary>
    Player2,
}

/// <summary>How <see cref="IQuickSelect.ShowStageList"/> looks.</summary>
public sealed class StageListOptions
{
    /// <summary>The stage the cursor starts on. Null or a stage that isn't in the list starts on the first one.</summary>
    public Stage? Selected { get; init; }
}
