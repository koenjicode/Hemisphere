namespace Hemisphere.Plugin.Services;

/// <summary>Runs game modes made by plugins.</summary>
public interface IGameModes : IHemisphereService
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
}

/// <summary>A game mode made by a plugin. Derive from it, and start it with <see cref="IGameModes.Start"/>.</summary>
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
    /// <remarks>A rematch from the after-battle menu plays the same match again before this returns.
    /// <see cref="BattleOptions.Mode"/> and <see cref="BattleOptions.Type"/> are ignored: the mode's
    /// <see cref="CustomGameMode.Base"/> decides them.</remarks>
    /// <returns>What the player chose to do after the match.</returns>
    public abstract Task<AfterBattleChoice> Battle(BattleOptions options);
}

/// <summary>The three options of the game's difficulty select.</summary>
public enum ModeDifficulty
{
    Easy,
    Normal,
    Hard,
}

/// <summary>Where the player wants to go after a match, from the after-battle menu or the pause menu.</summary>
public enum AfterBattleChoice
{
    MainMenu,
    CharacterSelect,
    StageSelect,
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
