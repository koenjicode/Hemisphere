using System.Runtime.CompilerServices;
using Hemisphere.Helper;

namespace Hemisphere.Plugin.Services;

/// <summary>
/// The game's modal dialogs: the choice modal, the box with text and a row of options (Yes / No, OK, ...) used across
/// the game, such as in training mode; and the help modal, the paged explanations (header, text, image) such as
/// training mode's help; and the text entry modal, the box the player types a name in.
/// </summary>
/// <remarks>
/// The game shows one modal at a time. A modal requested while another is open (the game's or a plugin's) waits
/// and opens once the earlier one has closed. Methods can be called from any thread; results arrive on the game
/// thread.
/// </remarks>
public interface IModalGui : IHemisphereService
{
    /// <summary>Shows a choice modal.</summary>
    /// <returns>A task that completes with the index of the option picked, or <c>-1</c> when the player cancelled.
    /// It never completes on game versions without the modal (a warning is logged).</returns>
    Task<int> ShowChoice(ModalChoiceOptions options);

    /// <summary>Shows a modal with only a text, which closes by itself once <paramref name="until"/> has completed. The player
    /// can't close it.</summary>
    /// <example><code>
    /// await Modal.ShowUntil("Downloading...", DownloadAsync());
    /// </code></example>
    /// <remarks>The modal stays for as long as <paramref name="until"/> takes, so give work that may hang a timeout. It is skipped
    /// when <paramref name="until"/> has completed before its turn. It also closes when the plugin is unloaded or the game goes to
    /// another screen.</remarks>
    /// <param name="text">The message. The box grows to fit it.</param>
    /// <param name="until">What to wait for, already started.</param>
    /// <returns>A task that completes when the modal is gone and <paramref name="until"/> has completed. It fails or is cancelled
    /// when <paramref name="until"/> is. On game versions without the modal it only waits for <paramref name="until"/> (a warning
    /// is logged).</returns>
    Task ShowUntil(HemisphereText text, Task until);

    /// <summary>Shows one of the game's own help modals by its id, such as <c>practice_help_01</c>.</summary>
    /// <remarks>The pages come from the game's help table; plugin-made pages are not supported yet. An unknown id
    /// shows an empty or no modal, depending on the game.</remarks>
    /// <returns>A task that completes when the player closes the modal.</returns>
    Task ShowHelp(string helpId);

    /// <summary>Shows a help modal made by the plugin, page by page, the way the game shows its own.</summary>
    /// <returns>A task that completes when the player closes the modal.</returns>
    Task ShowHelp(HelpModal modal);

    /// <summary>Shows a text entry modal, the one the game asks for a session name with: a title, a box to type in, and
    /// buttons to confirm and cancel.</summary>
    /// <example><code>
    /// await Modal.ShowTextInput(new TextInputOptions
    /// {
    ///     Title = "How many rounds?",
    ///     MaxLength = 2,
    ///     OnCommitted = text => Log.Info($"Entered {text}."),
    /// });
    /// </code></example>
    /// <remarks>The game takes confirming an empty box as cancelling. When the text is shorter than
    /// <see cref="TextInputOptions.MinLength"/>, it closes the modal as cancelled too, after a message about the length; in a
    /// battle there is no message. The modal also closes as cancelled when the game goes to another screen.</remarks>
    /// <returns>A task that completes with the text, or null when the player cancelled, after the handlers in the options have
    /// run.</returns>
    /// <exception cref="InvalidOperationException">The modal is not available on this game version.</exception>
    Task<string?> ShowTextInput(TextInputOptions options);
}

/// <summary>What a text entry modal shows, and what happens with the text. Its handlers run on the game thread once the modal is
/// gone, so they can show another one. Their errors are logged.</summary>
public sealed class TextInputOptions
{
    private readonly Action<string>? _onCommitted;

    /// <summary>The text above the box. The game adds a line of its own below it that says to use the keyboard.</summary>
    public required HemisphereText Title { get; init; }

    /// <summary>What the box starts with. Empty by default.</summary>
    public string Text { get; init; } = "";

    /// <summary>The fewest characters the player can confirm. 1 by default, which is also the least.</summary>
    public int MinLength { get; init; } = 1;

    /// <summary>The most characters the box takes. 15 by default, as in the game.</summary>
    public int MaxLength { get; init; } = 15;

    /// <summary>Runs with the text when the player confirms it. For a handler that awaits something, use
    /// <see cref="OnCommittedAsync"/>.</summary>
    /// <exception cref="ArgumentException">The handler is an <c>async</c> lambda or method.</exception>
    public Action<string>? OnCommitted
    {
        get => _onCommitted;
        init
        {
            if (value?.Method.IsDefined(typeof(AsyncStateMachineAttribute), false) == true)
            {
                throw new ArgumentException($"An async handler belongs in {nameof(OnCommittedAsync)}.", nameof(value));
            }

            _onCommitted = value;
        }
    }

    /// <summary>As <see cref="OnCommitted"/>, for a handler that awaits something. When both are set,
    /// <see cref="OnCommitted"/> runs first.</summary>
    public Func<string, Task>? OnCommittedAsync { get; init; }

    /// <summary>Runs when the modal closes without a text.</summary>
    public Action? OnCancelled { get; init; }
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

    /// <summary>A picture shown above the text: the path of a texture in the game's files, such as
    /// <c>/Game/UI/Rep_Texture/BP_BG/T_UI_BP_BG_0000</c>. The object name after a dot may be left out.</summary>
    /// <remarks>Only textures already in the game (or in a loaded pak) can be shown for now.</remarks>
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

    /// <summary>What happens to the screen behind the modal. Where the game shows the modal with its own dialog launcher (the main
    /// menu), the launcher's look is kept and this has no effect.</summary>
    public ModalBackdrop Backdrop { get; init; } = ModalBackdrop.Default;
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
