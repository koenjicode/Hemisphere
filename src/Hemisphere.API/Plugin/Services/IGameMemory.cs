using Hemisphere.Hooking;

namespace Hemisphere.Plugin.Services;

/// <summary>Direct access to the game's code, for what the other services and PolarisStructs don't cover: hooks, addresses
/// Hemisphere knows by name, and pattern scanning. For experienced creators, because a mistake here can crash the game.</summary>
/// <remarks>Patterns are hex bytes separated by spaces, with <c>??</c> (or <c>?</c>) as a wildcard, for example
/// <c>"48 8D 0D ?? ?? ?? ?? E8"</c>.</remarks>
public interface IGameMemory : IHemisphereService
{
    /// <summary>Creates a hook on the function at <paramref name="address"/>. It starts disabled; call
    /// <see cref="IHook{TDelegate}.Enable"/>. It belongs to the plugin and is disabled when the plugin unloads.</summary>
    IHook<TDelegate> Hook<TDelegate>(nint address, TDelegate detour) where TDelegate : Delegate;

    /// <summary>The same for a named address, such as <see cref="GameAddress.EngineLoopTick"/>.</summary>
    /// <exception cref="KeyNotFoundException">The name is unknown or did not resolve on this game version.</exception>
    IHook<TDelegate> Hook<TDelegate>(string addressName, TDelegate detour) where TDelegate : Delegate;

    /// <summary>The names in <see cref="GameAddress"/> that resolved on this game version.</summary>
    /// <remarks>Hemisphere finds these addresses at start-up from signatures. When a game patch moves code, a Hemisphere update
    /// fixes the signature and every plugin using the name keeps working.</remarks>
    IReadOnlyCollection<string> AddressNames { get; }

    /// <summary>The address with this name, such as <see cref="GameAddress.EngineLoopTick"/>.</summary>
    /// <exception cref="KeyNotFoundException">The name is unknown or did not resolve on this game version.</exception>
    nint GetAddress(string name);

    /// <summary>Gets the address with this name; false when it is unknown or did not resolve on this game version.</summary>
    bool TryGetAddress(string name, out nint address);

    /// <summary>Base address of the game executable in memory.</summary>
    nint ModuleBase { get; }

    /// <summary>Size of the game executable's image in bytes.</summary>
    nint ModuleSize { get; }

    /// <summary>Returns the address of the first match in the game executable's code.</summary>
    /// <exception cref="KeyNotFoundException">There is no match.</exception>
    nint Scan(string pattern);

    /// <summary>Gets the address of the first match in the game executable's code; false when there is none.</summary>
    bool TryScan(string pattern, out nint address);

    /// <summary>Resolves a RIP-relative operand: reads the int32 at <paramref name="instruction"/> +
    /// <paramref name="operandOffset"/> and adds it to the address of the next instruction.</summary>
    /// <example><c>ResolveRelative(callSite, 1, 5)</c> gives the target of an <c>E8</c> call.</example>
    nint ResolveRelative(nint instruction, int operandOffset, int instructionLength);
}
