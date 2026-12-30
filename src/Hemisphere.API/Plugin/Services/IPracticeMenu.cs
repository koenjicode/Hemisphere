using Hemisphere.Menus;

namespace Hemisphere.Plugin.Services;

/// <summary>Adds entries to the menu of Practice mode, just before its last entry, Return to Main Menu.</summary>
/// <remarks>
/// Entries appear in the order they were added. New entries, and changes to <see cref="IPracticeMenuEntry.Enabled"/> and
/// <see cref="IPracticeMenuEntry.Visible"/>, show right away when the menu is open, or as soon as a running handler is done. The
/// cursor stays on its entry, or goes to the next one when that is gone.
/// Entries are removed when disposed or when the plugin unloads.
/// <para>An entry can have <see cref="IPracticeMenuEntry.SubEntries"/>, listed next to it as the game does for its own: a
/// selection, with a value picked from a list of options, or an action. Changes to them show at the same moments.</para>
/// <para>The menu has room for 44 entries of all plugins together; entries beyond that are left out and logged. Tekken Ball
/// practice and ghost practice have menus of their own, which do not show the entries.</para>
/// </remarks>
public interface IPracticeMenu : IHemisphereService
{
    /// <summary>Adds an entry to the Practice menu.</summary>
    /// <param name="options">Label and initial state of the entry.</param>
    IPracticeMenuEntry AddEntry(PracticeMenuEntryOptions options);
}
