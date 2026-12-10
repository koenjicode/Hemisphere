namespace Hemisphere.Plugin.Services;

/// <summary>
/// The game's modal dialogs: the choice modal, the box with text and a row of options (Yes / No, OK, ...) used across
/// the game, such as in training mode; and the help modal, the paged explanations (header, text, image) such as
/// training mode's help.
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

    /// <summary>Shows one of the game's own help modals by its id, such as <c>practice_help_01</c>.</summary>
    /// <remarks>The pages come from the game's help table; plugin-made pages are not supported yet. An unknown id
    /// shows an empty or no modal, depending on the game.</remarks>
    /// <returns>A task that completes when the player closes the modal.</returns>
    Task ShowHelp(string helpId);
}

/// <summary>What a choice modal shows.</summary>
public sealed class ModalChoiceOptions
{
    /// <summary>The message. The box grows to fit it.</summary>
    public required string Text { get; init; }

    /// <summary>The options, left to right; at least one. The box grows to fit them.</summary>
    public required IReadOnlyList<string> Options { get; init; }

    /// <summary>The option the cursor starts on. 0 by default.</summary>
    public int DefaultOption { get; init; }

    /// <summary>Whether the cancel button closes the modal (the result is then <c>-1</c>). True by default.</summary>
    public bool CanCancel { get; init; } = true;
}
