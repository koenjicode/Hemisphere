using Hemisphere.Helper;

namespace Hemisphere.Plugin.Services;

/// <summary>Adds entries to the menu of Practice mode, just before its last entry, Return to Main Menu.</summary>
/// <remarks>
/// Entries appear in the order they were added. New entries, and changes to <see cref="IPracticeMenuEntry.Enabled"/> and
/// <see cref="IPracticeMenuEntry.Visible"/>, show the next time the menu opens, so entries never move under the cursor.
/// Entries are removed when disposed or when the plugin unloads.
/// <para>An entry can have <see cref="IPracticeMenuEntry.SubEntries"/>, listed next to it as the game does for its own: a
/// selection, with a value picked from a list of options, or an action. Changes that a handler makes to sub entries show as
/// soon as it is done; all others show the next time the menu opens.</para>
/// <para>The menu has room for 44 entries of all plugins together; entries beyond that are left out and logged. Tekken Ball
/// practice and ghost practice have menus of their own, which do not show the entries.</para>
/// </remarks>
public interface IPracticeMenu : IHemisphereService
{
    /// <summary>Removes every practice menu entry (and its sub entries) this plugin added. The service stays usable.</summary>
    void RemoveAll();

    /// <summary>Adds an entry to the Practice menu.</summary>
    /// <param name="options">Label and initial state of the entry.</param>
    IPracticeMenuEntry AddEntry(PracticeMenuEntryOptions options);
}

/// <summary>What a new Practice menu entry looks like.</summary>
public sealed class PracticeMenuEntryOptions
{
    /// <summary>Text shown on the entry.</summary>
    public required HemisphereText Label { get; init; }

    /// <summary>Text shown while the cursor is on the entry. Empty when not set.</summary>
    public HemisphereText? Description { get; init; }

    /// <summary>When false, the entry is greyed out and the cursor skips it.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>When false, the entry is left out of the menu.</summary>
    public bool Visible { get; init; } = true;

    /// <summary>Handler added to <see cref="IPracticeMenuEntry.OnTriggered"/> when the entry is created.</summary>
    public Func<Task>? OnTriggered { get; init; }

    /// <summary>Handler added to <see cref="IPracticeMenuEntry.OnHovered"/> when the entry is created.</summary>
    public Action? OnHovered { get; init; }

    /// <summary>The entry's sub entries, in order: <see cref="PracticeMenuSelectionOptions"/> and
    /// <see cref="PracticeMenuActionOptions"/>. <see cref="IPracticeMenuEntry.SubEntries"/> changes them later.</summary>
    public IReadOnlyList<PracticeMenuSubEntryOptions> SubEntries { get; init; } = [];
}

/// <summary>What <see cref="PracticeMenuSelectionOptions"/> and <see cref="PracticeMenuActionOptions"/> have in common.</summary>
public abstract class PracticeMenuSubEntryOptions
{
    private protected PracticeMenuSubEntryOptions()
    {
    }

    /// <summary>Text shown on the sub entry.</summary>
    public required HemisphereText Label { get; init; }

    /// <summary>Text shown while the cursor is on the sub entry. Empty when not set.</summary>
    public HemisphereText? Description { get; init; }

    /// <summary>When false, the sub entry is greyed out and the cursor skips it.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>When false, the sub entry is left out of the list.</summary>
    public bool Visible { get; init; } = true;

    /// <summary>Handler added to <see cref="IPracticeMenuSubEntry.OnHovered"/> when the sub entry is created.</summary>
    public Action? OnHovered { get; init; }
}

/// <summary>What a new sub entry with a value looks like. Choosing it opens the game's list of options.</summary>
public sealed class PracticeMenuSelectionOptions : PracticeMenuSubEntryOptions
{
    /// <summary>The options, in order; at least one. Options are known by their index in this list, also while some of them
    /// are hidden.</summary>
    public required IReadOnlyList<PracticeMenuOption> Options { get; init; }

    /// <summary>Index of the default option, which the game shows in blue. 0 by default.</summary>
    public int DefaultOption { get; init; }

    /// <summary>Index of the option that is selected at the start. The default option when not set.</summary>
    public int? SelectedOption { get; init; }

    /// <summary>Handler added to <see cref="IPracticeMenuSelection.OnChanged"/> when the sub entry is created.</summary>
    public Func<int, Task>? OnChanged { get; init; }
}

/// <summary>What a new sub entry without a value looks like. Choosing it runs <see cref="OnTriggered"/>.</summary>
public sealed class PracticeMenuActionOptions : PracticeMenuSubEntryOptions
{
    /// <summary>Handler added to <see cref="IPracticeMenuAction.OnTriggered"/> when the sub entry is created.</summary>
    public Func<Task>? OnTriggered { get; init; }
}

/// <summary>What a new option of a selection looks like.</summary>
/// <param name="Label">Text shown on the option, and on the sub entry while the option is selected.</param>
/// <param name="Description">Text shown while the cursor is on the option. Empty when not set.</param>
public sealed record PracticeMenuOption(HemisphereText Label, HemisphereText? Description = null)
{
    /// <summary>When false, the option is left out of the list.</summary>
    public bool Visible { get; init; } = true;
}

/// <summary>An entry added through <see cref="IPracticeMenu"/>. Dispose it to remove it.</summary>
public interface IPracticeMenuEntry : IDisposable
{
    /// <summary>Text shown on the entry. Takes effect the next time the game draws it.</summary>
    HemisphereText Label { get; set; }

    /// <summary>Text shown while the cursor is on the entry. Takes effect the next time the game draws it.</summary>
    HemisphereText? Description { get; set; }

    /// <summary>See <see cref="PracticeMenuEntryOptions.Enabled"/>. Takes effect the next time the menu opens.</summary>
    bool Enabled { get; set; }

