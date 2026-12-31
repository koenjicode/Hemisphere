using Hemisphere.Plugin.Services;

namespace Hemisphere.Data;

/// <summary>The kind of online match the player is in, from <see cref="IGame.OnlineMatch"/>.</summary>
public enum OnlineMatchType
{
    /// <summary>Not in an online match: offline, in the online lobby, or waiting for a match (Practice while
    /// matching counts as Practice).</summary>
    None,

    /// <summary>Ranked Match.</summary>
    Ranked,

    /// <summary>Quick Match.</summary>
    Quick,

    /// <summary>Player Match: in a player match room or one of its battles.</summary>
    Player,

    /// <summary>Group Match: against the players of a Group Match machine in the online lobby.</summary>
    Group,

    /// <summary>Tekken Ball against another player from the online lobby.</summary>
    TekkenBall,

    /// <summary>Practice together with another player. Practice on your own while waiting for a match is
    /// <see cref="None"/>.</summary>
    Practice,

    /// <summary>Ghost vs Ghost: the player's ghost against another player's.</summary>
    GhostVsGhost,

    /// <summary>An online match of another kind, such as an event match.</summary>
    Other,
}

/// <summary>What <see cref="IGame.OnlineStateChanged"/> reports.</summary>
/// <param name="Match">The online match the player is in.</param>
/// <param name="IsSpectating">The player is watching someone else's match.</param>
public readonly record struct OnlineState(OnlineMatchType Match, bool IsSpectating);
