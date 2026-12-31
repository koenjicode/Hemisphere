using System.Runtime.CompilerServices;
using Hemisphere.Data;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;
using Hemisphere.Utility;

namespace Hemisphere.GameModes;

/// <summary>A game mode made by a plugin. Derive from it, and start it with <see cref="IGame.StartMode"/>.</summary>
/// <remarks>The same object can be started again after it ended; fields then keep their values.</remarks>
public abstract class CustomGameMode
{
    /// <summary>The mode's own name in the log, such as <c>super-survival</c>. Not shown to the player.</summary>
    public abstract string Id { get; }

    /// <summary>The game mode it is built on, which supplies the battle rules and the after-battle menu.</summary>
    /// <remarks>Only <see cref="GameMode.Versus"/> (as Player vs CPU) is supported for now.</remarks>
    public virtual GameMode Base => GameMode.Versus;

    /// <summary>Plays the mode from start to finish: await the screens of <paramref name="ctx"/> in any order. Runs on the game
    /// thread, as do its awaits.</summary>
    /// <remarks>
    /// The game waits between screens, so don't await anything slow there.
    /// <para>When the player leaves the mode, the pending screen throws <see cref="OperationCanceledException"/>. Let it out.
    /// Code that must always run, such as saving a best streak, belongs in a <c>finally</c> around the screens. No screen can
    /// be opened there.</para>
    /// </remarks>
    public abstract Task RunAsync(ModeContext ctx);
}

/// <summary>The screens a running <see cref="CustomGameMode"/> can show. A screen returns null when the player backs out
/// of it; the mode decides where that leads.</summary>
public abstract class ModeContext
{
    /// <summary>Cancelled when the mode ends.</summary>
    public abstract CancellationToken Ended { get; }

    /// <summary>The last choice on <see cref="ShowDifficultySelect"/>, or what the player changed it to on the menu after a
    /// lost match (<see cref="BattleMenus.Arcade"/>). That change also moves the CPU level of the retried match by 2 per
    /// step.</summary>
    public abstract ModeDifficulty Difficulty { get; }

    /// <summary>Shows the difficulty select of Arcade Battle: Easy, Normal or Hard. Backing out asks the player to confirm
    /// first.</summary>
    /// <returns>The choice, or null when the player backed out.</returns>
    public abstract Task<ModeDifficulty?> ShowDifficultySelect();

    /// <summary>Shows side select, then a character select where the player picks only their own fighter. Going back
    /// from character select returns to side select.</summary>
    /// <param name="showSideSelect">False goes straight to character select and keeps the last side.</param>
    /// <returns>The pick, or null when the player backed out of side select.</returns>
    public abstract Task<CharacterPick?> ShowCharacterSelect(bool showSideSelect = true);

    /// <summary>Plays a match: the loading screen, the battle and what comes after it. The player is
    /// <see cref="BattleOptions.Player1"/>, the CPU <see cref="BattleOptions.Player2"/>.</summary>
    /// <param name="options">The match. <see cref="BattleOptions.Mode"/> and <see cref="BattleOptions.Type"/> are ignored: the
    /// mode's <see cref="CustomGameMode.Base"/> decides them.</param>
    /// <param name="setup">The menus and HUD of this match, and what happens when it is decided. Null is as in Versus.</param>
    /// <returns>A task that completes when the match ended with <see cref="FinishedMatch.End"/>, <see cref="PausedMatch.End"/>
    /// or Arcade's win window (<see cref="BattleMenus.Arcade"/>), after any rematches. Every other way out ends the mode and
    /// cancels the task: see <see cref="CustomGameMode.RunAsync"/>.</returns>
    public abstract Task PlayBattle(BattleOptions options, BattleSetup? setup = null);

