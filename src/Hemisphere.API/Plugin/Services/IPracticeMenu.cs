namespace Hemisphere.Plugin.Services;

/// <summary>Adds entries to the menu of Practice mode, just before its last entry, Return to Main Menu.</summary>
/// <remarks>
/// Entries appear in the order they were added. New entries, and changes to <see cref="IPracticeMenuEntry.Enabled"/> and
/// <see cref="IPracticeMenuEntry.Visible"/>, show the next time the menu opens, so entries never move under the cursor.
/// Entries are removed when disposed or when the plugin unloads.
/// <para>The menu has room for 44 entries of all plugins together; entries beyond that are left out and logged. Tekken Ball
/// practice and ghost practice have menus of their own, which do not show the entries.</para>
/// </remarks>
public interface IPracticeMenu : IHemisphereService
{
    /// <summary>Adds an entry to the Practice menu.</summary>
    /// <param name="options">Label and initial state of the entry.</param>
    IPracticeMenuEntry AddEntry(PracticeMenuEntryOptions options);
}

/// <summary>What a new Practice menu entry looks like.</summary>
public sealed class PracticeMenuEntryOptions
{
    /// <summary>Text shown on the entry.</summary>
    public required string Label { get; init; }

    /// <summary>Text shown while the cursor is on the entry. Empty when not set.</summary>
    public string? Description { get; init; }

    /// <summary>When false, the entry is greyed out and the cursor skips it.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>When false, the entry is left out of the menu.</summary>
    public bool Visible { get; init; } = true;

    /// <summary>Handler added to <see cref="IPracticeMenuEntry.OnTriggered"/> when the entry is created.</summary>
    public Func<Task>? OnTriggered { get; init; }

    /// <summary>Handler added to <see cref="IPracticeMenuEntry.OnHovered"/> when the entry is created.</summary>
    public Action? OnHovered { get; init; }
}

/// <summary>An entry added through <see cref="IPracticeMenu"/>. Dispose it to remove it.</summary>
public interface IPracticeMenuEntry : IDisposable
{
    /// <summary>Text shown on the entry. Takes effect the next time the game draws it.</summary>
    string Label { get; set; }

    /// <summary>Text shown while the cursor is on the entry. Takes effect the next time the game draws it.</summary>
    string? Description { get; set; }

    /// <summary>See <see cref="PracticeMenuEntryOptions.Enabled"/>. Takes effect the next time the menu opens.</summary>
    bool Enabled { get; set; }

    /// <summary>See <see cref="PracticeMenuEntryOptions.Visible"/>. Takes effect the next time the menu opens.</summary>
    bool Visible { get; set; }

    /// <summary>Raised on the game thread when the player chooses the entry; awaits continue there.</summary>
    /// <remarks>The menu stays open and takes no input until every handler's task has completed, so a modal shown and awaited
    /// by a handler has the controls to itself. The menu hides while a modal is open. It takes input again earlier when the game goes to another screen. An
    /// exception thrown by a handler is logged and does not reach the game.</remarks>
    event Func<Task>? OnTriggered;

    /// <summary>Raised on the game thread when the cursor moves onto the entry.</summary>
    /// <remarks>Raised once each time the cursor arrives, not while it stays there. Opening the menu with the cursor already
    /// on the entry counts as arriving. An exception thrown by a handler is logged and does not reach the game.</remarks>
    event Action? OnHovered;
}
