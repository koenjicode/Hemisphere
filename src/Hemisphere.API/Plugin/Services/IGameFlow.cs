using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>Who plays each side of a versus match. Each kind is one of the game's versus modes.</summary>
public enum VersusType
{
    /// <summary>1P vs 2P, both on local pads.</summary>
    PlayerVsPlayer,

    /// <summary>1P vs the CPU.</summary>
    PlayerVsCpu,

    /// <summary>The CPU on both sides.</summary>
    CpuVsCpu,
}

/// <summary>A side of the match: 1P is the left side, 2P the right.</summary>
public enum PlayerSide
{
    /// <summary>The left side.</summary>
    P1,

    /// <summary>The right side.</summary>
    P2,
}

/// <summary>The game's modes. <see cref="IBattle.GameMode"/> can be any of them; <see cref="IGameFlow"/> can only start
/// <see cref="Versus"/>, <see cref="TekkenBall"/> and <see cref="Practice"/>.</summary>
public enum GameMode
{
    /// <summary>Versus. Takes every <see cref="VersusType"/>.</summary>
    Versus,

    /// <summary>Tekken Ball. Takes <see cref="VersusType.PlayerVsPlayer"/> and <see cref="VersusType.PlayerVsCpu"/>.</summary>
    TekkenBall,

    /// <summary>Practice. <see cref="CharacterSelectOptions.Type"/> is ignored.</summary>
    Practice,

    /// <summary>Arcade Battle. Can't be started with <see cref="IGameFlow"/>.</summary>
    Arcade,

    /// <summary>The main story or a DLC story. Can't be started with <see cref="IGameFlow"/>.</summary>
    Story,

    /// <summary>Any mode Hemisphere doesn't tell apart yet, such as online matches, replays and Arcade Quest. Can't be started
    /// with <see cref="IGameFlow"/>; <see cref="IGameFlow.CurrentMode"/> has the game's own ID for it.</summary>
    Other,
}

/// <summary>How <see cref="IGameFlow.OpenCharacterSelect"/> leaves the main menu and which mode it starts.</summary>
public sealed class CharacterSelectOptions
{
    /// <summary>The mode to start; it opens its character select.</summary>
    public GameMode Mode { get; init; } = GameMode.Versus;

    /// <summary>
    /// Who plays each side. Together with <see cref="Mode"/> it picks the game mode the game switches to, and so what
    /// that mode sets up. In Versus, Player vs Player and CPU vs CPU go straight to character select and Player vs
    /// CPU shows side select first.
    /// </summary>
    public VersusType Type { get; init; } = VersusType.PlayerVsCpu;

    /// <summary>
    /// Whether the main menu shows the Assist Setting prompt before leaving (the game skips it once the player has
    /// dealt with it). Null (the default) does what the game's own menu item for this mode and type does: Versus
    /// Player vs Player and Player vs CPU show it, CPU vs CPU and Practice don't.
    /// </summary>
    /// <remarks>This is not the fade to black: that plays on every mode change, from the game's own menu items too.</remarks>
    public bool? ShowAssistSetting { get; init; }

    /// <summary>
    /// Skips side select in Versus Player vs CPU, the only mode and type that shows it: the mode opens character
    /// select first, as Player vs Player does, with the player on <see cref="PreferredSide"/>. Character select then
    /// offers "Return to the Main Menu" in place of "Return to side selection", and going back from it (also after a
    /// match) returns to the main menu. Ignored for every other mode and type.
    /// </summary>
    public bool DisableSideSelect { get; init; }

    /// <summary>The side the player takes when <see cref="DisableSideSelect"/> skips side select; the CPU takes the
    /// other. Ignored otherwise.</summary>
    public PlayerSide PreferredSide { get; init; } = PlayerSide.P1;
}

/// <summary>One player's fighter for <see cref="IGameFlow.CreateBattle"/>.</summary>
public sealed record BattleFighter
{
    /// <summary>The fighter, from <see cref="IGameData.Fighters"/>.</summary>
    public required Fighter Fighter { get; init; }

