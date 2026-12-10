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

        // Main menu (MainMenuHooks). Function prologues unless noted.
        // MainMenu_BuildMenuTree at +5EEB760: the hardcoded menu tree, refilled each time the main menu opens.
        new(GameAddress.MainMenuBuildMenuTree,
            "48 89 5C 24 10 48 89 74 24 18 48 89 7C 24 20 55 41 54 41 55 41 56 41 57 48 8D AC 24 10 DD FF FF",
            static (_, match) => match),

        // MainMenu_RunItemAction at +5EF2390: `*running = 1; impl = item->action._Impl (+0x60); ...`
        new(GameAddress.MainMenuRunItemAction,
            "40 53 48 83 EC 20 48 8B C1 41 C6 00 01 48 8B 4A 60",
            static (_, match) => match),

        // GameAlloc at +2CDC060: `size ? size : 1`, 16-byte aligned.
        new(GameAddress.GameAlloc,
            "48 85 C9 B8 01 00 00 00 BA 10 00 00 00 48 0F 45 C1",
            static (_, match) => match),

        // StdMap_InsertNode at +0D84880, through a call site (the function itself is shared by many maps).
        new(GameAddress.StdMapInsertNode,
            "E8 ?? ?? ?? ?? 48 BF 8E E3 38 8E E3 38 8E 03 48 83 C3 28",
            static (s, match) => s.ResolveRelative(match, 1, 5)),

        // StdVectorInt_EmplaceReallocate at +1815390.
        new(GameAddress.StdVectorIntEmplaceReallocate,
            "40 55 57 41 55 41 57 48 83 EC 28 4C 8B 09 48 8B EA 48 8B 41 08 49 2B E9 49 2B C1 48 C1 FD 02",
            static (_, match) => match),

        // Text_Lookup at +5BC1DF0: every text id lookup by string ends here (the only user of L"err({0}) @@@@"
        // besides its hash-only twin).
        new(GameAddress.TextLookup,
            "48 89 5C 24 08 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 30 FE FF FF 48 81 EC D0 02 00 00 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 85 C8 01 00 00 49 8B F1",
            static (_, match) => match),

        // FText_FromString at +2F4E3B0, through a call site.
        new(GameAddress.TextFromString,
            "E8 ?? ?? ?? ?? C7 85 A0 00 00 00 04 00 00 00 48 8B 08 48 89 8D B0 00 00 00 48 8B 48 08 48 89 8D B8 00 00 00 48 85 C9 74 04 F0 FF 41 08 8B 40 10 48 8D 15 ?? ?? ?? ?? 48 8D 4D 90",
            static (s, match) => s.ResolveRelative(match, 1, 5)),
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
