using Hemisphere.GameModes;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Data;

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

/// <summary>The game's modes. <see cref="IBattle.GameMode"/> can be any of them; <see cref="IGame"/> can only start
/// <see cref="Versus"/>, <see cref="TekkenBall"/> and <see cref="Practice"/>.</summary>
public enum GameMode
{
    /// <summary>Versus. Takes every <see cref="VersusType"/>.</summary>
    Versus,

    /// <summary>Tekken Ball. Takes <see cref="VersusType.PlayerVsPlayer"/> and <see cref="VersusType.PlayerVsCpu"/>.</summary>
    TekkenBall,

    /// <summary>Practice. <see cref="CharacterSelectOptions.Type"/> is ignored.</summary>
    Practice,

    /// <summary>Arcade Battle. Can't be started with <see cref="IGame"/>.</summary>
    Arcade,

    /// <summary>The main story or a DLC story. Can't be started with <see cref="IGame"/>.</summary>
    Story,

    /// <summary>Any mode Hemisphere doesn't tell apart yet, such as online matches, replays and Arcade Quest. Can't be started
    /// with <see cref="IGame"/>; <see cref="IGame.CurrentMode"/> has the game's own ID for it.</summary>
    Other,
}