    /// <summary>Plays a video full screen, and returns once it has ended or the player has skipped it from the pause menu. The
    /// game's music is paused meanwhile, unless <see cref="VideoSetup.BGM"/> is set.</summary>
    /// <param name="path">A CRI Sofdec file (<c>.usm</c>). A relative path starts at the plugin's folder.</param>
    /// <param name="setup">The volume, the music and the pause menu; null for the defaults.</param>
    /// <remarks>Convert other formats, such as MP4, first, for example with CRI's Sofdec Encoding Wizard (choose Sofdec.Prime).
    /// A video that the game can't play is logged, and the mode goes on as if it had ended.</remarks>
    /// <exception cref="FileNotFoundException">There is no file at <paramref name="path"/>.</exception>
    /// <exception cref="InvalidDataException">The file is not a <c>.usm</c> video.</exception>
    /// <example>Play it only the first time:
    /// <code>
    /// if (!plugin.HasKey("SeenIntro"))
    /// {
    ///     await ctx.PlayVideo("intro.usm");
    ///     plugin.SetKey("SeenIntro", true);
    /// }
    /// </code></example>
    public abstract Task PlayVideo(string path, VideoSetup? setup = null);

    /// <summary>Fires a moveset extra property on a fighter, as a move does: healing, damage, stocks, statuses and the
    /// rest.</summary>
    /// <param name="player">The fighter the property runs on. Properties that affect "the opponent" affect the other
    /// fighter.</param>
    /// <param name="propertyId">What to do, such as <see cref="ExtraPropertyId.Heal"/>. Other IDs can be passed as numbers,
    /// from 0x8000 up.</param>
    /// <param name="value">The property's parameter, such as the health to heal.</param>
    /// <returns>True when the property was queued. False when the fighter is not in a running battle of this mode, or in an
    /// online match.</returns>
    /// <remarks>Use it on the game thread. The property runs at the start of the next battle frame, so it waits while the game
    /// is paused, and is dropped if the battle ends first. The game skips some properties for certain fighters or modes, and
    /// some only work while a hit is processed.</remarks>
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

    /// <summary>One of <see cref="IAudio.BGMs"/> to play with the video, besides its own sound. Null for none.</summary>
    /// <remarks>It pauses with the video, and stops when the video ends or is skipped.</remarks>
    public BGM? BGM { get; init; }

    /// <summary>The options of the pause menu. Null for <see cref="GameModes.PauseMenu.CreateVideoDefault"/>: Skip Movie and
    /// Main Menu. With an empty one the video can't be paused or skipped.</summary>
    /// <remarks>In a bind, <see cref="PausedMatch.End"/> skips the video. The game's options that need a match, such as Move
    /// List, are left out unless they have a bind.</remarks>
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
///     await ctx.PlayBattle(NextMatch(stage), new BattleSetup
///     {
///         Menus = BattleMenus.Arcade,
///         OnCompleted = match =>
///         {
///             if (match.PlayerWon)
///             {
///                 stage++;
///                 return; // Arcade's win window, then PlayBattle returns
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
    /// <summary>Which pause menu and after-battle menu the match has.</summary>
    public BattleMenus Menus { get; init; }

    /// <summary>The options of the pause menu; null or empty for the pause menu of <see cref="Menus"/>.</summary>
    /// <remarks>See <see cref="PausedMatch"/> for what a bind can do with the match.</remarks>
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
    /// <see cref="HideWinStreak"/>, <see cref="DisableIntroAndOutroSkipping"/>, <see cref="HideButtonHelp"/> and
    /// <see cref="HideVersionInfo"/>. "Fixed Rules" also sets 3 rounds of 60 seconds. The rematch options only count for the
    /// game's own after-battle menu. To read the player's choices, use <see cref="GameOptionSettings.Tournament"/> of
    /// <see cref="IProfile.Settings"/>.</remarks>
    public bool TournamentModeEnabled { get; init; }

    /// <summary>Text for the spot where Arcade shows "Stage 1" or "Final Stage"; null shows nothing.</summary>
    public HemisphereText? StageText { get; init; }

    /// <summary>Runs when the match is decided, before its post menu. The handler can end the match
    /// (<see cref="FinishedMatch.End"/>), change the game's menu (<see cref="FinishedMatch.EndMenu"/>) or show its own first
    /// (<see cref="FinishedMatch.PostMenu"/>). To await something, use <see cref="OnCompletedAsync"/>.</summary>
    /// <remarks>Runs on the game thread, again after each rematch, and not when the player leaves from the pause menu. The
    /// mode's screens can't be opened in it: end the match, and open them in <see cref="CustomGameMode.RunAsync"/>.</remarks>
    /// <exception cref="ArgumentException">The handler is an <c>async</c> lambda or method.</exception>
    public Action<FinishedMatch>? OnCompleted
    {
        get;
        init => field = Handlers.CheckNotAsync(value, nameof(OnCompletedAsync));
    }

