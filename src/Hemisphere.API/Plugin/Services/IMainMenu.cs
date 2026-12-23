using System.Runtime.CompilerServices;
using Hemisphere.Helper;

namespace Hemisphere.Plugin.Services;

/// <summary>Adds entries to the game's main menu.</summary>
/// <remarks>
/// The game rebuilds the main menu every time it opens, so an added entry appears the next time the main menu
/// opens, and changes to an entry's <see cref="IMainMenuItem.Enabled"/>, <see cref="IMainMenuItem.Visible"/>,
/// <see cref="IMainMenuItem.ShowNewIcon"/>, <see cref="IMainMenuEntry.ShowEventIcon"/>, <see cref="IMainMenuEntry.BannerText"/>,
/// <see cref="IMainMenuItem.RequiresInternetAccess"/> or <see cref="IMainMenuEntry.SubEntries"/> show from then on too. Entries are removed when disposed or when the plugin unloads.
/// <para>
/// Menus are picked by the game's own menu id; <see cref="MainMenuTabId"/> names the tabs. Hemisphere also logs every
/// menu id with its items the first time the main menu is built, and each tab's title when the game shows it.
/// </para>
/// </remarks>
public interface IMainMenu : IHemisphereService
{
    /// <summary>Adds an entry to a main menu.</summary>
    /// <param name="menuId">The game's id of the menu to add the entry to.</param>
    /// <param name="options">Label and initial state of the entry.</param>
    IMainMenuEntry AddEntry(int menuId, MainMenuEntryOptions options);

    /// <summary>Adds an entry to a tab this or another plugin created with <see cref="AddTab(HemisphereText)"/>.</summary>
    IMainMenuEntry AddEntry(IMainMenuTab tab, MainMenuEntryOptions options);

    /// <summary>Adds a tab of the plugin's own after the game's tabs.</summary>
    /// <remarks>Plugin tabs appear in the order they were created, and only while at least one entry is in them,
    /// because the game expects every tab to have items. Dispose the tab to remove it; it is also removed when the
    /// plugin unloads.</remarks>
    /// <param name="title">Text shown on the tab.</param>
    IMainMenuTab AddTab(HemisphereText title);

    /// <summary>Adds a tab like <see cref="AddTab(HemisphereText)"/>, with its other settings.</summary>
    /// <param name="options">Title and initial state of the tab.</param>
    [OverloadResolutionPriority(1)] // so that AddTab(new() { ... }) compiles
    IMainMenuTab AddTab(MainMenuTabOptions options);

    /// <summary>Adds a button to the bar along the bottom of the main menu (Option, Community, ... Quit), which the
    /// game calls shortcuts.</summary>
    /// <remarks>The button goes just before Quit, or after <see cref="MainMenuItemOptions.AfterItemId"/> when that is
    /// one of the <see cref="MainMenuShortcutId"/> buttons in the bar. For now it shows the game's News icon.
    /// The returned entry's <see cref="IMainMenuItem.MenuId"/> is <see cref="MainMenuTabId.Shortcuts"/>.</remarks>
    /// <param name="options">Label and initial state of the button. <see cref="MainMenuItemOptions.ShowNewIcon"/>
    /// has no effect on the bar.</param>
    IMainMenuEntry AddShortcut(MainMenuEntryOptions options);
}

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
    /// <summary>Menu id Hemisphere gave the tab; usable with <see cref="IMainMenu.AddEntry(int, MainMenuEntryOptions)"/>.</summary>
    int MenuId { get; }

    /// <summary>Text shown on the tab. Takes effect the next time the game draws it.</summary>
    HemisphereText Title { get; set; }

    /// <summary>See <see cref="MainMenuTabOptions.RequiresInternetAccess"/>. Takes effect the next time the main menu opens.</summary>
    bool RequiresInternetAccess { get; set; }
}

/// <summary>The game's ids of the main menu tabs, for <see cref="IMainMenu.AddEntry(int, MainMenuEntryOptions)"/>.</summary>
/// <remarks>Ids 4, 5 and 8 are sub menus opened from items of other tabs; the log lists them with their items.</remarks>
public static class MainMenuTabId
{
    public const int Favorites = 1;
    public const int Story = 2;
    public const int Offline = 3;
    public const int Customization = 6;
    public const int Online = 7;
    public const int Replay = 9;

    /// <summary>Not a game menu id: stands for the bar along the bottom of the main menu.
    /// <see cref="IMainMenu.AddEntry(int, MainMenuEntryOptions)"/> with it is the same as <see cref="IMainMenu.AddShortcut"/>.</summary>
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
    /// raising <see cref="IMainMenuItem.OnTriggered"/> or opening its sub menu.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>When true, the entry is only available while the game is connected to its online service. Without a
    /// connection it is greyed out, and choosing it does what the game's own online entries do: it shows the "Online Mode"
    /// message and offers to log in, instead of raising <see cref="IMainMenuItem.OnTriggered"/> or opening its sub menu. Its
    /// sub entries require a connection too.</summary>
    /// <remarks>Logging in goes through the title screen and back to the main menu, where the entry is then available; the
    /// player has to choose it again. If the connection is lost while the main menu is open, the entry may not turn grey
    /// until the menu opens again, but choosing it still shows the message. <see cref="Enabled"/> wins over this: an entry
    /// that is not enabled shows the "not available" message.</remarks>
    public bool RequiresInternetAccess { get; init; }

    /// <summary>When false, the entry is left out of the menu, along with its sub entries.</summary>
    public bool Visible { get; init; } = true;

    /// <summary>Shows the game's "new" icon on the entry.</summary>
    public bool ShowNewIcon { get; init; }

