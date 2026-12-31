using System.Runtime.CompilerServices;
using Hemisphere.Data;
using Hemisphere.UI;
using Hemisphere.Utility;

namespace Hemisphere.Plugin.Services;

/// <summary>The game's modals: a choice (text and a row of options), help (pages with a header, text and image), text entry,
/// and the character and stage lists.</summary>
/// <remarks>The game shows one modal at a time, so a modal waits until an earlier one has closed. Methods can be called from
/// any thread unless they say otherwise; results arrive on the game thread.</remarks>
public interface IModalGui : IHemisphereService
{
    /// <summary>Shows a choice modal.</summary>
    /// <returns>A task that completes with the index of the picked option, or <c>-1</c> when the player cancelled. It never
    /// completes on game versions without the modal (a warning is logged).</returns>
    Task<int> ShowChoice(ModalChoiceOptions options);

    /// <summary>Shows a message with one button, Close, in the game's language.</summary>
    /// <example><code>
    /// await Modal.ShowMessage("Hello World!");
    /// </code></example>
    /// <param name="text">The message. The box grows to fit it.</param>
    /// <returns>A task that completes when the player closes the modal, with the same limit as
    /// <see cref="ShowChoice"/>.</returns>
    Task ShowMessage(HemisphereText text) => ShowChoice(new ModalChoiceOptions
    {
        Text = text,
        Options = [HemisphereText.Game("TEXT_000_UI_COMMON_019", "Close")],
    });

    /// <summary>Shows a text that the player can't close. It closes by itself once <paramref name="until"/> has
    /// completed.</summary>
    /// <example><code>
    /// await Modal.ShowUntil("Downloading...", DownloadAsync());
    /// </code></example>
    /// <remarks>Give work that may hang a timeout. The modal is skipped when <paramref name="until"/> has completed before its
    /// turn, and also closes when the plugin unloads or the game goes to another screen.</remarks>
    /// <param name="text">The message. The box grows to fit it.</param>
    /// <param name="until">What to wait for, already started.</param>
    /// <returns>A task that completes when the modal is gone and <paramref name="until"/> has completed, and fails or is
    /// cancelled when that is. On game versions without the modal it only waits for <paramref name="until"/>.</returns>
    Task ShowUntil(HemisphereText text, Task until);

    /// <summary>Shows one of the game's own help modals by its id, such as <c>practice_help_01</c>.</summary>
    /// <remarks>An unknown id shows an empty modal or none.</remarks>
    /// <returns>A task that completes when the player closes the modal.</returns>
    Task ShowHelp(string helpId);

    /// <summary>Shows a help modal made by the plugin, page by page, the way the game shows its own.</summary>
    /// <returns>A task that completes when the player closes the modal.</returns>
    Task ShowHelp(HelpModal modal);

    /// <summary>Shows a text entry modal: a title, a box to type in, and buttons to confirm and cancel.</summary>
    /// <example><code>
    /// await Modal.ShowTextInput(new TextInputOptions
    /// {
    ///     Title = "How many rounds?",
    ///     MaxLength = 2,
    ///     OnCommitted = text => Log.Info($"Entered {text}."),
    /// });
    /// </code></example>
    /// <remarks>Confirming an empty box, or a text shorter than <see cref="TextInputOptions.MinLength"/>, counts as
    /// cancelling. So does the game going to another screen.</remarks>
    /// <returns>A task that completes with the text, or null when the player cancelled, after the handlers in the options have
    /// run.</returns>
    /// <exception cref="InvalidOperationException">The modal is not available on this game version.</exception>
    Task<string?> ShowTextInput(TextInputOptions options);

    /// <summary>Opens the character list of the game's Quick Select, for choosing a fighter on any screen. Use it on the game
    /// thread.</summary>
    /// <remarks>It only returns the choice, and doesn't change the player's character or the running match. Characters the
    /// player can't use yet are shown, but can't be chosen. <see cref="IGame.OpenCharacterSelect"/> opens the full character
    /// select screen instead.</remarks>
    /// <example><code>
    /// var fighter = await Modal.ShowCharacterList(new CharacterListOptions { Selected = GameData.Fighters["ANT"] });
    /// if (fighter is not null)
    /// {
    ///     Log.Info($"Chose {fighter.Name}.");
    /// }
    /// </code></example>
    /// <returns>The chosen fighter, or null when the player went back or the game went to another screen.</returns>
    /// <exception cref="InvalidOperationException">A list or plugin screen is already open, or the game's list is not
    /// available.</exception>
    Task<Fighter?> ShowCharacterList(CharacterListOptions options);

    /// <summary>Opens the stage list of the game's Quick Select. Works like <see cref="ShowCharacterList"/>.</summary>
    /// <returns>The chosen stage, or null when the player went back or the game went to another screen.</returns>
    /// <exception cref="InvalidOperationException">A list or plugin screen is already open, or the game's list is not
    /// available.</exception>
    Task<Stage?> ShowStageList(StageListOptions options);
}
