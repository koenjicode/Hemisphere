using Hemisphere.Helper;

namespace Hemisphere.Plugin.Services;

/// <summary>The options the game has for its menu at the end of a match.</summary>
public enum EndMenuItem
{
    /// <summary>"Rematch": plays the same match again.</summary>
    Rematch = 0,

    /// <summary>"Select Character": ends the mode, see <see cref="FinishedMatch.EndMenu"/>.</summary>
    CharacterSelect = 2,

    /// <summary>"Select Stage": ends the mode, see <see cref="FinishedMatch.EndMenu"/>.</summary>
    StageSelect = 3,

    /// <summary>"Quick Select": the player picks fighters and a stage on the same screen, and the match starts again with
    /// them.</summary>
    QuickSelect = 4,

    /// <summary>"Main Menu": ends the mode.</summary>
    MainMenu = 5,

    /// <summary>"Fight Next Opponent", the only option of Arcade's win window: ends the match, as
    /// <see cref="FinishedMatch.End"/>.</summary>
    NextOpponent = 0x16,

    /// <summary>"Rematch with Random Stage". The game only shows it when a Tournament Mode setting is on, but it can always be
    /// added.</summary>
    RematchRandomStage = 0x19,
}

/// <summary>One option of an <see cref="EndMenu"/>: one of the game's (<see cref="Item"/>), or a plugin's own.</summary>
/// <remarks>An <see cref="EndMenuItem"/> and a <see cref="SelectableOption"/> can be used wherever one of these is
/// expected.</remarks>
public sealed class EndMenuOption
{
    private readonly SelectableOption? _own;

    /// <summary>One of the game's options, which does what it does in the game.</summary>
    /// <param name="item">The option.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="item"/> is not a value of the enum.</exception>
    public EndMenuOption(EndMenuItem item)
    {
        if (!Enum.IsDefined(item))
        {
            throw new ArgumentOutOfRangeException(nameof(item), item, "Not an end menu option.");
        }

        Item = item;
    }

    /// <summary>One of the game's options, with the game's text but another action.</summary>
    /// <param name="item">The option.</param>
    /// <param name="onSelected">Runs on the game thread instead of the game's action, as do its awaits.</param>
    public EndMenuOption(EndMenuItem item, Func<Task> onSelected)
        : this(item)
    {
        ArgumentNullException.ThrowIfNull(onSelected);
        OnSelected = onSelected;
    }

    /// <inheritdoc cref="EndMenuOption(EndMenuItem, Func{Task})"/>
    public EndMenuOption(EndMenuItem item, Action onSelected)
        : this(item)
    {
        ArgumentNullException.ThrowIfNull(onSelected);
        OnSelected = () =>
        {
            onSelected();
            return Task.CompletedTask;
        };
    }

    /// <summary>An option of the plugin's own.</summary>
    /// <param name="option">Its text and action.</param>
    public EndMenuOption(SelectableOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        _own = option;
        OnSelected = option.OnSelected;
    }

    /// <summary>Which of the game's options this is; null for a plugin's own.</summary>
    public EndMenuItem? Item { get; }

    /// <summary>The text of a plugin's own option; null for one of the game's, which has the game's text.</summary>
    public HemisphereText? Text => _own?.Text;

    /// <summary>What happens when the player picks it; null for the game's own action.</summary>
    public Func<Task>? OnSelected { get; }

    public static implicit operator EndMenuOption(EndMenuItem item) => new(item);

    public static implicit operator EndMenuOption(SelectableOption option) => new(option);

    public override string ToString() => Text?.ToString() ?? Item.ToString()!;

    /// <summary>Whether both are the same one of the game's options, with any action, or made from the same
    /// <see cref="SelectableOption"/> object.</summary>
    internal bool IsSameAs(EndMenuOption other) =>
        ReferenceEquals(this, other)
        || (Item is { } item ? item == other.Item : _own is not null && ReferenceEquals(_own, other._own));
}

/// <summary>The options of the game's menu at the end of a match, from top to bottom: see
/// <see cref="FinishedMatch.EndMenu"/>.</summary>
/// <remarks>
/// An option is in the menu once. Adding or inserting one that is already there moves it, and it keeps its action when the new
/// one has none. Options of the plugin's own are found by their <see cref="SelectableOption"/> object, so keep that to move or
/// remove them later.
/// </remarks>
/// <example>
/// <code>
/// OnCompleted = match =>
/// {
///     var menu = match.EndMenu;
///     menu.Remove(EndMenuItem.StageSelect);
///     menu.InsertAfter(EndMenuItem.Rematch, new SelectableOption("Next fight", match.End));
///     menu.Bind(EndMenuItem.CharacterSelect, () => { pickAgain = true; match.End(); });
///     menu.MoveToTop(EndMenuItem.CharacterSelect);
///
///     // Or all of it at once:
///     match.EndMenu = [new SelectableOption("Next fight", match.End), EndMenuItem.Rematch, EndMenuItem.MainMenu];
/// },
/// </code>
/// </example>
public sealed class EndMenu : BattleMenuOptions<EndMenuOption>
{
    /// <summary>How many options fit comfortably where the game puts its menu. With more, the menu moves up by half an option for
    /// each, so its bottom stays in the same place.</summary>
    public const int SafeAmountCount = 8;

    /// <summary>How many options Hemisphere has room for, which is more than fit on the screen. When there are more, only the
    /// first ones are shown and a warning is logged.</summary>
    public const int MaxOptions = 32;

    /// <summary>Gives one of the game's options another action; its text stays. Nothing happens when it is not in the
    /// menu.</summary>
    /// <param name="item">The option.</param>
    /// <param name="onSelected">Runs on the game thread when the player picks the option.</param>
    /// <returns>Whether it is in the menu.</returns>
    public bool Bind(EndMenuItem item, Action onSelected) => Replace(new EndMenuOption(item, onSelected));

    /// <summary>As <see cref="Bind(EndMenuItem, Action)"/>, for an action that awaits something.</summary>
    public bool Bind(EndMenuItem item, Func<Task> onSelected) => Replace(new EndMenuOption(item, onSelected));

    private protected override bool IsSame(EndMenuOption option, EndMenuOption other) => option.IsSameAs(other);

    private protected override bool HasBind(EndMenuOption option) => option.OnSelected is not null;
}
