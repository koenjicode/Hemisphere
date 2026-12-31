using System.Numerics;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Data;

// Arguments of the IBattle events that carry more than one value. Positions and directions are in Unreal's world:
// centimetres, with Z up.

/// <summary>Arguments of <see cref="IBattle.BattleEnded"/>.</summary>
/// <param name="Winner">The fighter who won the match. Null when it was a draw or was left before the end.</param>
/// <param name="IsFinished">The match was fought to the end. False when it was left before that: through the pause menu, by a
/// lost connection, or by leaving Practice, which has no end.</param>
public readonly record struct BattleEndedEvent(BattlePlayer? Winner, bool IsFinished);

/// <summary>Arguments of <see cref="IBattle.HitLanded"/>.</summary>
/// <param name="Attacker">The fighter whose attack hit.</param>
/// <param name="Defender">The fighter who was hit.</param>
/// <param name="Damage">The damage, as the game reports it.</param>
/// <param name="Position">Where it hit, in centimetres, Z up.</param>
/// <param name="Direction">Direction of the hit, in the same axes.</param>
public readonly record struct HitEvent(
    BattlePlayer Attacker, BattlePlayer Defender, int Damage, Vector3 Position, Vector3 Direction);

/// <summary>Arguments of <see cref="IBattle.HitGuarded"/>. The fighter who blocked is the attacker's
/// <see cref="BattlePlayer.Opponent"/>.</summary>
/// <param name="Attacker">The fighter whose attack was blocked.</param>
/// <param name="Damage">The damage, as the game reports it.</param>
/// <param name="Position">Where the attack was blocked, in centimetres, Z up.</param>
/// <param name="Direction">Direction of the attack, in the same axes.</param>
public readonly record struct GuardEvent(BattlePlayer Attacker, int Damage, Vector3 Position, Vector3 Direction);

/// <summary>Arguments of <see cref="IBattle.WallHit"/>.</summary>
/// <param name="Player">The fighter the game gives the event.</param>
/// <param name="Damage">The damage, as the game reports it.</param>
/// <param name="Position">Where the wall was hit, in centimetres, Z up.</param>
/// <param name="Direction">Direction of the hit, in the same axes.</param>
public readonly record struct WallHitEvent(BattlePlayer Player, int Damage, Vector3 Position, Vector3 Direction);

/// <summary>Arguments of <see cref="IBattle.WallBroken"/>.</summary>
/// <param name="Player">The fighter the game gives the event.</param>
/// <param name="WallAttribute">The game's number for the kind of wall. The values are not mapped yet.</param>
/// <param name="Position">Where the wall broke, in centimetres, Z up.</param>
/// <param name="Direction">Direction of the break, in the same axes.</param>
public readonly record struct WallBreakEvent(BattlePlayer Player, int WallAttribute, Vector3 Position, Vector3 Direction);

/// <summary>Arguments of <see cref="IBattle.RageChanged"/>.</summary>
/// <param name="Player">The fighter.</param>
/// <param name="IsRage">The fighter is in Rage now.</param>
/// <param name="IsHeat">The fighter is in Heat.</param>
/// <param name="IsResume">The game's <c>isResume</c>. Meaning not checked yet.</param>
public readonly record struct RageChangedEvent(BattlePlayer Player, bool IsRage, bool IsHeat, bool IsResume);

/// <summary>The game's kinds of Heat start (<c>EZoneType</c>). What tells them apart is not checked yet.</summary>
public enum HeatType
{
    Normal = 0,
    Free = 1,
}

/// <summary>Arguments of <see cref="IBattle.HeatStarted"/>.</summary>
/// <param name="Player">The fighter.</param>
/// <param name="Type">How the game classes this Heat.</param>
/// <param name="Position">The game's <c>hit_pos</c>, in centimetres, Z up.</param>
public readonly record struct HeatStartedEvent(BattlePlayer Player, HeatType Type, Vector3 Position);

/// <summary>Arguments of <see cref="IBattle.HeatEnded"/>.</summary>
/// <param name="Player">The fighter.</param>
/// <param name="IsHeat">The game's <c>is_doing_zone</c>. Meaning not checked yet.</param>
/// <param name="IsRage">The fighter is in Rage.</param>
public readonly record struct HeatEndedEvent(BattlePlayer Player, bool IsHeat, bool IsRage);
