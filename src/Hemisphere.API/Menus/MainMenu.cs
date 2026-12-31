using System.Runtime.CompilerServices;
using Hemisphere.Plugin.Services;
using Hemisphere.Utility;

namespace Hemisphere.Menus;

/// <summary>What a new main menu tab looks like.</summary>
public sealed class MainMenuTabOptions
{
    /// <summary>Text shown on the tab.</summary>
    public required HemisphereText Title { get; init; }

    /// <summary>When true, every entry in the tab acts as if it had
    /// <see cref="MainMenuItemOptions.RequiresInternetAccess"/>.</summary>
    public bool RequiresInternetAccess { get; init; }
}

/// <summary>A main menu tab added with <see cref="IMainMenu.AddTab(MainMenuTabOptions)"/>. Dispose it to remove it.</summary>
public interface IMainMenuTab : IDisposable
{
    /// <summary>Menu id Hemisphere gave the tab; usable with
    /// <see cref="IMainMenu.AddEntry(int, MainMenuEntryOptions)"/>.</summary>
    int MenuId { get; }

    /// <summary>Text shown on the tab. Takes effect the next time the game draws it.</summary>
    HemisphereText Title { get; set; }

    /// <summary>See <see cref="MainMenuTabOptions.RequiresInternetAccess"/>. Takes effect the next time the main menu
    /// opens.</summary>
    bool RequiresInternetAccess { get; set; }
}

/// <summary>The game's ids of the main menu tabs, for <see cref="IMainMenu.AddEntry(int, MainMenuEntryOptions)"/>.</summary>
/// <remarks>Ids 4, 5 and 8 are sub menus opened from items of other tabs; see the note on ids at
/// <see cref="IMainMenu"/>.</remarks>
public static class MainMenuTabId
{
    public const int Favorites = 1;
    public const int Story = 2;
    public const int Offline = 3;
    public const int Customization = 6;
    public const int Online = 7;
    public const int Replay = 9;

    /// <summary>Not a game menu id: stands for the bar along the bottom of the main menu.
    /// <see cref="IMainMenu.AddEntry(int, MainMenuEntryOptions)"/> with it is the same as
    /// <see cref="IMainMenu.AddShortcut"/>.</summary>
    public const int Shortcuts = -1;
}

/// <summary>The game's item ids of the buttons in the main menu's bottom bar, for
/// <see cref="MainMenuItemOptions.AfterItemId"/> with <see cref="IMainMenu.AddShortcut"/>.</summary>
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

/// <summary>What <see cref="MainMenuEntryOptions"/> and <see cref="MainMenuSubEntryOptions"/> have in common.</summary>
public abstract class MainMenuItemOptions
{
    private protected MainMenuItemOptions()
    {
    }

    /// <summary>Text shown on the entry.</summary>
    public required HemisphereText Label { get; init; }

    /// <summary>Text shown while the entry is selected, if the menu shows one. Empty when not set.</summary>
    public HemisphereText? Description { get; init; }

    /// <summary>When false, the entry is greyed out, and choosing it shows the game's "not available" message instead of
    /// raising <see cref="IMainMenuItem.Triggered"/> or opening its sub menu.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>When true, the entry and its sub entries are only available while the game is connected to its online service.
    /// Without a connection it is greyed out, and choosing it shows the game's "Online Mode" message, which offers to log
    /// in.</summary>
    /// <remarks>After logging in the player is back on the main menu and has to choose the entry again. When the connection is
    /// lost with the menu open, the entry may only turn grey the next time it opens. <see cref="Enabled"/> wins over
    /// this.</remarks>
    public bool RequiresInternetAccess { get; init; }

    /// <summary>When false, the entry is left out of the menu, along with its sub entries.</summary>
    public bool Visible { get; init; } = true;

    /// <summary>Shows the game's "new" icon on the entry.</summary>
    public bool ShowNewIcon { get; init; }

    /// <summary>The game item to put the entry after. The entry goes at the end of the menu when this is null or
    /// the item is not in the menu.</summary>
    public int? AfterItemId { get; init; }

    /// <summary>What the main menu does when the entry is chosen. <see cref="MenuTransition.Wipe"/> plays the game's
    /// full-screen wipe, and the wipe back once the entry's handlers, modals and screens are done.
    /// <see cref="MenuTransition.None"/> leaves the menu on screen. Null does what the game does: entries in a tab or sub menu
    /// wipe, bottom bar buttons don't.</summary>
    public MenuTransition? Transition { get; init; }

    /// <summary>Runs when the player chooses the entry. To await something, use <see cref="OnTriggeredAsync"/>.</summary>
    /// <exception cref="ArgumentException">The handler is an <c>async</c> lambda or method.</exception>
    public Action? OnTriggered
    {
        get;
        init => field = Handlers.CheckNotAsync(value, nameof(OnTriggeredAsync));
    }

    /// <summary>As <see cref="OnTriggered"/>, for a handler that awaits something, such as a modal: added to
    /// <see cref="IMainMenuItem.TriggeredAsync"/>.</summary>
    public Func<Task>? OnTriggeredAsync { get; init; }

    /// <summary>Handler added to <see cref="IMainMenuItem.Hovered"/> when the entry is created.</summary>
    public Action? OnHovered
    {
        get;
        init => field = Handlers.CheckNotAsync(value, null);
    }
}

