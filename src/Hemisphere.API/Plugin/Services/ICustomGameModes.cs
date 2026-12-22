using System.Runtime.CompilerServices;
using Hemisphere.Data;
using Hemisphere.Helper;

namespace Hemisphere.Plugin.Services;

/// <summary>Runs game modes made by plugins.</summary>
public interface ICustomGameModes : IHemisphereService
{
    /// <summary>Whether a custom mode, from any plugin, is running.</summary>
    bool IsRunning { get; }

    /// <summary>
    /// Starts <paramref name="mode"/>, usually from a main menu entry's <see cref="IMainMenuItem.OnTriggered"/>. The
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

/// <summary>A game mode made by a plugin. Derive from it, and start it with <see cref="ICustomGameModes.Start"/>.</summary>
/// <remarks>The same object can be started again after it ended; fields then keep their values.</remarks>
public abstract class CustomGameMode
{
    /// <summary>The mode's own name in the log, such as <c>super-survival</c>. Not shown to the player.</summary>
    public abstract string Id { get; }

    /// <summary>The game mode it is built on, which supplies the battle rules and the after-battle menu.</summary>
    /// <remarks>Only <see cref="GameMode.Versus"/> (as Player vs CPU) is supported for now.</remarks>
    public virtual GameMode Base => GameMode.Versus;

    /// <summary>
    /// Plays the mode from start to finish: await the screens of <paramref name="ctx"/> in any order. Runs on the game
    /// thread, as do its awaits.
    /// </summary>
    /// <remarks>
    /// Between screens the game waits for the next one, so don't await anything slow there.
    /// <para>
    /// When the player leaves the mode, such as with Main menu during or after a match, the pending screen throws
    /// <see cref="OperationCanceledException"/>. Let it out: nothing after that await runs. Code that must always run, such as
    /// saving a best streak, belongs in the <c>finally</c> of a <c>try</c> around the screens. No screen can be opened there.
    /// </para>
    /// </remarks>
    public abstract Task RunAsync(ModeContext ctx);
}

/// <summary>The screens a running <see cref="CustomGameMode"/> can show. A screen returns null when the player backs out
/// of it; the mode decides where that leads.</summary>
public abstract class ModeContext
{
    /// <summary>Cancelled when the mode ends.</summary>
    public abstract CancellationToken Ended { get; }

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
    /// Plays a match: the loading screen, the battle and what comes after it. The player is
    /// <see cref="BattleOptions.Player1"/>, the CPU <see cref="BattleOptions.Player2"/>.
    /// </summary>
    /// <param name="options">The match.</param>
    /// <param name="setup">The menus and HUD of this match, and what happens when it is decided; null for what Versus
    /// shows.</param>
    /// <remarks>
    /// <see cref="BattleOptions.Mode"/> and <see cref="BattleOptions.Type"/> are ignored: the mode's
    /// <see cref="CustomGameMode.Base"/> decides them.
    /// </remarks>
    /// <returns>A task that completes when the match ended with <see cref="FinishedMatch.End"/>, <see cref="PausedMatch.End"/> or
    /// Arcade's win window (<see cref="BattleMenus.Arcade"/>). A rematch plays the same match again first. Every other way out,
    /// such as Main menu on the pause menu, ends the mode: the task is then cancelled, see <see cref="CustomGameMode.RunAsync"/>.</returns>
    public abstract Task Battle(BattleOptions options, BattleSetup? setup = null);

    /// <summary>
    /// Plays a video full screen, such as an introduction to the mode, and returns once it has ended or the player has skipped
    /// it. The player skips it as they do the game's own: with the pause button, which pauses the video and opens the pause
    /// menu. The game's music is paused meanwhile, unless <see cref="VideoSetup.BGM"/> has music for the video.
    /// </summary>
    /// <param name="path">The video: a CRI Sofdec file (<c>.usm</c>), as the game's own are. A relative path starts at the plugin's
    /// folder.</param>
    /// <param name="setup">The volume, the music and the pause menu; null for the defaults.</param>
    /// <remarks>
    /// Other formats, such as MP4, have to be converted first, for example with CRI's Sofdec Encoding Wizard (choose
    /// Sofdec.Prime).
    /// <para>To play it only the first time, save a key once it returns: see
    /// <see cref="IHemispherePluginInterface.SetKey{T}"/>.</para>
    /// <para>A video that the game can't play is written to the log, and the mode goes on as if it had ended.</para>
    /// </remarks>
    /// <exception cref="FileNotFoundException">There is no file at <paramref name="path"/>.</exception>
    /// <exception cref="InvalidDataException">The file is not a <c>.usm</c> video.</exception>
    /// <example><code>
    /// if (!plugin.HasKey("SeenIntro"))
    /// {
    ///     await ctx.PlayVideo("intro.usm");
    ///     plugin.SetKey("SeenIntro", true);
    /// }
    /// </code></example>
    public abstract Task PlayVideo(string path, VideoSetup? setup = null);