    /// <summary>As <see cref="OnCompleted"/>, for a handler that awaits something, such as an <see cref="IModalGui"/> modal.
    /// The end of the match stays on screen until it is done. When both are set, <see cref="OnCompleted"/> runs
    /// first.</summary>
    public Func<FinishedMatch, Task>? OnCompletedAsync { get; init; }
}

/// <summary>An option of a menu: a text, and what happens when the player picks it.</summary>
/// <param name="Label">The text.</param>
/// <param name="OnTriggered">Runs on the game thread when the player picks the option, as do its awaits.</param>
public sealed record SelectableOption(HemisphereText Label, Func<Task> OnTriggered)
{
    /// <param name="label">The text.</param>
    /// <param name="onTriggered">Runs on the game thread when the player picks the option.</param>
    public SelectableOption(HemisphereText label, Action onTriggered)
        : this(label, Handlers.ToTask(onTriggered))
    {
    }
}

/// <summary>A match of a custom mode that was just decided: how it ended, and what comes next. <see cref="Rematch"/>,
/// <see cref="End"/> and <see cref="MainMenu"/> decide that, called directly or as the bind of a
/// <see cref="SelectableOption"/>. The first call counts.</summary>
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

    /// <summary>The options of a menu of your own, which opens after the match's handler in place of <see cref="EndMenu"/>.
    /// Null or empty for none.</summary>
    /// <remarks>The menu closes when the player picks an option, and then its bind runs. When the bind returns without ending
    /// the match, the menu opens again with the options this has by then, or the original menu opens when this is null. When a
    /// bind fails, the error is logged and the original menu opens.</remarks>
    public IReadOnlyList<SelectableOption>? PostMenu { get; set; }

    /// <summary>The options of the game's own menu after the match, from top to bottom. Change them before the menu opens, or
    /// set a whole new list.</summary>
    /// <remarks>
    /// Unchanged or empty, the game shows the original menu of <see cref="BattleSetup.Menus"/>. A changed one always looks like
    /// Versus's, also in place of Arcade's win window and its menu after a loss, and can't have Change difficulty.
    /// <para>The game's options keep their action unless they have a bind. Rematches play the match and run the handler again,
    /// <see cref="EndMenuItem.NextOpponent"/> ends the match, and the others end the mode.</para>
    /// <para>The menu stays on screen while a bind runs. When the bind returns without ending the match, or fails, the player
    /// can pick again. When a bind fails and every option has one, the mode ends.</para>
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

    /// <summary>Plays the same match again, without a loading screen. <see cref="ModeContext.PlayBattle"/> does not return
    /// yet.</summary>
    public abstract void Rematch();

    /// <summary>Ends the match: <see cref="ModeContext.PlayBattle"/> returns, and the mode decides what comes next.</summary>
    public abstract void End();

    /// <summary>Ends the match and the mode, and goes to the main menu. <see cref="ModeContext.PlayBattle"/> does not return:
    /// it throws <see cref="OperationCanceledException"/>, see <see cref="CustomGameMode.RunAsync"/>.</summary>
    public abstract void MainMenu();
}

/// <summary>A set of battle menus the game has.</summary>
public enum BattleMenus
{
    /// <summary>Versus's pause menu, and its menu after every match.</summary>
    Versus,

    /// <summary>Arcade's shorter pause menu. A won match shows the win window, and then <see cref="ModeContext.PlayBattle"/>
    /// returns; a lost one shows Continue (a rematch), Change difficulty, Character select and Main menu.</summary>
    Arcade,
}

/// <summary>The three options of the game's difficulty select.</summary>
public enum ModeDifficulty
{
    Easy,
    Normal,
    Hard,
}

/// <summary>What the player picked on <see cref="ModeContext.ShowCharacterSelect"/>.</summary>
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
