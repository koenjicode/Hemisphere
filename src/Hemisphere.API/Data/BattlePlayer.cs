using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;

namespace Hemisphere.Data;

/// <summary>One of the two fighters in the running battle, from <see cref="IBattle.LocalPlayer"/>,
/// <see cref="IBattle.Players"/> or an event. The same fighter is always the same object, so you can compare them.</summary>
/// <remarks>Every property reads the game's memory when you use it, so the values are always current. The object stands for
/// a side of the battle and is safe to keep: once the battle is over, <see cref="IsValid"/> is false, the numbers are 0 and
/// the rest is null, until the next battle puts a fighter on that side. Use it on the game thread.</remarks>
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

    /// <summary>Asks the game's moveset requirement check about this fighter, against its opponent: the same code a move uses to
    /// decide whether it can come out, so it follows the game's rules and new fighters.</summary>
    /// <param name="requirementId">What to check, such as <see cref="RequirementId.IsBear"/>. Other IDs can be passed as numbers.</param>
    /// <param name="value">The requirement's parameter, such as the health for <see cref="RequirementId.HealthBelow"/>. 0 for
    /// checks that have none.</param>
    /// <returns>Whether the requirement holds. False when the battle is over.</returns>
    /// <remarks>Game thread only. Read only, so it can be used in any mode.</remarks>
    public abstract bool CheckRequirement(int requirementId, int value = 0);

    /// <summary>The fighter on the other side, or null when there is none.</summary>
    public abstract BattlePlayer? Opponent { get; }

    /// <summary>Plain address. 0 when the battle is over.</summary>
    public abstract nint Address { get; }

    /// <summary>The side and the fighter's name, such as <c>P1 Jin</c>, for logging.</summary>
    public override string ToString() => Fighter is { } fighter ? $"{Side} {fighter.Name}" : Side.ToString();
}
