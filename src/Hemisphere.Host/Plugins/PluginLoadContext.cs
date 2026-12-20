using System.Reflection;
using System.Runtime.Loader;
using Hemisphere.Plugin;

namespace Hemisphere.Host.Plugins;

/// <summary>
/// One collectible load context per plugin folder, so each plugin can ship its own versions of its dependencies and
/// can be unloaded and reloaded while the game runs.
/// Hemisphere.API and PolarisStructs always come from the host, so plugin and host agree on the interface types
/// and every plugin sees the signatures the host resolved at start-up.
/// </summary>
/// <remarks>
/// Managed assemblies are read into memory (as Dalamud does), so the plugin folder is never locked and a plugin can
/// be rebuilt while it is loaded. Native libraries can't be loaded from memory, so they are copied to
/// <paramref name="shadowDirectory"/> first and loaded from there.
/// </remarks>
internal sealed class PluginLoadContext(string pluginPath, string shadowDirectory)
    : AssemblyLoadContext(Path.GetFileNameWithoutExtension(pluginPath), isCollectible: true)
{
    // hostfxr loads Hemisphere.Host into its own isolated context, not the default one, so falling back to the
    // default context would not find the API. Hand out the host's loaded assemblies directly instead.
    // A plugin's own copy of PolarisStructs would have unresolved (null) addresses, so it must get the host's.
    private static readonly Dictionary<string, Assembly> SharedAssemblies =
        new[]
        {
            typeof(IHemispherePlugin).Assembly,
            typeof(PolarisStructs.PolarisStructsInit).Assembly,
            typeof(InteropGenerator.Runtime.Resolver).Assembly,
        }.ToDictionary(static a => a.GetName().Name!, StringComparer.OrdinalIgnoreCase);

    private readonly AssemblyDependencyResolver _resolver = new(pluginPath);

    /// <summary>Loads the plugin's own assembly from memory.</summary>
    public Assembly LoadMain() => LoadFromBytes(pluginPath);

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not null && SharedAssemblies.TryGetValue(assemblyName.Name, out var shared))
        {
            return shared;
        }

        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromBytes(path);
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (path is null)
        {
            return 0;
        }

        Directory.CreateDirectory(shadowDirectory);
        var copy = Path.Combine(shadowDirectory, Path.GetFileName(path));
        if (!File.Exists(copy))
        {
            File.Copy(path, copy);
        }

        return LoadUnmanagedDllFromPath(copy);
    }

    /// <summary>Reads the assembly (and its .pdb, for line numbers in stack traces) into memory and loads it from
    /// there. Retries briefly, because a build may still be writing the file when a reload starts.</summary>
    private Assembly LoadFromBytes(string path)
    {
        var bytes = ReadWithRetry(path);
        var pdbPath = Path.ChangeExtension(path, ".pdb");
        byte[]? pdb = null;
        if (File.Exists(pdbPath))
        {
            try
            {
                pdb = ReadWithRetry(pdbPath);
            }
            catch (IOException)
            {
                // Symbols are optional.
            }
        }

        using var assembly = new MemoryStream(bytes, writable: false);
        using var symbols = pdb is null ? null : new MemoryStream(pdb, writable: false);
        return LoadFromStream(assembly, symbols);
    }

    private static byte[] ReadWithRetry(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(100);
            }
        }
    }
}
