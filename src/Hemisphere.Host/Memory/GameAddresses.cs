using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Memory;

/// <summary>
/// The single source of game offsets. Every address Hemisphere or a plugin needs by name is defined here as a
/// signature plus how to turn the match into the address. After a game patch, fix the signatures here.
/// </summary>
internal sealed class GameAddresses : IGameAddresses
{
    /// <summary>How to find one named address.</summary>
    /// <param name="Name">Name exposed to plugins (see <see cref="GameAddress"/>).</param>
    /// <param name="Pattern">Byte pattern; must match exactly once in the game image.</param>
    /// <param name="Resolve">Turns the match address into the final address.</param>
    private sealed record Definition(string Name, string Pattern, Func<SigScanner, nint, nint> Resolve);

    private static readonly Definition[] Definitions =
    [
        // GuardedMain's main loop: `do { GEngineLoop.Tick(); } while (!IsEngineExitRequested());`
        //   80 3D ?? ?? ?? ?? 00   cmp byte ptr [GIsRequestingExit], 0
        //   75 1C                  jnz exit
        //   0F 1F 80 00 00 00 00   nop
        //   48 8D 0D ?? ?? ?? ??   lea rcx, [GEngineLoop]        <- match + 0x10
        //   E8 ?? ?? ?? ??         call FEngineLoop::Tick        <- match + 0x17
        // Found at +A6E6A0 (game build with PE timestamp 1794591136); Tick itself at +A62800.
        new(GameAddress.EngineLoopTick,
            "80 3D ?? ?? ?? ?? 00 75 1C 0F 1F 80 00 00 00 00 48 8D 0D",
            static (s, match) => s.ResolveRelative(match + 0x17, 1, 5)),

        // Prologue of Battle_UpdateFrame(bool, float) at +185B220, called only from BattleScene_Step.
        new(GameAddress.BattleUpdateFrame,
            "40 55 53 41 56 48 8B EC 48 83 EC 50 0F 29 74 24 30 0F B6 D9 0F 28 F1 E8",
            static (_, match) => match),
    ];

    private readonly Dictionary<string, nint> _resolved = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Names => _resolved.Keys;

    public nint this[string name] =>
        TryGet(name, out var address)
            ? address
            : throw new KeyNotFoundException($"Game address '{name}' is unknown or did not resolve on this game version.");

    public bool TryGet(string name, out nint address) => _resolved.TryGetValue(name, out address);

    /// <summary>Resolves every definition; logs and skips the ones that fail.</summary>
    public void ResolveAll(SigScanner scanner, Action<string> logInfo, Action<string> logWarning)
    {
        foreach (var definition in Definitions)
        {
            if (!scanner.TryScan(definition.Pattern, out var match))
            {
                logWarning($"Signature for {definition.Name} not found; features that need it are disabled.");
                continue;
            }

            var address = definition.Resolve(scanner, match);
            if (!scanner.Contains(address))
            {
                logWarning($"Signature for {definition.Name} resolved outside the game image (0x{address:X}); ignoring it.");
                continue;
            }

            _resolved[definition.Name] = address;
            logInfo($"{definition.Name} = +{address - scanner.ModuleBase:X}");
        }
    }
}