    /// <summary>The game item to put the entry after. The entry goes at the end of the menu when this is null or
    /// the item is not in the menu.</summary>
    public int? AfterItemId { get; init; }

    /// <summary>
    /// What the main menu does when the entry is chosen: <see cref="MenuTransition.Wipe"/> plays the game's full-screen
    /// wipe, and the wipe back once the entry is done (its handlers have run and any modal or plugin screen they opened has
    /// closed); <see cref="MenuTransition.None"/> leaves the menu on screen. Null (the default) does what the game does:
    /// entries in a tab or sub menu wipe, bottom bar buttons don't.
    /// </summary>
    /// <remarks>A plugin screen opened from a wiped entry waits for that wipe instead of playing its own.</remarks>
    public MenuTransition? Transition { get; init; }

    /// <summary>Handler added to <see cref="IMainMenuItem.OnTriggered"/> when the entry is created.</summary>
    public Action? OnTriggered { get; init; }

    /// <summary>Handler added to <see cref="IMainMenuItem.OnHovered"/> when the entry is created.</summary>
    public Action? OnHovered { get; init; }
}

/// <summary>What a new main menu entry looks like.</summary>
public sealed class MainMenuEntryOptions : MainMenuItemOptions
{
    /// <summary>Entries of the sub menu that choosing this entry opens, in order. Not available on bottom bar buttons,
    /// or on entries added to a sub menu: the game has no sub menus inside sub menus.
    /// <see cref="IMainMenuEntry.SubEntries"/> changes them later.</summary>
    public IReadOnlyList<MainMenuSubEntryOptions> SubEntries { get; init; } = [];

    /// <summary>Shows the game's event icon, a clock, on the entry. With <see cref="MainMenuItemOptions.ShowNewIcon"/> on
    /// too, the game fades between both icons.</summary>
    /// <remarks>Only entries in a tab have it: the game has no event icon in sub menus or on the bottom bar.</remarks>
    public bool ShowEventIcon { get; init; }

    /// <summary>Text of the game's event banner after the entry's label, such as "EVENT". The banner is as wide as the text.
    /// Null shows no banner.</summary>
    /// <remarks>Only entries in a tab have it: the game has no banner in sub menus or on the bottom bar.</remarks>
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

    /// <summary>See <see cref="MainMenuItemOptions.RequiresInternetAccess"/>. Takes effect the next time the main menu opens.</summary>
    bool RequiresInternetAccess { get; set; }

    /// <summary>See <see cref="MainMenuItemOptions.Visible"/>. Takes effect the next time the main menu opens.</summary>
    bool Visible { get; set; }

    /// <summary>See <see cref="MainMenuItemOptions.ShowNewIcon"/>. Takes effect the next time the main menu opens.</summary>
    bool ShowNewIcon { get; set; }

    /// <summary>See <see cref="MainMenuItemOptions.Transition"/>. Takes effect the next time the entry is chosen.</summary>
    MenuTransition? Transition { get; set; }

    /// <summary>Raised on the game thread when the player chooses the entry. The menu stays open.</summary>
    /// <remarks>Not raised while the entry has visible sub entries: choosing it opens them instead. An exception thrown by a
    /// handler is logged and does not reach the game.</remarks>
    event Action? OnTriggered;

    /// <summary>Raised on the game thread when the cursor moves onto the entry.</summary>
    /// <remarks>Raised once each time the cursor arrives, by pad, keyboard or mouse, not while it stays there. Opening
    /// the menu, a tab or a sub menu with the cursor already on the entry counts as arriving, and so does coming back
    /// from its sub menu. Unlike <see cref="OnTriggered"/> it is also raised when the entry is disabled or has sub
    /// entries. An exception thrown by a handler is logged and does not reach the game.</remarks>
    event Action? OnHovered;
}

/// <summary>An entry added through <see cref="IMainMenu"/>. Dispose it to remove it.</summary>
public interface IMainMenuEntry : IMainMenuItem
{
    /// <summary>See <see cref="MainMenuEntryOptions.ShowEventIcon"/>. Takes effect the next time the main menu opens.</summary>
    bool ShowEventIcon { get; set; }

    /// <summary>See <see cref="MainMenuEntryOptions.BannerText"/>. Takes effect the next time the main menu opens.</summary>
    HemisphereText? BannerText { get; set; }

    /// <summary>The entries of this entry's sub menu: those declared in <see cref="MainMenuEntryOptions.SubEntries"/>,
    /// then those added since.</summary>
    /// <remarks>While at least one is visible, choosing this entry opens a sub menu, titled with the entry's label,
    /// that lists them (the game does the same for its own entries with sub menus, and cancel goes back). Disposing
    /// this entry also disposes its sub entries.</remarks>
    IMainMenuSubEntries SubEntries { get; }
}

/// <summary>The sub entries of an <see cref="IMainMenuEntry"/>, in the order they were added. Changes take effect the
/// next time the main menu opens.</summary>
/// <remarks>To take one out, dispose it, or set its <see cref="IMainMenuItem.Visible"/> to false to hide it.
/// Enumerating goes over the entries as they were when it started.</remarks>
public interface IMainMenuSubEntries : IReadOnlyList<IMainMenuItem>
{
    /// <summary>Adds a sub entry. Not available on bottom bar buttons, or on entries added to a sub menu.</summary>
    /// <param name="options">Label and initial state of the sub entry. <see cref="MainMenuItemOptions.AfterItemId"/>
    /// can name another sub entry of the same entry.</param>
    IMainMenuItem Add(MainMenuSubEntryOptions options);
}
