namespace Hemisphere.Plugin.Services;

/// <summary>Runs game modes made by plugins.</summary>
public interface ICustomGameModes : IHemisphereService
{
    /// <summary>Whether a custom mode, from any plugin, is running.</summary>
    bool IsRunning { get; }

    /// <summary>
    /// Starts <paramref name="mode"/>, usually from a main menu entry's <see cref="IMainMenuEntry.OnTriggered"/>. The
    /// main menu stays open until the mode asks for its first screen.
    /// </summary>
    /// <remarks>
    /// One custom mode runs at a time. The mode ends when <see cref="CustomGameMode.RunAsync"/> returns, which takes the
    /// player back to the main menu, or when the player leaves for another game mode. Can be called from any thread.
    /// </remarks>
    /// <returns>A task that completes when the mode has ended: true, or false when it could not start (another custom
    /// mode is running, the main menu is not open, its <see cref="CustomGameMode.Base"/> is not supported yet, or the game
    /// version is not supported). Errors in the mode are logged, not thrown here.</returns>
    Task<bool> Start(CustomGameMode mode);

    /// <summary>
    /// Raised when a match of this plugin's running custom mode is decided, before its post menu. The handler can end the
    /// match itself, such as with <see cref="FinishedMatch.MainMenu"/>, or set its own menu with
    /// <see cref="FinishedMatch.PostMenu"/>. When it does neither, the game shows the original menu.
    /// </summary>
    /// <remarks>
    /// Other plugins' modes and the game's own modes do not raise it. The end of the match stays on screen until every
    /// handler has returned, so a handler can await things such as an <see cref="IModalGui"/> modal. Handlers run on the
    /// game thread, as do their awaits. The errors of a handler are logged. Raised again when a rematch is decided, and not
    /// at all when the player leaves from the pause menu. The mode's screens, such as
    /// <see cref="ModeContext.CharacterSelect"/>, cannot be opened in a handler: end the match first.
    /// </remarks>
    event Func<FinishedMatch, Task>? OnMatchFinished;
}

/// <summary>A game mode made by a plugin. Derive from it, and start it with <see cref="ICustomGameModes.Start"/>.</summary>
/// <remarks>The same object can be started again after it ended; fields then keep their values.</remarks>
public abstract class CustomGameMode
{
    /// <summary>The mode's own key, such as <c>super-survival</c>. What Hemisphere saves for the mode is stored under
    /// it, so keep it the same between versions. Not shown to the player.</summary>
    public abstract string Id { get; }

    /// <summary>The game mode it is built on, which supplies the battle rules and the after-battle menu.</summary>
    /// <remarks>Only <see cref="GameMode.Versus"/> (as Player vs CPU) is supported for now.</remarks>
    public virtual GameMode Base => GameMode.Versus;

    /// <summary>
    /// Plays the mode from start to finish: await the screens of <paramref name="ctx"/> in any order. Runs on the game
    /// thread, as do its awaits.
    /// </summary>
    /// <remarks>Between screens the game waits for the next one, so don't await anything slow there. When the player
    /// leaves the mode some other way, the pending screen throws <see cref="OperationCanceledException"/>; let it out.</remarks>
    public abstract Task RunAsync(ModeContext ctx);
}

/// <summary>The screens a running <see cref="CustomGameMode"/> can show. A screen returns null when the player backs out
/// of it; the mode decides where that leads.</summary>
public abstract class ModeContext
{
    /// <summary>Cancelled when the mode ends.</summary>
    public abstract CancellationToken Ended { get; }

    /// <summary>
    /// Shows a help modal the first time the player starts this mode, and does nothing after that. Hemisphere
    /// remembers it per <see cref="CustomGameMode.Id"/>, in <c>modes.json</c> in the plugin's folder, once the player has
    /// closed the modal.
    /// </summary>
    public abstract Task ShowHelpOnce(HelpModal help);

