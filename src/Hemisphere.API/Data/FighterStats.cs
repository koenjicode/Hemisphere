using Hemisphere.Utility;

namespace Hemisphere.Data;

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
