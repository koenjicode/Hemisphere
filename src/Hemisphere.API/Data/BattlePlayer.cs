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

    /// <summary>The fighter's gender, asked from the same game code the movesets use, so it follows new fighters.
    /// <see cref="FighterGender.None"/> when the battle is over.</summary>
    /// <remarks>This is the game's own rule, which can differ from the story: Panda and Roger Jr. are female, Kuma is male,
    /// and Jack-8 and Azazel are neither.</remarks>
    public abstract FighterGender Gender { get; }

    /// <summary>Whether the game counts the fighter as a big character, asked from the moveset rule for it. False when the
    /// battle is over.</summary>
    /// <remarks>In 3.03.05 that is Jack-8 and Fahkumram (and some story-only fighters); Kuma, Panda and Azazel are not.</remarks>
    public abstract bool IsBig { get; }

    /// <summary>Whether the fighter is a bear (Kuma or Panda), asked from the moveset rule for it. False when the battle is
    /// over.</summary>
    public abstract bool IsBear { get; }

    /// <summary>The fighter on the other side, or null when there is none.</summary>
    public abstract BattlePlayer? Opponent { get; }

    /// <summary>Plain address. 0 when the battle is over.</summary>
    public abstract nint Address { get; }

    /// <summary>The side and the fighter's name, such as <c>P1 Jin</c>, for logging.</summary>
    public override string ToString() => Fighter is { } fighter ? $"{Side} {fighter.Name}" : Side.ToString();
}
