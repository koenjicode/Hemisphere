using Hemisphere.Data;
using Hemisphere.Plugin.Services;

namespace Hemisphere.UI;

/// <summary>How <see cref="IModalGui.ShowCharacterList"/> looks.</summary>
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

/// <summary>How <see cref="IModalGui.ShowStageList"/> looks.</summary>
public sealed class StageListOptions
{
    /// <summary>The stage the cursor starts on. Null or a stage that isn't in the list starts on the first one.</summary>
    public Stage? Selected { get; init; }
}