    /// <summary>Fires a moveset extra property on a fighter, through the same game code a move uses: healing, damage, stocks,
    /// statuses and the rest.</summary>
    /// <param name="player">The fighter the property runs on. Properties that affect "the opponent" affect the other
    /// fighter.</param>
    /// <param name="propertyId">What to do, such as <see cref="ExtraPropertyId.Heal"/>. Other IDs can be passed as numbers;
    /// they must be 0x8000 or more.</param>
    /// <param name="value">The property's parameter, such as the health to heal.</param>
    /// <returns>True when the property was queued. False when no battle of this mode is running, the fighter is not in it, or
    /// the player is in an online match (nothing is done online).</returns>
    /// <remarks>Game thread only, while one of this mode's battles runs. The property runs at the start of the next battle
    /// frame, inside the game's battle update, so a call made while the game is paused waits until it is unpaused. It is
    /// dropped if the battle ends first. Some properties have conditions of their own in the game, such as being skipped for
    /// certain fighters or modes, or only working while a hit is being processed.</remarks>
    /// <example><code>
    /// ctx.ApplyExtraProperty(player, ExtraPropertyId.Heal, 20);
    /// ctx.ApplyExtraProperty(player.Opponent!, ExtraPropertyId.Weaken, 1);
    /// </code></example>
    public abstract bool ApplyExtraProperty(BattlePlayer player, int propertyId, int value = 0);
}

/// <summary>How <see cref="ModeContext.PlayVideo"/> plays a video.</summary>
public sealed record VideoSetup
{
    /// <summary>The volume of the video's own sound, 0 to 1, on top of the player's Master volume.</summary>
    public float Volume { get; init; } = 1;

    /// <summary>One of the game's BGMs to play with the video, as the game does for its opening movie: see
    /// <see cref="IAudio.BGMs"/>. Null for none.</summary>
    /// <remarks>It starts with the video, pauses with it, and stops when the video ends or is skipped. The next screen then
    /// starts its own music. The video's own sound plays too.</remarks>
    public BGM? BGM { get; init; }

    /// <summary>The options of the pause menu, from top to bottom. Null for <see cref="Services.PauseMenu.CreateVideoDefault"/>:
    /// Skip Movie and Main Menu. With an empty one the video can't be paused or skipped.</summary>
    /// <remarks>As on <see cref="BattleSetup.PauseMenu"/>. In the binds, <see cref="PausedMatch.End"/> skips the video. The game's
    /// options that need a match, such as Move List, are left out unless they have a bind.</remarks>
    public PauseMenu? PauseMenu { get; init; }
}

/// <summary>The menus and HUD of one match in a <see cref="CustomGameMode"/>, and what happens when it is
/// decided.</summary>
/// <example>
/// A handler written as a lambda in <see cref="CustomGameMode.RunAsync"/> can change its locals:
/// <code>
/// var stage = 1; var runOver = false;
/// while (!runOver)
/// {
///     await ctx.Battle(NextMatch(stage), new BattleSetup
///     {
///         Menus = BattleMenus.Arcade,
///         OnCompleted = match =>
///         {
///             if (match.PlayerWon)
///             {
///                 stage++;
///                 return; // Arcade's win window, then Battle returns
///             }
///
///             match.PostMenu =
///             [
///                 new SelectableOption("Character select", () => { runOver = true; match.End(); }),
///                 new SelectableOption("Main menu", match.MainMenu),
///             ];
///         },
///     });
/// }
/// </code>
/// </example>
public sealed record BattleSetup
{
    private readonly Action<FinishedMatch>? _onCompleted;

    /// <summary>Which pause menu and after-battle menu the match has.</summary>
    public BattleMenus Menus { get; init; }

    /// <summary>The options of the pause menu; null or empty for the pause menu of <see cref="Menus"/>.</summary>
    /// <remarks>The game's menu shows them, with its own look. It slides away while a bind runs. See
    /// <see cref="PausedMatch"/> for what a bind can do with the match.</remarks>
    public PauseMenu? PauseMenu { get; init; }

