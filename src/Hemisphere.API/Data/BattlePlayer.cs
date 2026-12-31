using System.Numerics;
using Hemisphere.GameModes;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;

namespace Hemisphere.Data;

/// <summary>One of the two fighters in the running battle, from <see cref="IBattle.LocalPlayer"/>,
/// <see cref="IBattle.Players"/> or an event. The same fighter is always the same object, so you can compare them.</summary>
/// <remarks>Every property reads the game's memory when you use it, so the values are always current. The object stands for
/// a side of the battle and is safe to keep: once the battle is over, <see cref="IsValid"/> is false, the numbers are 0
/// (<see cref="CustomizeSlot"/> is -1) and the rest is null, until the next battle puts a fighter on that side. Use it on the game thread.</remarks>
public abstract class BattlePlayer
{
    internal BattlePlayer()
    {
    }

    /// <summary>Whether a battle is running with a fighter on this side.</summary>
    public bool IsValid => Address != 0;

    /// <summary>The player index: 0 for the left side (1P), 1 for the right side (2P). The position in
    /// <see cref="IBattle.Players"/>.</summary>
    public abstract int Index { get; }

    /// <summary><see cref="Index"/> as a side.</summary>
    public PlayerSide Side => Index == 0 ? PlayerSide.P1 : PlayerSide.P2;

    /// <summary>The fighter, as in <see cref="IGameData.Fighters"/>. Null when the battle is over, or when the fighter is not in
    /// that list.</summary>
    public abstract Fighter? Fighter { get; }

    /// <summary>The health left, from 0 to <see cref="MaxHealth"/>.</summary>
    public abstract float Health { get; }

    /// <summary>The health of a full bar, with the bonus some fighters have.</summary>
    public abstract float MaxHealth { get; }

    /// <summary>How many rounds the fighter has won in this match. A round that ends in a draw counts for both.</summary>
    public abstract int RoundsWon { get; }

    /// <summary>Where the fighter stands, on the floor: in centimetres with Z up, the same as the positions in
    /// <see cref="HitEvent"/> and in Unreal. A jump doesn't change Z.</summary>
    /// <remarks>It is 0, 0, 0 while the intros play, also in <see cref="IBattle.BattleStarted"/>. For the places the fighters start
    /// from, read it in <see cref="IBattle.RoundStarted"/>.</remarks>
    public abstract Vector3 Position { get; }

    /// <summary>Moves the fighter to another place on the floor, at the start of the next battle frame. The fighter keeps the
    /// height of the floor it is on, so Z is ignored, and the way it faces.</summary>
    /// <remarks>
    /// <para>Does nothing in online matches and while spectating, where it would make the two games differ. While the game is
    /// paused it waits until the battle goes on; a second call before that replaces the first.</para>
    /// <para>Hemisphere doesn't look at walls, so keep to places inside the stage: near where the fighters are.</para>
    /// </remarks>
    /// <example><code>// Half a metre closer to the opponent:
    /// var step = Vector3.Normalize(opponent.Position - player.Position) * 50;
    /// player.SetPosition(player.Position + step);</code></example>
    /// <param name="position">The place, in the same units as <see cref="Position"/>.</param>
    /// <returns>Whether the fighter will be moved. When not, the log says why.</returns>
    /// <exception cref="ArgumentException">X or Y is not a number, or infinite.</exception>
    public abstract bool SetPosition(Vector3 position);

    /// <summary>The costume, as in <see cref="BattleFighter.CostumeType"/>: below 50 a preset costume number, 50 a custom costume.
    /// Higher numbers are costumes that don't come from this player, such as an online opponent's.</summary>
    public abstract int CostumeType { get; }

    /// <summary>The saved customize slot the costume comes from, as in <see cref="BattleFighter.CustomizeSlot"/>. -1 when there is
    /// none.</summary>
    public abstract int CustomizeSlot { get; }

    /// <summary>Whether the fighter counts as male in the game's rules (Kuma and Leo included). Some fighters are neither male nor
    /// female, such as Jack-8 and Azazel.</summary>
    /// <remarks>This and the three below ask the check the game's own moves use, so they follow the game's rules and new fighters.
    /// For its other checks, such as stocks, use <c>Player.CheckRequirement</c> in PolarisStructs with <see cref="Address"/>.</remarks>
    public abstract bool IsMale { get; }

    /// <summary>Whether the fighter counts as female in the game's rules (Panda and Roger Jr. included).</summary>
    public abstract bool IsFemale { get; }

    /// <summary>Whether the fighter is a big character (Jack-8, Fahkumram, Jack-7, Seiryu).</summary>
    public abstract bool IsBig { get; }

    /// <summary>Whether the fighter is a bear (Kuma or Panda).</summary>
    public abstract bool IsBear { get; }

    /// <summary>The fighter on the other side, or null when there is none.</summary>
    public abstract BattlePlayer? Opponent { get; }

    /// <summary>Plain address. 0 when the battle is over.</summary>
    public abstract nint Address { get; }

    /// <summary>The side and the fighter's name, such as <c>P1 Jin</c>, for logging.</summary>
    public override string ToString() => Fighter is { } fighter ? $"{Side} {fighter.Name}" : Side.ToString();
}
