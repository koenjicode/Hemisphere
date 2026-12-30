using Hemisphere.Data;
using Hemisphere.Plugin.Services;

namespace Hemisphere.GameModes;

/// <summary>One player's fighter for <see cref="IGame.StartBattle"/>.</summary>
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

/// <summary>The match <see cref="IGame.StartBattle"/> sets up: both fighters, the sides and the stage.</summary>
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
