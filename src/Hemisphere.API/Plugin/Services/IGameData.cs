using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>The game's fighters and stages, read from its own data while it runs. What a game update adds is in the lists
/// without an update of Hemisphere.</summary>
/// <example><code>
/// var jin = GameData.Fighters["ANT"];
/// var arena = GameData.Stages["Arena"];
/// var playable = GameData.Fighters.Where(fighter => fighter.IsUnlocked).ToList();
/// </code></example>
public interface IGameData : IHemisphereService
{
    /// <summary>Every fighter, by codename (Jin is <c>ANT</c>). Includes story-only fighters and DLC the player doesn't
    /// own; <see cref="Fighter.IsUnlocked"/> tells which ones the player can pick.</summary>
    GameDataList<Fighter> Fighters { get; }

    /// <summary>Every stage, by the game's key (<c>Arena</c>). Includes the story versions, whose keys contain
    /// <c>_Demo</c>; <see cref="Stage.IsUnlocked"/> tells which ones the player can pick.</summary>
    GameDataList<Stage> Stages { get; }
}
