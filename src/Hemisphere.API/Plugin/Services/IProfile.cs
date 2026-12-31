using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>The player: their choices in the game's options, and their stats as their profile and Play Data show them. Read
/// live from the game.</summary>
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

    /// <summary>The fighter with the player's highest rank, as "Highest Ranked Character" shows it. Null before the game has
    /// loaded the play data or when no fighter has a rank yet.</summary>
    /// <remarks>On a tie the fighter with the most ranked matches wins.</remarks>
    FighterStats? GetHighestRankedFighter();
}