    /// <summary>The current difficulty: the last choice on <see cref="DifficultySelect"/>, or what the player changed it to
    /// on the menu after a lost match (<see cref="BattleMenus.Arcade"/>). Such a change also moves the CPU level of the
    /// retried match by 2 per step.</summary>
    public abstract ModeDifficulty Difficulty { get; }

    /// <summary>Shows the difficulty select of Arcade Battle: Easy, Normal or Hard, with the game's own texts. Backing
    /// out asks the player to confirm first, as in Arcade.</summary>
    /// <returns>The choice, or null when the player backed out.</returns>
    public abstract Task<ModeDifficulty?> DifficultySelect();

    /// <summary>Shows side select, then a character select where the player picks only their own fighter. Going back
    /// from character select returns to side select.</summary>
    /// <param name="showSideSelect">False goes straight to character select and keeps the last side.</param>
    /// <returns>The pick, or null when the player backed out of side select.</returns>
    public abstract Task<CharacterPick?> CharacterSelect(bool showSideSelect = true);

    /// <summary>
    /// Plays a match: the loading screen, the battle and the after-battle menu. The player is
    /// <see cref="BattleOptions.Player1"/>, the CPU <see cref="BattleOptions.Player2"/>.
    /// </summary>
    /// <param name="options">The match.</param>
    /// <param name="ui">The menus and HUD of this match; null for what Versus shows.</param>
    /// <remarks>A rematch, or Continue after a loss, plays the same match again before this returns.
    /// <see cref="BattleOptions.Mode"/> and <see cref="BattleOptions.Type"/> are ignored: the mode's
    /// <see cref="CustomGameMode.Base"/> decides them.</remarks>
    /// <returns>What the player, or <see cref="ICustomGameModes.OnMatchFinished"/>, chose to do after the match.</returns>
    public abstract Task<AfterBattleChoice> Battle(BattleOptions options, BattleUi? ui = null);

    /// <summary>How the last <see cref="Battle"/> ended, or null when no round of it was fought. Feed a health from it to
    /// <see cref="BattleFighter.StartHealth"/> to carry it over to the next match.</summary>
    public abstract BattleResult? LastBattle { get; }
}

/// <summary>The end of a match in a <see cref="CustomGameMode"/>: both fighters' health when the last round ended, or when
/// the player left, in percent of their max. 0 is knocked out.</summary>
/// <param name="Player1Health">Health of <see cref="BattleOptions.Player1"/>.</param>
/// <param name="Player2Health">Health of <see cref="BattleOptions.Player2"/>.</param>
public sealed record BattleResult(float Player1Health, float Player2Health);

/// <summary>The menus and HUD of one match in a <see cref="CustomGameMode"/>.</summary>
public sealed record BattleUi
{
    /// <summary>Which pause menu and after-battle menu the match has.</summary>
    public BattleMenus Menus { get; init; }

    /// <summary>Text for the spot where Arcade shows "Stage 1" or "Final Stage"; null shows nothing.</summary>
    public string? StageText { get; init; }
}

/// <summary>An option of a menu: a text, and what happens when the player picks it.</summary>
/// <param name="Text">The text.</param>
/// <param name="OnSelected">Runs on the game thread when the player picks the option, as do its awaits.</param>
public sealed record SelectableOption(string Text, Func<Task> OnSelected)
{
    /// <param name="text">The text.</param>
    /// <param name="onSelected">Runs on the game thread when the player picks the option.</param>
    public SelectableOption(string text, Action onSelected)
        : this(text, () =>
        {
            onSelected();
            return Task.CompletedTask;
        })
    {
    }
}

/// <summary>
/// A match of a custom mode that was just decided: how it ended, and what comes next. <see cref="Rematch"/>,
/// <see cref="Continue"/>, <see cref="CharacterSelect"/>, <see cref="StageSelect"/> and <see cref="MainMenu"/> end it; they
/// can be called directly or be the bind of a <see cref="SelectableOption"/>. The first call counts.
/// </summary>
public abstract class FinishedMatch
{
    /// <summary>The player index of the winner, 0 for the left side and 1 for the right side, or null when nobody
    /// won.</summary>
    public abstract int? WinnerIndex { get; }

