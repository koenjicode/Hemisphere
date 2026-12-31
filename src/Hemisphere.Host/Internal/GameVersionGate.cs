using System.Reflection;

namespace Hemisphere.Host.Internal;

/// <summary>Decides whether Hemisphere may run on the loaded game build. Each Hemisphere release lists the builds it was
/// checked against (<c>SupportedGameBuilds</c> in Directory.Build.props), by the PE timestamp of the game exe. On any other
/// build Hemisphere stays disabled, even if every signature still matches: a signature proves the code is still there, not
/// that the data it reads is laid out the same.</summary>
internal static class GameVersionGate
{
    /// <summary>The PE timestamp of the game exe, which changes with every game build.</summary>
    public static unsafe uint ReadBuild(nint moduleBase)
    {
        var peHeader = moduleBase + *(int*)(moduleBase + 0x3C);
        return *(uint*)(peHeader + 8);
    }

    /// <summary>The builds this release supports, from the assembly metadata the build stamps in.</summary>
    public static IReadOnlyList<uint> SupportedBuilds { get; } = typeof(GameVersionGate).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Where(static a => a.Key == "SupportedGameBuilds")
        .SelectMany(static a => (a.Value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Select(static s => uint.TryParse(s, out var build) ? build : 0)
        .Where(static b => b != 0)
        .ToArray();

    public static bool IsSupported(uint build) => SupportedBuilds.Contains(build);
}
