namespace Hemisphere.Plugin.Services;

/// <summary>The player's own stats, as the game shows them on their profile.</summary>
/// <remarks>Read live from the game. More stats follow once their place in the game is known.</remarks>
public interface IPlayerStats : IHemisphereService
{
    /// <summary>The Fight Money the player has now; 0 before the game has loaded their data.</summary>
    long FightMoney { get; }
}
