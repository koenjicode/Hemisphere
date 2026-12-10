namespace Hemisphere.Plugin.Services;

/// <summary>Adds entries to the game's main menu.</summary>
/// <remarks>
/// The game rebuilds the main menu every time it opens, so an added entry appears the next time the main menu
/// opens, and changes to an entry's <see cref="IMainMenuEntry.Enabled"/> or <see cref="IMainMenuEntry.ShowNewIcon"/>
/// show from then on too. Entries are removed when disposed or when the plugin unloads.
/// <para>
/// Menus are picked by the game's own menu id; <see cref="MainMenuId"/> names the tabs. Hemisphere also logs every
/// menu id with its items the first time the main menu is built.
/// </para>
/// </remarks>
public interface IMainMenu : IHemisphereService
{
    /// <summary>Adds an entry to a main menu.</summary>
    /// <param name="menuId">The game's id of the menu to add the entry to.</param>
    /// <param name="options">Label and initial state of the entry.</param>
    IMainMenuEntry AddEntry(int menuId, MainMenuEntryOptions options);

    /// <summary>Adds an entry to a tab this or another plugin created with <see cref="AddTab"/>.</summary>
    IMainMenuEntry AddEntry(IMainMenuTab tab, MainMenuEntryOptions options);

    /// <summary>Adds a tab of the plugin's own after the game's tabs.</summary>
    /// <remarks>Plugin tabs appear in the order they were created, and only while at least one entry is in them,
    /// because the game expects every tab to have items. Dispose the tab to remove it; it is also removed when the
    /// plugin unloads.</remarks>
    /// <param name="title">Text shown on the tab.</param>
    IMainMenuTab AddTab(string title);

    /// <summary>Adds a button to the bar along the bottom of the main menu (Option, Community, ... Quit), which the
    /// game calls shortcuts.</summary>
    /// <remarks>The button goes just before Quit, or after <see cref="MainMenuEntryOptions.AfterItemId"/> when that is
    /// one of the <see cref="MainMenuShortcutId"/> buttons in the bar. For now it shows the game's News icon.
    /// The returned entry's <see cref="IMainMenuEntry.MenuId"/> is <see cref="MainMenuId.Shortcuts"/>.</remarks>
    /// <param name="options">Label and initial state of the button. <see cref="MainMenuEntryOptions.ShowNewIcon"/>
    /// has no effect on the bar.</param>
    IMainMenuEntry AddShortcut(MainMenuEntryOptions options);
}

/// <summary>A main menu tab added with <see cref="IMainMenu.AddTab"/>. Dispose it to remove it.</summary>
public interface IMainMenuTab : IDisposable
{
    /// <summary>Menu id Hemisphere gave the tab; usable with <see cref="IMainMenu.AddEntry(int, MainMenuEntryOptions)"/>.</summary>
    int MenuId { get; }

    /// <summary>Text shown on the tab. Takes effect the next time the game draws it.</summary>
    string Title { get; set; }
}

/// <summary>The game's ids of the main menu tabs, for <see cref="IMainMenu.AddEntry(int, MainMenuEntryOptions)"/>.</summary>
/// <remarks>Ids 4, 5 and 8 are sub menus opened from items of other tabs; the log lists them with their items.</remarks>
public static class MainMenuId
{
    public const int Favorites = 1;
    public const int Story = 2;
    public const int Offline = 3;
    public const int Online = 6;
    public const int Customization = 7;
    public const int Replay = 9;

    /// <summary>Not a game menu id: stands for the bar along the bottom of the main menu.
    /// <see cref="IMainMenu.AddEntry(int, MainMenuEntryOptions)"/> with it is the same as <see cref="IMainMenu.AddShortcut"/>.</summary>
    public const int Shortcuts = -1;
}

/// <summary>The game's item ids of the buttons in the main menu's bottom bar, for
/// <see cref="MainMenuEntryOptions.AfterItemId"/> with <see cref="IMainMenu.AddShortcut"/>.</summary>
/// <remarks>Normally shown in the order Option, Community, Accessibility, PlayData, News, Store, Quit. In some game
/// states the bar only has Option and Accessibility.</remarks>
public static class MainMenuShortcutId
{
    public const int News = 0x1F;
    public const int Store = 0x20;
    public const int Community = 0x21;
    public const int Accessibility = 0x22;
    public const int Option = 0x23;
    public const int PlayData = 0x24;
    public const int Quit = 0x26;
}

/// <summary>What a new main menu entry looks like.</summary>
public sealed class MainMenuEntryOptions
{
    /// <summary>Text shown on the entry.</summary>
    public required string Label { get; init; }

    /// <summary>Text shown while the entry is selected, if the menu shows one. Empty when not set.</summary>
    public string? Description { get; init; }

    /// <summary>When false, choosing the entry shows the game's "not available" message instead of
    /// raising <see cref="IMainMenuEntry.OnTriggered"/>.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Shows the game's "new" icon on the entry.</summary>
    public bool ShowNewIcon { get; init; }

    /// <summary>The game item to put the entry after. The entry goes at the end of the menu when this is null or
    /// the item is not in the menu.</summary>
    public int? AfterItemId { get; init; }
}

/// <summary>An entry added through <see cref="IMainMenu"/>. Dispose it to remove it.</summary>
public interface IMainMenuEntry : IDisposable
{
    /// <summary>Item id Hemisphere gave the entry in the game's menu.</summary>
    int ItemId { get; }

    /// <summary>The menu the entry is in.</summary>
    int MenuId { get; }

    /// <summary>Text shown on the entry. Takes effect the next time the game draws it.</summary>
    string Label { get; set; }

    /// <summary>Text shown while the entry is selected. Takes effect the next time the game draws it.</summary>
    string? Description { get; set; }

    /// <summary>See <see cref="MainMenuEntryOptions.Enabled"/>. Takes effect the next time the main menu opens.</summary>
    bool Enabled { get; set; }

    /// <summary>See <see cref="MainMenuEntryOptions.ShowNewIcon"/>. Takes effect the next time the main menu opens.</summary>
    bool ShowNewIcon { get; set; }

    /// <summary>Raised on the game thread when the player chooses the entry. The menu stays open.</summary>
    /// <remarks>Not raised while the entry has sub options: choosing it opens them instead. An exception thrown by a
    /// handler is logged and does not reach the game.</remarks>
    event Action? OnTriggered;

    /// <summary>Adds a sub option under this entry.</summary>
    /// <remarks>
    /// While the entry has at least one sub option, choosing it opens a sub menu, titled with the entry's label,
    /// that lists them (the game does the same for its own entries with sub menus, and cancel goes back). Sub options
    /// can have sub options of their own. Disposing this entry also disposes its sub options. Takes effect the next
    /// time the main menu opens. Not available on bottom bar buttons.
    /// </remarks>
    /// <param name="options">Label and initial state of the sub option. <see cref="MainMenuEntryOptions.AfterItemId"/>
    /// can name another sub option of this entry.</param>
    IMainMenuEntry AddSubEntry(MainMenuEntryOptions options);
}
