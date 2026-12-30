using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>The player: what they chose in the game's options, and their stats as the game shows them on their profile and in
/// Play Data.</summary>
/// <remarks>Read live from the game. More stats follow once their place in the game is known.</remarks>
/// <example><code>
/// if (Profile.Settings.Sound.Master == 0)
/// {
///     Log.Info($"Playing without sound, with {Profile.FightMoney} Fight Money.");
/// }
/// </code></example>
public interface IProfile : IHemisphereService
{
    /// <summary>What the player chose in the game's own options.</summary>
    IPlayerSettings Settings { get; }

    /// <summary>The Fight Money the player has now; 0 before the game has loaded their data.</summary>
    long FightMoney { get; }

    /// <summary>The player's play data with one fighter, as on Play Data's Character Data pages; null before the game has
    /// loaded it.</summary>
    FighterStats? GetFighterStats(Fighter fighter);

    /// <summary>The fighter with the player's highest rank, and that rank, as "Highest Ranked Character" shows them; null
    /// before the game has loaded the play data or when no fighter has a rank yet.</summary>
    /// <remarks>Worked out from each fighter's <see cref="FighterStats.HighestRank"/>. On a tie the fighter with the most
    /// ranked matches wins.</remarks>
    FighterStats? GetHighestRankedFighter();
}