    /// <summary>How the player can open the pause menu.</summary>
    public PauseMenuType PauseMenuType { get; init; }

    /// <summary>Hides the win streak of both players.</summary>
    public bool HideWinStreak { get; init; }

    /// <summary>The player cannot skip the intros and outros.</summary>
    public bool DisableIntroAndOutroSkipping { get; init; }

    /// <summary>Hides the button help of the HUD.</summary>
    public bool HideButtonHelp { get; init; }

    /// <summary>Hides the game's version text in the corner of the HUD.</summary>
    public bool HideVersionInfo { get; init; }

    /// <summary>Hides the in-battle status: counter hits, punishments, combos and damage. Character Episodes hides it
    /// too.</summary>
    public bool HideBattleStatus { get; init; }

    /// <summary>Follow the player's own Tournament Settings. By default they have no effect on the match.</summary>
    /// <remarks>Each option the player turned on replaces what this setup has: <see cref="PauseMenuType"/>,
    /// <see cref="HideWinStreak"/>, <see cref="DisableIntroAndOutroSkipping"/>, <see cref="HideButtonHelp"/>,
    /// <see cref="HideVersionInfo"/>, and with "Fixed Rules" also
    /// <see cref="BattleOptions.RoundCount"/>, for 3 rounds of 60 seconds. Options that are off change nothing. The rematch
    /// options only count for the game's own after-battle menu. To read the player's choices, use
    /// <see cref="GameOptionSettings.Tournament"/> of <see cref="IPlayerSettings.Game"/>.</remarks>
    public bool TournamentModeEnabled { get; init; }

    /// <summary>Text for the spot where Arcade shows "Stage 1" or "Final Stage"; null shows nothing.</summary>
    public HemisphereText? StageText { get; init; }

    /// <summary>
    /// Runs when the match is decided, before its post menu. The handler can end the match itself, such as with
    /// <see cref="FinishedMatch.End"/>, change the game's menu with <see cref="FinishedMatch.EndMenu"/>, or show its own before
    /// that with <see cref="FinishedMatch.PostMenu"/>. When it does nothing, the game shows the original menu. For a handler that awaits something, use <see cref="OnCompletedAsync"/>.
    /// </summary>
    /// <remarks>
    /// Runs on the game thread, again after each rematch, and not at all when the player leaves from the pause menu. Its errors
    /// are logged. The mode's screens, such as <see cref="ModeContext.CharacterSelect"/>, cannot be opened in it: end the match,
    /// and open them in <see cref="CustomGameMode.RunAsync"/>.
    /// </remarks>
    /// <exception cref="ArgumentException">The handler is an <c>async</c> lambda or method. The game would not wait for
    /// it.</exception>
    public Action<FinishedMatch>? OnCompleted
    {
        get => _onCompleted;
        init
        {
            if (value?.Method.IsDefined(typeof(AsyncStateMachineAttribute), false) == true)
            {
                throw new ArgumentException($"An async handler belongs in {nameof(OnCompletedAsync)}.", nameof(value));
            }

            _onCompleted = value;
        }
    }

    /// <summary>As <see cref="OnCompleted"/>, for a handler that awaits something, such as an <see cref="IModalGui"/> modal. The
    /// end of the match stays on screen until it is done. When both are set, <see cref="OnCompleted"/> runs first.</summary>
    public Func<FinishedMatch, Task>? OnCompletedAsync { get; init; }
}

/// <summary>An option of a menu: a text, and what happens when the player picks it.</summary>
/// <param name="Text">The text.</param>
/// <param name="OnSelected">Runs on the game thread when the player picks the option, as do its awaits.</param>
public sealed record SelectableOption(HemisphereText Text, Func<Task> OnSelected)
{
    /// <param name="text">The text.</param>
    /// <param name="onSelected">Runs on the game thread when the player picks the option.</param>
    public SelectableOption(HemisphereText text, Action onSelected)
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
/// <see cref="End"/> and <see cref="MainMenu"/> decide that; they can be called directly or be the bind of a
/// <see cref="SelectableOption"/>. The first call counts.
/// </summary>
public abstract class FinishedMatch
{
    private EndMenu _endMenu = [];

    /// <summary>The player index of the winner, 0 for the left side and 1 for the right side, or null when nobody
    /// won.</summary>
    public abstract int? WinnerIndex { get; }

