namespace Hemisphere.Plugin.Services;

/// <summary>Byte pattern scanning over the game executable's image.</summary>
/// <remarks>Patterns are hex bytes separated by spaces, with <c>??</c> (or <c>?</c>) as a wildcard, for example
/// <c>"48 8D 0D ?? ?? ?? ?? E8"</c>.</remarks>
public interface ISigScanner : IHemisphereService
{
    /// <summary>Base address of the game executable in memory.</summary>
    nint ModuleBase { get; }

    /// <summary>Size of the game executable's image in bytes.</summary>
    nint ModuleSize { get; }

    /// <summary>Returns the address of the first match, or throws <see cref="KeyNotFoundException"/>.</summary>
    nint Scan(string pattern);

    /// <summary>Returns the address of the first match, or <c>false</c>.</summary>
    bool TryScan(string pattern, out nint address);

    /// <summary>Resolves a RIP-relative operand: reads the int32 at <paramref name="instruction"/> +
    /// <paramref name="operandOffset"/> and adds it to the address of the next instruction.</summary>
    /// <example><c>ResolveRelative(callSite, 1, 5)</c> gives the target of an <c>E8</c> call.</example>
    nint ResolveRelative(nint instruction, int operandOffset, int instructionLength);
}
