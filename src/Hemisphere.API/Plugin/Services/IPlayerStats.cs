using Hemisphere.Data;
using Hemisphere.Helper;

namespace Hemisphere.Plugin.Services;

/// <summary>The player's own stats, as the game shows them on their profile and in Play Data.</summary>
/// <remarks>Read live from the game. More stats follow once their place in the game is known.</remarks>
public interface IPlayerStats : IHemisphereService
{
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

/// <summary>The player's play data with one fighter.</summary>
public sealed record FighterStats
{
    public required Fighter Fighter { get; init; }

    /// <summary>The fighter's online rank now.</summary>
    public required PlayerRank Rank { get; init; }

    /// <summary>The highest online rank the fighter reached.</summary>
    public required PlayerRank HighestRank { get; init; }

    /// <summary>The rank on the offline Character Data page.</summary>
    public required PlayerRank OfflineRank { get; init; }

    /// <summary>The highest rank on the offline Character Data page.</summary>
    public required PlayerRank HighestOfflineRank { get; init; }

    public required ModeStats RankedMatch { get; init; }
    public required ModeStats QuickMatch { get; init; }
    public required ModeStats PlayerMatch { get; init; }
    public required ModeStats GroupMatch { get; init; }
    public required ModeStats ArcadeBattle { get; init; }
    public required ModeStats ArcadeQuest { get; init; }
}

/// <summary>A fighter's results in one mode.</summary>
public sealed record ModeStats
{
    public int Battles { get; init; }
    public int Wins { get; init; }

    /// <summary><see cref="Wins"/> out of <see cref="Battles"/>, 0 to 1.</summary>
    public double WinRate { get; init; }

    /// <summary>The longest winning streak; null for offline modes, where the game doesn't keep one.</summary>
    public int? LongestWinStreak { get; init; }

    /// <summary>This fighter's share of all the player's battles in the mode, 0 to 1.</summary>
    public double UsageRate { get; init; }
}

/// <summary>A rank, such as Tekken God.</summary>
/// <param name="Id">The game's rank number, 0 for Beginner and up.</param>
/// <param name="Name">The rank's name in the game's language.</param>
public sealed record PlayerRank(int Id, HemisphereText Name)
{
    public override string ToString() => $"{Id}";
}