    /// <summary>The costume: below 50 a preset costume number (0 is the first), 50 a custom costume from
    /// <see cref="CustomizeSlot"/>.</summary>
    public int CostumeType { get; init; }

    /// <summary>The saved customize slot to load, or -1 (the default) for none.</summary>
    public int CustomizeSlot { get; init; } = -1;

    /// <summary>The CPU difficulty, 0 (lowest) to 4 (highest), in the order character select lists them. Null (the
    /// default) keeps the level of the last match, or 2 when there is none. Ignored when the CPU doesn't play this
    /// fighter.</summary>
    public int? CpuLevel { get; init; }

    /// <summary>The fighter's max health, from 1 to 1000; other values are clamped. Null (the default) is the game's
    /// normal 190. The game still adds the bonus some fighters have.</summary>
    public int? MaxHealth { get; init; }

    /// <summary>The health the fighter starts with, in percent of the max, from 1 to 100; other values are clamped. Null
    /// (the default) is full health.</summary>
    /// <remarks>The game applies it at the start of every round, not only the first. Starting low enough also starts the
    /// fighter in Rage, as the game turns that on by health.</remarks>
    public float? StartHealth { get; init; }
}

/// <summary>The match <see cref="IGameFlow.CreateBattle"/> sets up: both fighters, the sides and the stage.</summary>
public sealed class BattleOptions
{
    /// <summary>The mode the match runs in. Null (the default) keeps the running mode, or starts
    /// <see cref="GameMode.Versus"/> from the main menu.</summary>
    public GameMode? Mode { get; init; }

    /// <summary>Who plays each side; together with <see cref="Mode"/> it picks the game mode, which sets up who
    /// controls the players. Null (the default) keeps the running type when the mode stays the same, and is
    /// <see cref="VersusType.PlayerVsCpu"/> otherwise. Tekken Ball has no <see cref="VersusType.CpuVsCpu"/>; Practice
    /// ignores this.</summary>
    public VersusType? Type { get; init; }

    /// <summary>1P's fighter (the local user, the player character select's cursor belongs to).</summary>
    public required BattleFighter Player1 { get; init; }

    /// <summary>The opponent's fighter (2P or the CPU, depending on <see cref="Type"/>; the training dummy in
    /// Practice).</summary>
    public required BattleFighter Player2 { get; init; }

    /// <summary>The side 1P plays on; the opponent takes the other.</summary>
    public PlayerSide Player1Side { get; init; } = PlayerSide.P1;

    /// <summary>The stage, from <see cref="IGameData.Stages"/>. Null (the default) is Arena. Tekken Ball ignores it: the
    /// mode always uses its own stage.</summary>
    public Stage? Stage { get; init; }

    /// <summary>How many rounds a player has to win to take the match, from 1 to 5; other values are clamped. Null (the
    /// default) uses the round count from the player's own game options. Practice ignores this.</summary>
    public int? RoundCount { get; init; }

    /// <summary>Tekken Ball only: the ball's damage in percent; the game offers 50 and up in steps of 25. Null (the
    /// default) keeps the last setting, or 100 when there is none.</summary>
    public int? BallDamage { get; init; }
}

/// <summary>Screens of the game that <see cref="IGameFlow"/> reports. <see cref="Other"/> covers every screen
/// without a name here.</summary>
public enum GameScreen
{
    Other,
    Title,
    MainMenu,
    SideSelect,
    CharacterSelect,
    StageSelect,

    /// <summary>The loading screen between the selection screens and the battle.</summary>
    Loading,

    /// <summary>A battle, including the one of Practice.</summary>
    Battle,
}

/// <summary>The kind of online match the player is in, from <see cref="IGameFlow.OnlineMatch"/>.</summary>
public enum OnlineMatchType
{
    /// <summary>Not in an online match: offline, in the online lobby, or waiting for a match (Practice while
    /// matching counts as Practice).</summary>
    None,

    /// <summary>Ranked Match.</summary>
    Ranked,

    /// <summary>Quick Match.</summary>
    Quick,

    /// <summary>Player Match: in a player match room or one of its battles.</summary>
    Player,

    /// <summary>Group Match: a match found through group matching in the online lobby.</summary>
    Group,

