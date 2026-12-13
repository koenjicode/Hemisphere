using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>What the player can use: the fighters and stages that character select and stage select let them pick.</summary>
/// <remarks>
/// Read live from the game's own checks, so DLC the player doesn't own is left out. Early in startup the lists can be
/// empty or miss DLC, because the game has not finished checking yet. Call these on the game thread; the lists are
/// snapshots.
/// </remarks>
public interface IUnlocks : IHemisphereService
{
    /// <summary>The fighters the player can pick, in ID order. Empty when the game version is not supported.</summary>
    /// <exception cref="InvalidOperationException">Not called on the game thread.</exception>
    IReadOnlyList<Fighter> GetFighters();

    /// <summary>The stages the player can pick, in stage select's order. Empty when the game version is not supported.</summary>
    /// <exception cref="InvalidOperationException">Not called on the game thread.</exception>
    IReadOnlyList<Stage> GetStages();
}
