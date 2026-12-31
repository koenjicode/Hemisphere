using System.Runtime.CompilerServices;
using Hemisphere.Menus;
using Hemisphere.Utility;

namespace Hemisphere.Plugin.Services;

/// <summary>Adds entries to the game's main menu.</summary>
/// <remarks>
/// The game builds the main menu each time it opens, so new entries and most changes to them show the next time. Entries are
/// removed when disposed or when the plugin unloads. An exception in a handler is logged.
/// <para>Menus are picked by the game's own menu id; <see cref="MainMenuTabId"/> names the tabs. With <c>DebugLog=1</c> in
/// <c>Hemisphere.ini</c>, the log lists every menu id with its items.</para>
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

    /// <summary>Adds a tab after the game's tabs.</summary>
    /// <remarks>Plugin tabs appear in the order they were created, and only while they have an entry. Dispose the tab to remove
    /// it; it is also removed when the plugin unloads.</remarks>
    /// <param name="title">Text shown on the tab.</param>
    IMainMenuTab AddTab(HemisphereText title);

    /// <summary>Adds a tab like <see cref="AddTab(HemisphereText)"/>, with its other settings.</summary>
    /// <param name="options">Title and initial state of the tab.</param>
    [OverloadResolutionPriority(1)] // so that AddTab(new() { ... }) compiles
    IMainMenuTab AddTab(MainMenuTabOptions options);

    /// <summary>Adds a button to the bar along the bottom of the main menu (Option, Community, ... Quit).</summary>
    /// <remarks>The button goes just before Quit, or after the <see cref="MainMenuShortcutId"/> button in
    /// <see cref="MainMenuItemOptions.AfterItemId"/>. For now it shows the game's News icon.</remarks>
    /// <param name="options">Label and initial state of the button. <see cref="MainMenuItemOptions.ShowNewIcon"/> has no
    /// effect on the bar.</param>
    IMainMenuEntry AddShortcut(MainMenuEntryOptions options);
}
