using System.Runtime.CompilerServices;
using Hemisphere.Menus;
using Hemisphere.Utility;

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

    /// <summary>Adds an entry with only a label, and a method to run when the player chooses it.</summary>
    /// <param name="menuId">The game's id of the menu to add the entry to.</param>
    /// <param name="label">Text shown on the entry.</param>
    /// <param name="onTriggered">See <see cref="MainMenuItemOptions.OnTriggered"/>.</param>
    IMainMenuEntry AddEntry(int menuId, HemisphereText label, Action onTriggered) =>
        AddEntry(menuId, new MainMenuEntryOptions { Label = label, OnTriggered = onTriggered });

    /// <summary>As <see cref="AddEntry(int, HemisphereText, Action)"/>, for an <c>async</c> method.</summary>
    IMainMenuEntry AddEntry(int menuId, HemisphereText label, Func<Task> onTriggered) =>
        AddEntry(menuId, new MainMenuEntryOptions { Label = label, OnTriggeredAsync = onTriggered });

    /// <summary>Adds an entry to a tab this or another plugin created with <see cref="AddTab(HemisphereText)"/>.</summary>
    IMainMenuEntry AddEntry(IMainMenuTab tab, MainMenuEntryOptions options);

    /// <summary>Adds an entry with only a label, and a method to run when the player chooses it.</summary>
    /// <param name="tab">The tab.</param>
    /// <param name="label">Text shown on the entry.</param>
    /// <param name="onTriggered">See <see cref="MainMenuItemOptions.OnTriggered"/>.</param>
    IMainMenuEntry AddEntry(IMainMenuTab tab, HemisphereText label, Action onTriggered) =>
        AddEntry(tab, new MainMenuEntryOptions { Label = label, OnTriggered = onTriggered });

    /// <summary>As <see cref="AddEntry(IMainMenuTab, HemisphereText, Action)"/>, for an <c>async</c> method.</summary>
    IMainMenuEntry AddEntry(IMainMenuTab tab, HemisphereText label, Func<Task> onTriggered) =>
        AddEntry(tab, new MainMenuEntryOptions { Label = label, OnTriggeredAsync = onTriggered });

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
