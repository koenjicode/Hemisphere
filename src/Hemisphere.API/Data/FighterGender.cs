namespace Hemisphere.Data;

/// <summary>A fighter's gender as the game's movesets see it, from <see cref="BattlePlayer.Gender"/>.</summary>
public enum FighterGender
{
    /// <summary>Neither male nor female, such as Jack-8 or Azazel. Also the value when there is no fighter.</summary>
    None,
    Male,
    Female,
}
