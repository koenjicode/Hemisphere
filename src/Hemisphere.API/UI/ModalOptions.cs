using Hemisphere.Plugin.Services;
using Hemisphere.Utility;

namespace Hemisphere.UI;

/// <summary>What a text entry modal shows, and what happens with the text. Its handlers run on the game thread once the modal
/// is gone, so they can show another one. Their errors are logged.</summary>
public sealed class TextInputOptions
{
    /// <summary>The text above the box. The game adds a line of its own below it that says to use the keyboard.</summary>
    public required HemisphereText Title { get; init; }

    /// <summary>What the box starts with. Empty by default.</summary>
    public string Text { get; init; } = "";

    /// <summary>The fewest characters the player can confirm. 1 by default, which is also the least.</summary>
    public int MinLength { get; init; } = 1;

    /// <summary>The most characters the box takes. 15 by default, as in the game.</summary>
    public int MaxLength { get; init; } = 15;

    /// <summary>Whether the battle is paused while the modal is open. False by default. It has no effect outside battle and in
    /// online matches, where the modal still opens.</summary>
    public bool PausesGame { get; init; }

    /// <summary>Runs with the text when the player confirms it. To await something, use
    /// <see cref="OnCommittedAsync"/>.</summary>
    /// <exception cref="ArgumentException">The handler is an <c>async</c> lambda or method.</exception>
    public Action<string>? OnCommitted
    {
        get;
        init => field = Handlers.CheckNotAsync(value, nameof(OnCommittedAsync));
    }

    /// <summary>As <see cref="OnCommitted"/>, for a handler that awaits something. When both are set,
    /// <see cref="OnCommitted"/> runs first.</summary>
    public Func<string, Task>? OnCommittedAsync { get; init; }

    /// <summary>Runs when the modal closes without a text. To await something, use <see cref="OnCancelledAsync"/>.</summary>
    /// <exception cref="ArgumentException">The handler is an <c>async</c> lambda or method.</exception>
    public Action? OnCancelled
    {
        get;
        init => field = Handlers.CheckNotAsync(value, nameof(OnCancelledAsync));
    }

    /// <summary>As <see cref="OnCancelled"/>, for a handler that awaits something. When both are set,
    /// <see cref="OnCancelled"/> runs first.</summary>
    public Func<Task>? OnCancelledAsync { get; init; }
}

/// <summary>A help modal of the plugin's own: a name and its pages. Can be shown any number of times with
/// <see cref="IModalGui.ShowHelp(HelpModal)"/>.</summary>
public sealed class HelpModal
{
    /// <summary>The modal's name, shown as the header of every page that has no <see cref="HelpModalPage.Header"/> of
    /// its own.</summary>
    public required HemisphereText Header
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The pages, in order. At least one.</summary>
    public required IReadOnlyList<HelpModalPage> Pages
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Count == 0)
            {
                throw new ArgumentException("A help modal needs at least one page.", nameof(value));
            }

            if (value.Any(static p => p is null))
            {
                throw new ArgumentException("Pages cannot be null.", nameof(value));
            }

            field = [.. value];
        }
    }

    /// <summary>Whether the battle is paused while the modal is open. False by default. It has no effect outside battle and in
    /// online matches, where the modal still opens.</summary>
    public bool PausesGame { get; init; }
}

/// <summary>One page of a <see cref="HelpModal"/>.</summary>
public sealed class HelpModalPage
{
    /// <summary>A header for this page instead of the modal's <see cref="HelpModal.Header"/>.</summary>
    public HemisphereText? Header { get; init; }

    /// <summary>The page's text.</summary>
    public required HemisphereText Description
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>A picture shown above the text: the path of a texture in the game or in a loaded pak, such as
    /// <c>/Game/UI/Rep_Texture/BP_BG/T_UI_BP_BG_0000</c>. The object name after a dot may be left out.</summary>
    public string? Image { get; init; }
}

/// <summary>What a choice modal shows.</summary>
public sealed class ModalChoiceOptions
{
    /// <summary>The message. The box grows to fit it.</summary>
    public required HemisphereText Text { get; init; }

    /// <summary>The options, left to right; at least one. The box grows to fit them.</summary>
    public required IReadOnlyList<HemisphereText> Options { get; init; }

    /// <summary>The option the cursor starts on. 0 by default.</summary>
    public int DefaultOption { get; init; }

    /// <summary>Whether the cancel button closes the modal (the result is then <c>-1</c>). True by default.</summary>
    public bool CanCancel { get; init; } = true;

    /// <summary>What happens to the screen behind the modal. Where the game shows the modal with its own dialog launcher (the
    /// main menu), the launcher's look is kept and this has no effect.</summary>
    public ModalBackdrop Backdrop { get; init; } = ModalBackdrop.Default;

    /// <summary>Whether the battle is paused while the modal is open. False by default. It has no effect outside battle and in
    /// online matches, where the modal still opens.</summary>
    public bool PausesGame { get; init; }
}

/// <summary>What happens to the screen behind a choice modal.</summary>
public enum ModalBackdrop
{
    /// <summary><see cref="Dim"/>, except in battle, where it is <see cref="None"/>.</summary>
    Default,

    /// <summary>The screen stays as it is.</summary>
    None,

    /// <summary>The game's dark backdrop goes behind the modal.</summary>
    Dim,

    /// <summary>The menu behind the modal slides out while it is open and back in after, as an Options page does when it opens
    /// another page. For now only on Options pages; elsewhere this is <see cref="Dim"/>.</summary>
    HideMenu,
}
