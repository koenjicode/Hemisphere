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

    /// <summary>Shows a help modal made by the plugin, page by page, the way the game shows its own.</summary>
    /// <returns>A task that completes when the player closes the modal.</returns>
    Task ShowHelp(HelpModal modal);
}

/// <summary>A help modal of the plugin's own: a name and its pages. Can be shown any number of times with
/// <see cref="IModalGui.ShowHelp(HelpModal)"/>.</summary>
public sealed class HelpModal
{
    /// <param name="name">The modal's name, shown as the header of every page that has no
    /// <see cref="HelpModalPage.Header"/> of its own.</param>
    /// <param name="pages">The pages, in order. At least one.</param>
    public HelpModal(string name, IReadOnlyList<HelpModalPage> pages)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(pages);
        if (pages.Count == 0)
        {
            throw new ArgumentException("A help modal needs at least one page.", nameof(pages));
        }

        if (pages.Any(static p => p is null))
        {
            throw new ArgumentException("Pages cannot be null.", nameof(pages));
        }

        Name = name;
        Pages = [.. pages];
    }

    /// <summary>The modal's name; the header of pages without their own.</summary>
    public string Name { get; }

    /// <summary>The pages, in order.</summary>
    public IReadOnlyList<HelpModalPage> Pages { get; }
}

/// <summary>One page of a <see cref="HelpModal"/>.</summary>
public sealed class HelpModalPage
{
    /// <param name="description">The page's text.</param>
    public HelpModalPage(string description)
    {
        ArgumentNullException.ThrowIfNull(description);
        Description = description;
    }

    /// <summary>The page's text.</summary>
    public string Description { get; }

    /// <summary>A header for this page instead of the modal's <see cref="HelpModal.Name"/>.</summary>
    public string? Header { get; init; }

    /// <summary>A picture shown above the text: the path of a texture in the game's files, such as
    /// <c>/Game/UI/Rep_Texture/BP_BG/T_UI_BP_BG_0000</c>. The object name after a dot may be left out.</summary>
    /// <remarks>Only textures already in the game (or in a loaded pak) can be shown for now.</remarks>
    public string? Image { get; init; }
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
