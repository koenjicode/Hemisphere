namespace Hemisphere.Data;

/// <summary>Moveset requirement IDs for <see cref="BattlePlayer.CheckRequirement"/>. Only IDs checked against the game's code
/// are listed; any other ID can be passed as a number.</summary>
/// <remarks>"Opponent" checks look at the other fighter. The community moveset sheet lists the rest:
/// https://docs.google.com/spreadsheets/d/1DBkC-HfqD0KWQNeOTKjJWmPxdbEuCcGZxkPxQpsLkOY (tab Requirements, IDs in
/// decimal).</remarks>
public static class RequirementId
{
    /// <summary>The opponent's health is below half.</summary>
    public const int OpponentHealthBelowHalf = 139;

    /// <summary>The fighter's health is at least the value.</summary>
    public const int HealthAtLeast = 140;

    /// <summary>The fighter's health is below the value.</summary>
    public const int HealthBelow = 141;

    /// <summary>The opponent's health is at least the value.</summary>
    public const int OpponentHealthAtLeast = 142;

    /// <summary>The opponent's health is below the value. The sheet notes it does not work in Practice.</summary>
    public const int OpponentHealthBelow = 143;

    /// <summary>The opponent's health is at most the value.</summary>
    public const int OpponentHealthAtMost = 146;

    /// <summary>The fighter's health is at most the value.</summary>
    public const int HealthAtMost = 147;

    /// <summary>The fighter's stock level is at least the value (Eddy, Lidia, Heihachi and Clive use stocks).</summary>
    public const int StockLevelAtLeast = 490;

    /// <summary>Heihachi's Warrior Instinct is active: value 1, or not active: value 0.</summary>
    public const int WarriorInstinctActive = 498;

    /// <summary>The fighter is a bear (Kuma or Panda).</summary>
    public const int IsBear = 687;

    /// <summary>The fighter counts as male in the game's rules (Kuma and Leo included).</summary>
    public const int IsMale = 689;

    /// <summary>The fighter counts as female in the game's rules (Panda and Roger Jr. included). Some fighters are neither,
    /// such as Jack-8 and Azazel.</summary>
    public const int IsFemale = 690;

    /// <summary>The fighter is a big character (Jack-8, Fahkumram, Jack-7, Seiryu).</summary>
    public const int IsBig = 691;

    /// <summary><see cref="IsMale"/> for the opponent.</summary>
    public const int OpponentIsMale = 692;

    /// <summary><see cref="IsFemale"/> for the opponent.</summary>
    public const int OpponentIsFemale = 693;

    /// <summary><see cref="IsBig"/> for the opponent.</summary>
    public const int OpponentIsBig = 694;

    /// <summary><see cref="IsBear"/> for the opponent.</summary>
    public const int OpponentIsBear = 695;
}