    /// <summary>Whether the player (<see cref="BattleOptions.Player1"/>) won.</summary>
    public abstract bool PlayerWon { get; }

    /// <summary>Health of <see cref="BattleOptions.Player1"/> when the last round ended, in percent of the fighter's max. 0
    /// is knocked out.</summary>
    public abstract float Player1Health { get; }

    /// <summary>Health of <see cref="BattleOptions.Player2"/>, as <see cref="Player1Health"/>.</summary>
    public abstract float Player2Health { get; }

    /// <summary>The options of the menu that opens once the <see cref="ICustomGameModes.OnMatchFinished"/> handlers are
    /// done; null or empty for the original menu of <see cref="BattleUi.Menus"/> (after a won match, Arcade shows its win
    /// window).</summary>
    /// <remarks>The menu closes when the player picks an option, and then the option's bind runs. When the bind returns
    /// without ending the match, such as when the player said no to a modal, the menu opens again with the options this has
    /// by then. When a bind fails, the error is logged and the original menu opens.</remarks>
    public IReadOnlyList<SelectableOption>? PostMenu { get; set; }

    /// <summary>Plays the same match again, without a loading screen. <see cref="ModeContext.Battle"/> does not return
    /// yet.</summary>
    public abstract void Rematch();

    /// <summary>Ends the match: <see cref="ModeContext.Battle"/> returns <see cref="AfterBattleChoice.Continue"/>.</summary>
    public abstract void Continue();

    /// <summary>Ends the match: <see cref="ModeContext.Battle"/> returns <see cref="AfterBattleChoice.CharacterSelect"/>.</summary>
    public abstract void CharacterSelect();

    /// <summary>Ends the match: <see cref="ModeContext.Battle"/> returns <see cref="AfterBattleChoice.StageSelect"/>.</summary>
    public abstract void StageSelect();

    /// <summary>Ends the match: <see cref="ModeContext.Battle"/> returns <see cref="AfterBattleChoice.MainMenu"/>.</summary>
    public abstract void MainMenu();
}

/// <summary>A set of battle menus the game has.</summary>
public enum BattleMenus
{
    /// <summary>Versus's pause menu, and its menu after every match.</summary>
    Versus,

    /// <summary>Arcade's shorter pause menu. A won match ends with <see cref="AfterBattleChoice.Continue"/>; a lost one
    /// shows Continue, Change difficulty, Character select and Main menu.</summary>
    Arcade,
}

/// <summary>The three options of the game's difficulty select.</summary>
public enum ModeDifficulty
{
    Easy,
    Normal,
    Hard,
}

/// <summary>What comes after a match, for the mode to act on: what the player picked on the original post menu or the pause
/// menu, or how the plugin ended the match (<see cref="FinishedMatch"/>).</summary>
public enum AfterBattleChoice
{
    MainMenu,
    CharacterSelect,
    StageSelect,

    /// <summary>The mode goes on, without a menu: the player won a match with <see cref="BattleMenus.Arcade"/>, or
    /// the plugin called <see cref="FinishedMatch.Continue"/>.</summary>
    Continue,
}

/// <summary>What the player picked on <see cref="ModeContext.CharacterSelect"/>.</summary>
/// <param name="FighterId">The fighter.</param>
/// <param name="CostumeType">As <see cref="BattleFighter.CostumeType"/>.</param>
/// <param name="CustomizeSlot">As <see cref="BattleFighter.CustomizeSlot"/>.</param>
/// <param name="Side">The side the player is on.</param>
public sealed record CharacterPick(FighterId FighterId, int CostumeType, int CustomizeSlot, PlayerSide Side)
{
    /// <summary>The pick as <see cref="BattleOptions.Player1"/>.</summary>
    public BattleFighter ToFighter() => new()
    {
        FighterId = FighterId,
        CostumeType = CostumeType,
        CustomizeSlot = CustomizeSlot,
    };
}