    /// <summary>Whether the player (<see cref="BattleOptions.Player1"/>) won.</summary>
    public abstract bool PlayerWon { get; }

    /// <summary>Health of <see cref="BattleOptions.Player1"/> when the last round ended, in percent of the fighter's max. 0
    /// is knocked out. Give it to <see cref="BattleFighter.StartHealth"/> to carry it over to the next match.</summary>
    public abstract float Player1Health { get; }

    /// <summary>Health of <see cref="BattleOptions.Player2"/>, as <see cref="Player1Health"/>.</summary>
    public abstract float Player2Health { get; }

    /// <summary>The options of a menu of the plugin's own, which opens once the match's handler is done; null or empty for none.
    /// The original menu (<see cref="EndMenu"/>) does not open then, unless an option's bind sets this to null.</summary>
    /// <remarks>On the original menu a retry is a <see cref="Rematch"/>, and Arcade's win window, which it shows after a won
    /// match, is an <see cref="End"/>. Every other exit goes to the main menu, Character select included: a mode that wants that
    /// option gives it a bind with <see cref="Services.EndMenu.Bind(EndMenuItem, Action)"/>, or sets its own menu.
    /// <para>The menu closes when the player picks an option, and then the option's bind runs. When the bind returns
    /// without ending the match, such as when the player said no to a modal, the menu opens again with the options this has
    /// by then. When a bind fails, the error is logged and the original menu opens.</para></remarks>
    public IReadOnlyList<SelectableOption>? PostMenu { get; set; }

    /// <summary>The options of the game's own menu after the match. It starts with the ones the game would show, from top to
    /// bottom; change them before the menu opens, or set a whole new list.</summary>
    /// <remarks>
    /// Left as it is, or empty, the game shows the original menu of <see cref="BattleSetup.Menus"/>. A changed one always looks
    /// like Versus's, also in place of Arcade's win window and Arcade's menu after a loss. That last one has Change difficulty,
    /// which cannot be in a changed menu.
    /// <para>The game's options do what they do in the game unless they have a bind: the rematches play the match again and the
    /// handler then runs again, and the others end the mode. <see cref="EndMenuItem.NextOpponent"/> ends the match.</para>
    /// <para>The menu stays on screen while a bind runs. When the bind returns without ending the match, the player can pick
    /// again; changes to the options do not show then. When it fails, the error is logged and the player can pick again too, or
    /// the mode ends if every option has a bind.</para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public EndMenu EndMenu
    {
        get => _endMenu;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _endMenu = value;
        }
    }

    /// <summary>Plays the same match again, without a loading screen. <see cref="ModeContext.Battle"/> does not return
    /// yet.</summary>
    public abstract void Rematch();

    /// <summary>Ends the match: <see cref="ModeContext.Battle"/> returns, and the mode decides what comes next.</summary>
    public abstract void End();

    /// <summary>Ends the match and the mode, and goes to the main menu. <see cref="ModeContext.Battle"/> does not return: it
    /// throws <see cref="OperationCanceledException"/>, see <see cref="CustomGameMode.RunAsync"/>.</summary>
    public abstract void MainMenu();
}

/// <summary>A set of battle menus the game has.</summary>
public enum BattleMenus
{
    /// <summary>Versus's pause menu, and its menu after every match.</summary>
    Versus,

    /// <summary>Arcade's shorter pause menu. A won match shows the win window, and then <see cref="ModeContext.Battle"/> returns;
    /// a lost one shows Continue (a rematch), Change difficulty, Character select and Main menu.</summary>
    Arcade,
}

/// <summary>The three options of the game's difficulty select.</summary>
public enum ModeDifficulty
{
    Easy,
    Normal,
    Hard,
}

/// <summary>What the player picked on <see cref="ModeContext.CharacterSelect"/>.</summary>
/// <param name="Fighter">The fighter.</param>
/// <param name="CostumeType">As <see cref="BattleFighter.CostumeType"/>.</param>
/// <param name="CustomizeSlot">As <see cref="BattleFighter.CustomizeSlot"/>.</param>
/// <param name="Side">The side the player is on.</param>
public sealed record CharacterPick(Fighter Fighter, int CostumeType, int CustomizeSlot, PlayerSide Side)
{
    /// <summary>The pick as <see cref="BattleOptions.Player1"/>.</summary>
    public BattleFighter ToFighter() => new()
    {
        Fighter = Fighter,
        CostumeType = CostumeType,
        CustomizeSlot = CustomizeSlot,
    };
}