    /// <summary>An online match of a kind Hemisphere doesn't tell apart yet.</summary>
    Other,
}

/// <summary>What <see cref="IGameFlow.OnlineStateChanged"/> reports: the online match and whether the player is
/// spectating.</summary>
/// <param name="Match">The online match the player is in.</param>
/// <param name="IsSpectating">The player is watching someone else's match.</param>
public readonly record struct OnlineState(OnlineMatchType Match, bool IsSpectating);

/// <summary>
/// The game's flow between screens: which mode and screen are running, and a call that opens character select for
/// Versus, Tekken Ball or Practice.
/// </summary>
/// <remarks>
/// Character select opens the way the main menu's own items open it (the select sound and short wait have already
/// happened when a menu entry's handler runs): the menu plays its exit, then the chosen mode runs its own screens
/// (in Versus Player vs CPU, side select comes first, then character select, stage select, the loading screen, the
/// battle and the after-battle menu). For now this only works while the main menu is shown. The request is applied
/// on the game's next screen update; the task completes with true once the menu was given the choice, or false when
/// it could not be (not on the main menu, a type the mode doesn't have, the menu already made a choice, a newer
/// request replaced it, or the game version is not supported). Methods can be called from any thread; tasks
/// complete on the game thread.
/// </remarks>
public interface IGameFlow : IHemisphereService
{
    /// <summary>Removes every handler this plugin added to this service's events. The events keep working, so handlers
    /// can be added again afterwards.</summary>
    void UnbindAll();

    /// <summary>The game mode running now, as the game's mode ID (0 before the first update).</summary>
    int CurrentMode { get; }

    /// <summary>The screen running now.</summary>
    GameScreen CurrentScreen { get; }

    /// <summary>Raised on the game thread when <see cref="CurrentScreen"/> changes.</summary>
    event Action<GameScreen>? ScreenChanged;

    /// <summary>
    /// The online match the player is in: <see cref="OnlineMatchType.None"/> offline and in the online lobby, the kind
    /// of match from when the game moves to it until the player is back in the lobby or the menus. Read from the
    /// game's own matching state, so it covers the match's loading screen, battles and rematches.
    /// </summary>
    OnlineMatchType OnlineMatch { get; }

    /// <summary>The player is watching someone else's online match (spectating), not playing in it.</summary>
    bool IsSpectating { get; }

    /// <summary>Raised on the game thread when <see cref="OnlineMatch"/> or <see cref="IsSpectating"/> changes.</summary>
    event Action<OnlineState>? OnlineStateChanged;

    /// <summary>
    /// Opens character select from the main menu: the menu plays its exit, the game switches to the mode
    /// <paramref name="options"/> picks, and that mode sets up the players and opens its first screen.
    /// </summary>
    /// <param name="options">The choices; null uses the defaults (Versus, Player vs CPU, the game's own Assist Setting prompt).</param>
    Task<bool> OpenCharacterSelect(CharacterSelectOptions? options = null);

    /// <summary>
    /// Sets up a match and starts it: fills both players' fighters, the sides and the stage into the player slots and
    /// the match settings (as character select and stage select do), then changes to the loading screen and fills
    /// the mode's rules, as the mode itself does after its selection screens. The loading screen loads both fighters and the stage, then
    /// the battle starts; afterwards the mode carries on as usual (after-battle menu, rematch).
    /// </summary>
    /// <remarks>
    /// Works on the main menu, and on character select or stage select in Versus, Tekken Ball and Practice; Practice
    /// can only be started from the main menu or from Practice itself. From the main menu, or when
    /// <see cref="BattleOptions.Mode"/> and <see cref="BattleOptions.Type"/> don't match what is running, the game first
    /// switches to that mode, which then starts on the loading screen instead of side select or character select. The request is applied on the
    /// game's next screen update; the task completes with true once the match was filled in and the loading screen
    /// opened, false otherwise (another screen or mode, a newer request replaced it, or the game version is not
    /// supported). The IDs are not checked against the game's lists.
    /// </remarks>
    Task<bool> CreateBattle(BattleOptions options);
}
