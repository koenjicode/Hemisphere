using Hemisphere.Utility;

namespace Hemisphere.GameModes;

/// <summary>The options of the game's Versus pause menu, and of the one over its videos. Each one does what it does in the game
/// unless it has a bind.</summary>
public enum PauseMenuItem
{
    /// <summary>"Skip Movie": ends the video. Only for <see cref="ModeContext.PlayVideo"/>; in a match it is left out, unless
    /// it has a bind.</summary>
    SkipMovie = 1,

    /// <summary>"Move List".</summary>
    MoveList = 3,

    /// <summary>"Sound Options".</summary>
    SoundOptions = 4,

    /// <summary>"Controller Setup".</summary>
    ControllerSetup = 5,

    /// <summary>"Select Stage": ends the mode, unless it has a bind.</summary>
    StageSelect = 6,

    /// <summary>"Select Character": ends the mode, unless it has a bind.</summary>
    CharacterSelect = 9,

    /// <summary>"Quick Select": the player picks fighters and a stage on the same screen, and the match starts again with
    /// them.</summary>
    QuickSelect = 0xA,

    /// <summary>"Main Menu": ends the mode.</summary>
    MainMenu = 0x14,

    /// <summary>"Photo Mode". Left out while the game says it is unavailable, unless it has a bind.</summary>
    PhotoMode = 0x1E,
}

/// <summary>One option of a <see cref="PauseMenu"/>: one of the game's (<see cref="Item"/>), or a plugin's own.</summary>
/// <remarks>A <see cref="PauseMenuItem"/> and a <see cref="SelectableOption"/> can be used wherever one of these is
/// expected.</remarks>
public sealed class PauseMenuOption
{
    private readonly SelectableOption? _own;

    /// <summary>One of the game's options, which does what it does in the game.</summary>
    /// <param name="item">The option.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="item"/> is not a value of the enum.</exception>
    public PauseMenuOption(PauseMenuItem item)
    {
        if (!Enum.IsDefined(item))
        {
            throw new ArgumentOutOfRangeException(nameof(item), item, "Not a pause menu option.");
        }

        Item = item;
    }

    /// <summary>One of the game's options, with the game's text but another action. The game's "Return to ...?" question does
    /// not show then.</summary>
    /// <param name="item">The option.</param>
    /// <param name="onTriggered">Runs on the game thread instead of the game's action, as do its awaits.</param>
    public PauseMenuOption(PauseMenuItem item, Func<PausedMatch, Task> onTriggered)
        : this(item)
    {
        ArgumentNullException.ThrowIfNull(onTriggered);
        OnTriggered = onTriggered;
    }

    /// <inheritdoc cref="PauseMenuOption(PauseMenuItem, Func{PausedMatch, Task})"/>
    public PauseMenuOption(PauseMenuItem item, Action<PausedMatch> onTriggered)
        : this(item)
    {
        ArgumentNullException.ThrowIfNull(onTriggered);
        OnTriggered = ToTask(onTriggered);
    }

    /// <summary>An option of the plugin's own that does something with the match.</summary>
    /// <param name="label">The text.</param>
    /// <param name="onTriggered">Runs on the game thread when the player picks the option, as do its awaits.</param>
    public PauseMenuOption(HemisphereText label, Func<PausedMatch, Task> onTriggered)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(onTriggered);
        Label = label;
        OnTriggered = onTriggered;
    }

    /// <inheritdoc cref="PauseMenuOption(HemisphereText, Func{PausedMatch, Task})"/>
    public PauseMenuOption(HemisphereText label, Action<PausedMatch> onTriggered)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(onTriggered);
        Label = label;
        OnTriggered = ToTask(onTriggered);
    }

    /// <summary>An option of the plugin's own that leaves the match as it is.</summary>
    /// <param name="option">Its text and action.</param>
    public PauseMenuOption(SelectableOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        _own = option;
        Label = option.Label;
        OnTriggered = _ => option.OnTriggered();
    }

    /// <summary>Which of the game's options this is; null for a plugin's own.</summary>
    public PauseMenuItem? Item { get; }

    /// <summary>The text of a plugin's own option; null for one of the game's, which has the game's text.</summary>
    public HemisphereText? Label { get; }

    /// <summary>What happens when the player picks it; null for the game's own action.</summary>
    public Func<PausedMatch, Task>? OnTriggered { get; }

    public static implicit operator PauseMenuOption(PauseMenuItem item) => new(item);

    public static implicit operator PauseMenuOption(SelectableOption option) => new(option);

    public override string ToString() => Label?.ToString() ?? Item.ToString()!;

    /// <summary>Whether both are the same one of the game's options, with any action, or made from the same
    /// <see cref="SelectableOption"/> object.</summary>
    internal bool IsSameAs(PauseMenuOption other) =>
        ReferenceEquals(this, other)
        || (Item is { } item ? item == other.Item : _own is not null && ReferenceEquals(_own, other._own));

    private static Func<PausedMatch, Task> ToTask(Action<PausedMatch> action)
    {
        Handlers.CheckNotAsyncVoid(action, "onTriggered");
        return match =>
        {
            action(match);
            return Task.CompletedTask;
        };
    }
}

