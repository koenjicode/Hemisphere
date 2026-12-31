using Hemisphere.Plugin.Services;
using Hemisphere.Utility;

namespace Hemisphere.Menus;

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

    /// <summary>Runs when the player chooses the entry. To await something, use <see cref="OnTriggeredAsync"/>.</summary>
    /// <exception cref="ArgumentException">The handler is an <c>async</c> lambda or method.</exception>
    public Action? OnTriggered
    {
        get;
        init => field = Handlers.CheckNotAsync(value, nameof(OnTriggeredAsync));
    }

    /// <summary>As <see cref="OnTriggered"/>, for a handler that awaits something, such as a modal: added to
    /// <see cref="IPracticeMenuEntry.TriggeredAsync"/>.</summary>
    public Func<Task>? OnTriggeredAsync { get; init; }

    /// <summary>Handler added to <see cref="IPracticeMenuEntry.Hovered"/> when the entry is created.</summary>
    public Action? OnHovered
    {
        get;
        init => field = Handlers.CheckNotAsync(value, null);
    }

    /// <summary>The entry's sub entries, in order: <see cref="PracticeMenuSelectionOptions"/> and
    /// <see cref="PracticeMenuActionOptions"/>. <see cref="IPracticeMenuEntry.SubEntries"/> changes them later.</summary>
    public IReadOnlyList<PracticeMenuSubEntryOptions> SubEntries { get; init; } = [];
}

/// <summary>What <see cref="PracticeMenuSelectionOptions"/> and <see cref="PracticeMenuActionOptions"/> have in
/// common.</summary>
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

    /// <summary>Handler added to <see cref="IPracticeMenuSubEntry.Hovered"/> when the sub entry is created.</summary>
    public Action? OnHovered
    {
        get;
        init => field = Handlers.CheckNotAsync(value, null);
    }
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

    /// <summary>Runs with the option's index when the player picks another one. To await something, use
    /// <see cref="OnChangedAsync"/>.</summary>
    /// <exception cref="ArgumentException">The handler is an <c>async</c> lambda or method.</exception>
    public Action<int>? OnChanged
    {
        get;
        init => field = Handlers.CheckNotAsync(value, nameof(OnChangedAsync));
    }

    /// <summary>As <see cref="OnChanged"/>, for a handler that awaits something: added to
    /// <see cref="IPracticeMenuSelection.ChangedAsync"/>.</summary>
    public Func<int, Task>? OnChangedAsync { get; init; }
}

/// <summary>What a new sub entry without a value looks like. Choosing it runs <see cref="OnTriggered"/>.</summary>
public sealed class PracticeMenuActionOptions : PracticeMenuSubEntryOptions
{
    /// <summary>Runs when the player chooses the sub entry. To await something, use <see cref="OnTriggeredAsync"/>.</summary>
    /// <exception cref="ArgumentException">The handler is an <c>async</c> lambda or method.</exception>
    public Action? OnTriggered
    {
        get;
        init => field = Handlers.CheckNotAsync(value, nameof(OnTriggeredAsync));
    }

    /// <summary>As <see cref="OnTriggered"/>, for a handler that awaits something, such as a modal: added to
    /// <see cref="IPracticeMenuAction.TriggeredAsync"/>.</summary>
    public Func<Task>? OnTriggeredAsync { get; init; }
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

    /// <summary>See <see cref="PracticeMenuEntryOptions.Enabled"/>. Takes effect right away, also while the menu is
    /// open.</summary>
    bool Enabled { get; set; }

    /// <summary>See <see cref="PracticeMenuEntryOptions.Visible"/>. Takes effect right away, also while the menu is
    /// open.</summary>
    bool Visible { get; set; }

    /// <summary>The entry's sub entries. While at least one is visible, choosing this entry moves the cursor to them and does
    /// not raise <see cref="Triggered"/>.</summary>
    /// <remarks>While none of the visible ones can be chosen, this entry is greyed out. Disposing this entry also disposes its
    /// sub entries.</remarks>
    IPracticeMenuSubEntries SubEntries { get; }

    /// <summary>Raised on the game thread when the player chooses the entry. Not raised while it has visible
    /// <see cref="SubEntries"/>.</summary>
    event Action? Triggered;

    /// <summary>As <see cref="Triggered"/>, for handlers that await something; awaits continue on the game thread.</summary>
    /// <remarks>The menu stays open and takes no input until every handler's task has completed, or the game goes to another
    /// screen. It hides while a modal is open.</remarks>
    event Func<Task>? TriggeredAsync;

    /// <summary>Raised on the game thread each time the cursor moves onto the entry. Opening the menu with the cursor already
    /// on it counts.</summary>
    event Action? Hovered;
}

/// <summary>The sub entries of an <see cref="IPracticeMenuEntry"/>, in the order they were added.</summary>
/// <remarks>Dispose a sub entry to remove it, or hide it with <see cref="IPracticeMenuSubEntry.Visible"/>.</remarks>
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
/// <remarks>Changes made by a handler of this menu show when the handler is done, other changes the next time the menu
/// opens.</remarks>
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

    /// <summary>Raised on the game thread each time the cursor moves onto the sub entry.</summary>
    event Action? Hovered;
}

/// <summary>A sub entry without a value, which raises <see cref="Triggered"/> when the player chooses it.</summary>
public interface IPracticeMenuAction : IPracticeMenuSubEntry
{
    /// <summary>Raised on the game thread when the player chooses the sub entry.</summary>
    event Action? Triggered;

    /// <summary>As <see cref="Triggered"/>, for handlers that await something. The menu waits for them as for
    /// <see cref="IPracticeMenuEntry.TriggeredAsync"/>.</summary>
    event Func<Task>? TriggeredAsync;
}

/// <summary>A sub entry with a value that the player picks from a list of options.</summary>
public interface IPracticeMenuSelection : IPracticeMenuSubEntry
{
    /// <summary>The options, in the order they were declared, with the hidden ones.</summary>
    IReadOnlyList<IPracticeMenuOption> Options { get; }

    /// <summary>Index of the default option, which the game shows in blue.</summary>
    int DefaultOption { get; }

    /// <summary>Index of the selected option. Setting it does not raise <see cref="Changed"/>.</summary>
    /// <remarks>While the selected option is hidden, this is the default option or else the first visible one. While every
    /// option is hidden it is -1, and the sub entry can't be chosen.</remarks>
    int SelectedOption { get; set; }

    /// <summary>Raised on the game thread when the player picks another option, with its index.</summary>
    /// <remarks>The list then shows what the handlers changed in it.</remarks>
    event Action<int>? Changed;

    /// <summary>As <see cref="Changed"/>, for handlers that await something. The menu waits for them as for
    /// <see cref="IPracticeMenuEntry.TriggeredAsync"/>, and then shows what they changed in the list.</summary>
    event Func<int, Task>? ChangedAsync;
}

/// <summary>An option of an <see cref="IPracticeMenuSelection"/>. Changes show at the same time as those to sub
/// entries.</summary>
public interface IPracticeMenuOption
{
    /// <summary>Text shown on the option, and on the sub entry while the option is selected.</summary>
    HemisphereText Label { get; set; }

    /// <summary>Text shown while the cursor is on the option.</summary>
    HemisphereText? Description { get; set; }

    /// <summary>When false, the option is left out of the list.</summary>
    bool Visible { get; set; }
}
