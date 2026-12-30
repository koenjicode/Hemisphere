using System.Runtime.CompilerServices;
using Hemisphere.Data;
using Hemisphere.UI;
using Hemisphere.Utility;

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

    /// <summary>Shows a message with one button, Close, in the game's language.</summary>
    /// <example><code>
    /// await Modal.ShowMessage("Hello World!");
    /// </code></example>
    /// <param name="text">The message. The box grows to fit it.</param>
    /// <returns>A task that completes when the player closes the modal. As for <see cref="ShowChoice"/>, it never completes on game
    /// versions without the modal.</returns>
    Task ShowMessage(HemisphereText text) => ShowChoice(new ModalChoiceOptions
    {
        Text = text,
        Options = [HemisphereText.Game("TEXT_000_UI_COMMON_019", "Close")],
    });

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

    /// <summary>Opens the character list of the game's Quick Select, for choosing a fighter on any screen. Use it on the game
    /// thread.</summary>
    /// <remarks>It only returns the choice, and doesn't change the player's character or the running match. The screen it is opened
    /// from takes no input meanwhile, and the Practice menu hides. Only one list or plugin screen can be open at a time. Characters
    /// the player can't use yet are shown, but can't be chosen. <see cref="IGame.OpenCharacterSelect"/> opens the full character
    /// select screen instead.</remarks>
    /// <example><code>
    /// var fighter = await Modal.ShowCharacterList(new CharacterListOptions { Selected = GameData.Fighters["ANT"] });
    /// if (fighter is not null)
    /// {
    ///     Log.Info($"Chose {fighter.Name}.");
    /// }
    /// </code></example>
    /// <returns>The chosen fighter, or null when the player went back. It is also null when the list had to close because the game
    /// went to another screen.</returns>
    /// <exception cref="InvalidOperationException">A list is already open, or the game's is not available.</exception>
    Task<Fighter?> ShowCharacterList(CharacterListOptions options);

    /// <summary>Opens the stage list of the game's Quick Select. Use it on the game thread. Works like
    /// <see cref="ShowCharacterList"/>.</summary>
    /// <returns>The chosen stage, or null when the player went back. It is also null when the list had to close because the game
    /// went to another screen.</returns>
    /// <exception cref="InvalidOperationException">A list is already open, or the game's is not available.</exception>
    Task<Stage?> ShowStageList(StageListOptions options);
}