/// <summary>The options of the pause menu of a match, from top to bottom: see <see cref="BattleSetup.PauseMenu"/>. Also those of a
/// video, see <see cref="VideoSetup.PauseMenu"/>.</summary>
/// <remarks>
/// The menu on screen is read from this when the player pauses, so a change shows the next time.
/// <para>Back always resumes the match. There is room for about 20 options on the screen.</para>
/// </remarks>
/// <example>
/// <code>
/// PauseMenu =
/// [
///     PauseMenuItem.MoveList,
///     PauseMenuItem.ControllerSetup,
///     new SelectableOption("Run info", ShowRunInfo),
///     new PauseMenuOption("Restart match", match => match.Restart()),
///     new PauseMenuOption(PauseMenuItem.CharacterSelect, match => { pickAgain = true; match.End(); }),
///     PauseMenuItem.MainMenu,
/// ],
/// </code>
/// </example>
public sealed class PauseMenu : BattleMenuOptions<PauseMenuOption>
{
    /// <summary>The game's own pause menu, to change before it goes into <see cref="BattleSetup.PauseMenu"/>.</summary>
    /// <param name="menus">Whose menu: Versus's, or Arcade's shorter one.</param>
    public static PauseMenu CreateDefault(BattleMenus menus = BattleMenus.Versus) => menus == BattleMenus.Arcade
        ?
        [
            PauseMenuItem.MoveList, PauseMenuItem.SoundOptions, PauseMenuItem.ControllerSetup, PauseMenuItem.CharacterSelect,
            PauseMenuItem.MainMenu,
        ]
        :
        [
            PauseMenuItem.MoveList, PauseMenuItem.SoundOptions, PauseMenuItem.ControllerSetup, PauseMenuItem.CharacterSelect,
            PauseMenuItem.StageSelect, PauseMenuItem.QuickSelect, PauseMenuItem.PhotoMode, PauseMenuItem.MainMenu,
        ];

    /// <summary>The menu of a video, to change before it goes into <see cref="VideoSetup.PauseMenu"/>: Skip Movie and Main
    /// Menu.</summary>
    public static PauseMenu CreateVideoDefault() => [PauseMenuItem.SkipMovie, PauseMenuItem.MainMenu];

    /// <summary>Gives one of the game's options another action; its text stays. Nothing happens when it is not in the
    /// menu.</summary>
    /// <param name="item">The option.</param>
    /// <param name="onTriggered">Runs on the game thread when the player picks the option.</param>
    /// <returns>Whether it is in the menu.</returns>
    public bool Bind(PauseMenuItem item, Action<PausedMatch> onTriggered) => Replace(new PauseMenuOption(item, onTriggered));

    /// <summary>As <see cref="Bind(PauseMenuItem, Action{PausedMatch})"/>, for an action that awaits something.</summary>
    public bool Bind(PauseMenuItem item, Func<PausedMatch, Task> onTriggered) => Replace(new PauseMenuOption(item, onTriggered));

    private protected override bool IsSame(PauseMenuOption option, PauseMenuOption other) => option.IsSameAs(other);

    private protected override bool HasBind(PauseMenuOption option) => option.OnTriggered is not null;
}

/// <summary>
/// The match or video that is paused, for the bind of a <see cref="PauseMenuOption"/>. The first call counts, and takes effect when the
/// bind is done. Without a call, also when the bind failed, the pause menu comes back.
/// </summary>
public abstract class PausedMatch
{
    /// <summary>Closes the menu; the match or video goes on.</summary>
    public abstract void Resume();

    /// <summary>Plays the same match again from the first round, without a loading screen. <see cref="ModeContext.PlayBattle"/> does
    /// not return yet. A video plays from its start.</summary>
    public abstract void Restart();

    /// <summary>Ends the match undecided: <see cref="ModeContext.PlayBattle"/> returns, and the mode decides what comes next.
    /// <see cref="BattleSetup.OnCompleted"/> does not run. For a video this is skipping it: <see cref="ModeContext.PlayVideo"/>
    /// returns.</summary>
    public abstract void End();

    /// <summary>Ends the match or video and the mode, and goes to the main menu. <see cref="ModeContext.PlayBattle"/> or
    /// <see cref="ModeContext.PlayVideo"/> does not return: it throws <see cref="OperationCanceledException"/>, see <see cref="CustomGameMode.RunAsync"/>.</summary>
    public abstract void MainMenu();
}