    /// <summary>See <see cref="PracticeMenuEntryOptions.Visible"/>. Takes effect the next time the menu opens.</summary>
    bool Visible { get; set; }

    /// <summary>The entry's sub entries: those declared in <see cref="PracticeMenuEntryOptions.SubEntries"/>, then those added
    /// since.</summary>
    /// <remarks>While at least one is visible, choosing this entry moves the cursor to them, so <see cref="OnTriggered"/> is not
    /// raised. While none of the visible ones can be chosen, this entry is greyed out. Disposing this entry also disposes its
    /// sub entries.</remarks>
    IPracticeMenuSubEntries SubEntries { get; }

    /// <summary>Raised on the game thread when the player chooses the entry; awaits continue there. Not raised while it has
    /// visible <see cref="SubEntries"/>.</summary>
    /// <remarks>The menu stays open and takes no input until every handler's task has completed, so a modal shown and awaited
    /// by a handler has the controls to itself. The menu hides while a modal is open. It
    /// takes input again earlier when the game goes to another screen. An exception thrown by a handler is logged and does not reach the game.</remarks>
    event Func<Task>? OnTriggered;

    /// <summary>Raised on the game thread when the cursor moves onto the entry.</summary>
    /// <remarks>Raised once each time the cursor arrives, not while it stays there. Opening the menu with the cursor already
    /// on the entry counts as arriving. An exception thrown by a handler is logged and does not reach the game.</remarks>
    event Action? OnHovered;
}

/// <summary>The sub entries of an <see cref="IPracticeMenuEntry"/>, in the order they were added.</summary>
/// <remarks>To take one out, dispose it, or set its <see cref="IPracticeMenuSubEntry.Visible"/> to false to hide it. Enumerating
/// goes over the sub entries as they were when it started.</remarks>
public interface IPracticeMenuSubEntries : IReadOnlyList<IPracticeMenuSubEntry>
{
    /// <summary>Adds a sub entry with a value that the player picks from a list of options.</summary>
    /// <param name="options">Label, options and initial state of the sub entry.</param>
    IPracticeMenuSelection Add(PracticeMenuSelectionOptions options);

    /// <summary>Adds a sub entry that runs a handler when the player chooses it.</summary>
    /// <param name="options">Label and initial state of the sub entry.</param>
    IPracticeMenuAction Add(PracticeMenuActionOptions options);
}

/// <summary>A sub entry of an <see cref="IPracticeMenuEntry"/>: an <see cref="IPracticeMenuSelection"/> or an
/// <see cref="IPracticeMenuAction"/>. Dispose it to remove it.</summary>
/// <remarks>Changes made by a handler of this menu show when the handler is done. Changes made at any other time show the next
/// time the menu opens.</remarks>
public interface IPracticeMenuSubEntry : IDisposable
{
    /// <summary>Text shown on the sub entry.</summary>
    HemisphereText Label { get; set; }

    /// <summary>Text shown while the cursor is on the sub entry.</summary>
    HemisphereText? Description { get; set; }

    /// <summary>See <see cref="PracticeMenuSubEntryOptions.Enabled"/>.</summary>
    bool Enabled { get; set; }

    /// <summary>See <see cref="PracticeMenuSubEntryOptions.Visible"/>.</summary>
    bool Visible { get; set; }

    /// <summary>Raised on the game thread when the cursor moves onto the sub entry.</summary>
    /// <remarks>Raised once each time the cursor arrives, not while it stays there. An exception thrown by a handler is logged
    /// and does not reach the game.</remarks>
    event Action? OnHovered;
}

/// <summary>A sub entry without a value, which runs <see cref="OnTriggered"/> when the player chooses it.</summary>
public interface IPracticeMenuAction : IPracticeMenuSubEntry
{
    /// <summary>Raised on the game thread when the player chooses the sub entry; awaits continue there.</summary>
    /// <remarks>The menu waits for the handlers in the same way as for <see cref="IPracticeMenuEntry.OnTriggered"/>.</remarks>
    event Func<Task>? OnTriggered;
}

/// <summary>A sub entry with a value that the player picks from a list of options.</summary>
public interface IPracticeMenuSelection : IPracticeMenuSubEntry
{
    /// <summary>The options, in the order they were declared, with the hidden ones.</summary>
    IReadOnlyList<IPracticeMenuOption> Options { get; }

    /// <summary>Index of the default option, which the game shows in blue.</summary>
    int DefaultOption { get; }

    /// <summary>Index of the selected option. Setting it does not raise <see cref="OnChanged"/>.</summary>
    /// <remarks>While the selected option is hidden this is the default option, or the first visible one when that is hidden
    /// too. It is selected again when it is back. -1 while every option is hidden; the sub entry then shows no value and
    /// can't be chosen.</remarks>
    int SelectedOption { get; set; }

    /// <summary>Raised on the game thread when the player picks another option, with its index; awaits continue there.</summary>
    /// <remarks>The menu waits for the handlers in the same way as for <see cref="IPracticeMenuEntry.OnTriggered"/>, and then
    /// shows what they changed in the list.</remarks>
    event Func<int, Task>? OnChanged;
}

/// <summary>An option of an <see cref="IPracticeMenuSelection"/>. Changes show at the same time as those to sub entries.</summary>
public interface IPracticeMenuOption
{
    /// <summary>Text shown on the option, and on the sub entry while the option is selected.</summary>
    HemisphereText Label { get; set; }

    /// <summary>Text shown while the cursor is on the option.</summary>
    HemisphereText? Description { get; set; }

    /// <summary>When false, the option is left out of the list.</summary>
    bool Visible { get; set; }
}
