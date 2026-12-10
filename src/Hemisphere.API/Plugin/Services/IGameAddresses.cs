namespace Hemisphere.Plugin.Services;

/// <summary>Named addresses Hemisphere resolves at start-up from signatures. When a game patch moves code, a
/// Hemisphere update fixes the signature here and every plugin using the name keeps working.</summary>
public interface IGameAddresses : IHemisphereService
{
    /// <summary>Names that resolved.</summary>
    IReadOnlyCollection<string> Names { get; }

    /// <summary>Returns the address, or throws <see cref="KeyNotFoundException"/> if the name is unknown or
    /// did not resolve on this game version.</summary>
    nint this[string name] { get; }

    bool TryGet(string name, out nint address);
}

/// <summary>Names of the addresses Hemisphere ships.</summary>
public static class GameAddress
{
    /// <summary><c>void FEngineLoop::Tick(FEngineLoop* this)</c>: one engine frame on the game thread.</summary>
    public const string EngineLoopTick = "FEngineLoop.Tick";

    /// <summary><c>void Battle_UpdateFrame(bool, float)</c>: one simulated battle frame.</summary>
    public const string BattleUpdateFrame = "Battle.UpdateFrame";
}