/// <summary>What a new main menu entry looks like.</summary>
public sealed class MainMenuEntryOptions : MainMenuItemOptions
{
    /// <summary>Entries of the sub menu that choosing this entry opens. Not available on bottom bar buttons or inside sub
    /// menus. <see cref="IMainMenuEntry.SubEntries"/> changes them later.</summary>
    public IReadOnlyList<MainMenuSubEntryOptions> SubEntries { get; init; } = [];

    /// <summary>Shows the game's event icon, a clock, on the entry. With <see cref="MainMenuItemOptions.ShowNewIcon"/> on too,
    /// the game fades between both icons. Only for entries in a tab.</summary>
    public bool ShowEventIcon { get; init; }

    /// <summary>Text of the game's event banner after the entry's label, such as "EVENT". Null shows no banner. Only for
    /// entries in a tab.</summary>
    public HemisphereText? BannerText { get; init; }
}

/// <summary>What a new entry of a sub menu looks like. It can't have sub entries of its own, because the game has no
/// sub menus inside sub menus.</summary>
public sealed class MainMenuSubEntryOptions : MainMenuItemOptions;

/// <summary>An entry of the main menu or of a sub menu: an <see cref="IMainMenuEntry"/>, or one of its
/// <see cref="IMainMenuEntry.SubEntries"/>. Dispose it to remove it.</summary>
public interface IMainMenuItem : IDisposable
{
    /// <summary>Item id Hemisphere gave the entry in the game's menu.</summary>
    int ItemId { get; }

    /// <summary>The menu the entry is in.</summary>
    int MenuId { get; }

    /// <summary>Text shown on the entry, in the game's language when the game draws it. Takes effect the next time the
    /// game draws it.</summary>
    HemisphereText Label { get; set; }

    /// <summary>Text shown while the entry is selected, in the game's language when the game draws it. Takes effect the
    /// next time the game draws it.</summary>
    HemisphereText? Description { get; set; }

    /// <summary>See <see cref="MainMenuItemOptions.Enabled"/>. Takes effect the next time the main menu opens.</summary>
    bool Enabled { get; set; }

    /// <summary>See <see cref="MainMenuItemOptions.RequiresInternetAccess"/>. Takes effect the next time the main menu
    /// opens.</summary>
    bool RequiresInternetAccess { get; set; }

    /// <summary>See <see cref="MainMenuItemOptions.Visible"/>. Takes effect the next time the main menu opens.</summary>
    bool Visible { get; set; }

    /// <summary>See <see cref="MainMenuItemOptions.ShowNewIcon"/>. Takes effect the next time the main menu opens.</summary>
    bool ShowNewIcon { get; set; }

    /// <summary>See <see cref="MainMenuItemOptions.Transition"/>. Takes effect the next time the entry is chosen.</summary>
    MenuTransition? Transition { get; set; }

    /// <summary>Raised on the game thread when the player chooses the entry. Not raised while it has visible sub entries:
    /// choosing it opens them instead.</summary>
    event Action? Triggered;

    /// <summary>As <see cref="Triggered"/>, for handlers that await something; awaits continue on the game thread.</summary>
    /// <remarks>The menu only waits for them while a modal or plugin screen they opened is showing.</remarks>
    event Func<Task>? TriggeredAsync;

    /// <summary>Raised on the game thread each time the cursor moves onto the entry, also when the entry is disabled.</summary>
    /// <remarks>Opening the menu, a tab or a sub menu with the cursor already on the entry counts, and so does coming back
    /// from its sub menu.</remarks>
    event Action? Hovered;
}

/// <summary>An entry added through <see cref="IMainMenu"/>. Dispose it to remove it.</summary>
public interface IMainMenuEntry : IMainMenuItem
{
    /// <summary>See <see cref="MainMenuEntryOptions.ShowEventIcon"/>. Takes effect the next time the main menu opens.</summary>
    bool ShowEventIcon { get; set; }

    /// <summary>See <see cref="MainMenuEntryOptions.BannerText"/>. Takes effect the next time the main menu opens.</summary>
    HemisphereText? BannerText { get; set; }

    /// <summary>The entries of this entry's sub menu. While at least one is visible, choosing this entry opens the sub menu,
    /// titled with the entry's label.</summary>
    /// <remarks>Disposing this entry also disposes its sub entries.</remarks>
    IMainMenuSubEntries SubEntries { get; }
}

/// <summary>The sub entries of an <see cref="IMainMenuEntry"/>, in the order they were added. Changes take effect the next time
/// the main menu opens.</summary>
/// <remarks>Dispose a sub entry to remove it, or hide it with <see cref="IMainMenuItem.Visible"/>.</remarks>
public interface IMainMenuSubEntries : IReadOnlyList<IMainMenuItem>
{
    /// <summary>Adds a sub entry. Not available on bottom bar buttons, or on entries added to a sub menu.</summary>
    /// <param name="options">Label and initial state of the sub entry. <see cref="MainMenuItemOptions.AfterItemId"/>
    /// can name another sub entry of the same entry.</param>
    IMainMenuItem Add(MainMenuSubEntryOptions options);
}
