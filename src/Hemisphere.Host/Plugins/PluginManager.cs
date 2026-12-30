using System.Reflection;
using Hemisphere.Host.Framework;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Plugins;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Plugins;

/// <summary>
/// Finds plugins in <c>Hemisphere/plugins/&lt;Name&gt;/&lt;Name&gt;.dll</c>, loads each into its own collectible
/// <see cref="PluginLoadContext"/>, and creates and initialises its <see cref="IHemispherePlugin"/> classes, each
/// with its own <see cref="PluginServiceScope"/>. A plugin folder can be unloaded and reloaded while the game runs
/// (hot reload, see <see cref="StartWatching"/>); all loading and unloading happens on the game thread.
/// </summary>
internal sealed class PluginManager(
    string pluginsDirectory,
    string shadowDirectory,
    DisabledPlugins disabled,
    ScopedServiceRegistry services,
    GameStates states,
    Framework.Framework framework,
    Func<bool> holdChanges,
    Internal.HotReloadAlert alert)
{
    /// <summary>How long after the last file change a hot reload starts, so a build has finished writing.</summary>
    private const int ReloadDebounceMs = 500;

    /// <summary>After an unload, how many times (every <see cref="UnloadCheckIntervalTicks"/>) Hemisphere collects
    /// garbage and checks whether the plugin's context has left memory before reporting a leak.</summary>
    private const int UnloadChecks = 10;

    private const int UnloadCheckIntervalTicks = 30;

    private readonly List<LoadedPlugin> _plugins = [];

    /// <summary>Folders with a change waiting for the next game-thread pass (see <see cref="QueueChange"/>).</summary>
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _pendingGate = new();
    private readonly Dictionary<string, int> _debounce = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime, long, DateTime, long)> _loadedStamps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Why enabled plugins are not running, for the plugin list.</summary>
    private readonly Dictionary<string, PluginProblem> _problems = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;
    private bool _holdLogged;
    private int _generation;

    public IReadOnlyList<LoadedPlugin> Plugins => _plugins;

    public void LoadAll()
    {
        // Waiting plugins start from here, on the game thread, on the frame their states are reached.
        states.Changed += StartWaiting;
        Directory.CreateDirectory(pluginsDirectory);
        ClearShadowCopies();
        foreach (var folder in Directory.EnumerateDirectories(pluginsDirectory).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(folder);
            if (disabled.Contains(name))
            {
                Logger.Info($"plugins/{name} is disabled.");
                continue;
            }

            Load(name);
        }

        var waiting = _plugins.Count(static p => p.State == PluginState.Waiting);
        Logger.Info($"{_plugins.Count} plugin(s) loaded" + (waiting > 0 ? $", {waiting} waiting for a game state." : "."));
    }

    public void UnloadAll()
    {
        StopWatching();
        states.Changed -= StartWaiting;
        foreach (var name in _plugins.Select(static p => p.Folder).Distinct(StringComparer.OrdinalIgnoreCase).Reverse().ToArray())
        {
            Unload(name, checkMemory: false);
        }
    }

    /// <summary>
    /// Watches <c>plugins/</c> and reloads a plugin folder 500 ms after its DLLs stop changing: a changed DLL reloads
    /// the plugin, a new folder loads it, and a deleted DLL or folder unloads it. Changes wait while
    /// <c>holdChanges</c> is true (during an online match).
    /// </summary>
    public void StartWatching()
    {
        if (_watcher is not null)
        {
            return;
        }

        Directory.CreateDirectory(pluginsDirectory);
        _watcher = new FileSystemWatcher(pluginsDirectory)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
        };
        _watcher.Changed += OnFileEvent;
        _watcher.Created += OnFileEvent;
        _watcher.Deleted += OnFileEvent;
        _watcher.Renamed += (_, e) =>
        {
            OnFileEvent(null, new FileSystemEventArgs(WatcherChangeTypes.Deleted, pluginsDirectory, e.OldName));
            OnFileEvent(null, e);
        };
        _watcher.Error += (_, e) => Logger.Error("The plugin folder watcher failed; hot reload stops until restart.", e.GetException());
        _watcher.EnableRaisingEvents = true;
        Logger.Info("Hot reload is on: plugins reload when their DLLs change.");
    }

    /// <summary>Stops <see cref="StartWatching"/>; changes already queued still run.</summary>
    public void StopWatching()
    {
        if (_watcher is not null)
        {
            Logger.Info("Hot reload is off.");
        }

        _watcher?.Dispose();
        _watcher = null;
    }

    /// <summary>Every plugin folder with a plugin DLL in it, by name, also the disabled ones. Reads the disk.</summary>
    public IReadOnlyList<InstalledPlugin> GetInstalled()
    {
        if (!Directory.Exists(pluginsDirectory))
        {
            return [];
        }

        var installed = new List<InstalledPlugin>();
        foreach (var folder in Directory.EnumerateDirectories(pluginsDirectory))
        {
            var name = Path.GetFileName(folder);
            if (!File.Exists(AssemblyPath(name)))
            {
                continue;
            }

            var manifest = PluginManifest.Read(ManifestPath(name));
            var icon = Path.Combine(folder, "icon.png");
            installed.Add(new InstalledPlugin(name, FirstText(manifest.Name, RunningName(name), name), manifest,
                File.Exists(icon) ? icon : null));
        }

        return [.. installed.OrderBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public PluginStatus GetStatus(string name)
    {
        var loaded = InFolder(name).ToArray();
        var isEnabled = !disabled.Contains(name);
        if (isEnabled != loaded.Length > 0)
        {
            lock (_pendingGate)
            {
                if (_pending.Contains(name))
                {
                    return PluginStatus.Pending;
                }
            }

            return isEnabled ? PluginStatus.Failed : PluginStatus.Disabled;
        }

        return !isEnabled ? PluginStatus.Disabled
            : loaded.Any(static p => p.State == PluginState.Running) ? PluginStatus.Enabled
            : PluginStatus.Waiting;
    }

    public bool IsEnabled(string name) => !disabled.Contains(name);

    /// <summary>Why an enabled plugin is not running, or null.</summary>
    public PluginProblem? GetProblem(string name) => _problems.GetValueOrDefault(name);

    /// <summary>Turns a plugin on or off, for the next starts too. It loads or unloads at once, or once
    /// <c>holdChanges</c> is false.</summary>
    public void SetEnabled(string name, bool isEnabled)
    {
        Logger.Info($"plugins/{name} was {(isEnabled ? "enabled" : "disabled")} by the player.");
        disabled.Set(name, !isEnabled);
        QueueChange(name);
    }

    /// <summary>What the plugin opens for its settings (<see cref="IHemispherePluginInterface.OpenSettings"/>), or null. Don't
    /// keep it: it is the plugin's code, which would stay in memory.</summary>
    public Func<Task>? GetSettings(string name) => InFolder(name)
        .Where(static p => p.State == PluginState.Running)
        .Select(static p => ((IHemispherePluginInterface)p.Scope.Get(typeof(IHemispherePluginInterface), "Hemisphere")).OpenSettings)
        .FirstOrDefault(static open => open is not null);

    private IEnumerable<LoadedPlugin> InFolder(string name) =>
        _plugins.Where(p => string.Equals(p.Folder, name, StringComparison.OrdinalIgnoreCase));

    private string? RunningName(string name)
    {
        try
        {
            return InFolder(name).FirstOrDefault(static p => p.State == PluginState.Running)?.Instance.Name;
        }
        catch (Exception ex)
        {
            Logger.Error($"plugins/{name}: its Name threw.", ex);
            return null;
        }
    }

    private static string FirstText(params string?[] texts) => texts.First(static t => !string.IsNullOrWhiteSpace(t))!.Trim();

    /// <summary>Loads, reloads or unloads <paramref name="name"/> so it matches what is on disk and turned on. Runs on the next
    /// game-thread pass, or once <c>holdChanges</c> is false.</summary>
    public void QueueChange(string name)
    {
        lock (_pendingGate)
        {
            if (!_pending.Add(name) || _pending.Count > 1)
            {
                return;
            }
        }

        _ = framework.RunOnGameThread(ApplyPending);
    }

    private void OnFileEvent(object? sender, FileSystemEventArgs e)
    {
        // plugins/<Name>/...: only the plugin's assemblies and deps file matter (keys.json is written by the
        // plugin itself and must not reload it).
        var relative = e.Name;
        if (string.IsNullOrEmpty(relative))
        {
            return;
        }

        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = parts[0];
        var isFolder = parts.Length == 1;
        var file = parts[^1];
        if (isFolder)
        {
            // A folder's own Changed event fires whenever a file inside it is written, such as the plugin saving its
            // keys.json; only a folder appearing or going away matters.
            if (e.ChangeType is not (WatcherChangeTypes.Created or WatcherChangeTypes.Deleted or WatcherChangeTypes.Renamed))
            {
                return;
            }
        }
        else if (!file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                 !file.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        int ticket;
        lock (_debounce)
        {
            ticket = _debounce[name] = _debounce.GetValueOrDefault(name) + 1;
        }

        _ = Task.Delay(ReloadDebounceMs).ContinueWith(_ =>
        {
            lock (_debounce)
            {
                if (_debounce[name] != ticket)
                {
                    return; // changed again; the later event reloads it
                }

                _debounce.Remove(name);
            }

            QueueChange(name);
        }, TaskScheduler.Default);
    }

    private void ApplyPending()
    {
        if (holdChanges())
        {
            if (!_holdLogged)
            {
                _holdLogged = true;
                Logger.Info("Plugin changes wait until the online match ends.");
            }

            _ = framework.DelayTicks(60, CancellationToken.None).ContinueWith(
                _ => framework.RunOnGameThread(ApplyPending), TaskScheduler.Default);
            return;
        }

        _holdLogged = false;
        string[] names;
        lock (_pendingGate)
        {
            names = [.. _pending];
            _pending.Clear();
        }

        foreach (var name in names.Order(StringComparer.OrdinalIgnoreCase))
        {
            var loaded = _plugins.Any(p => string.Equals(p.Folder, name, StringComparison.OrdinalIgnoreCase));
            var onDisk = File.Exists(AssemblyPath(name));
            var isWanted = onDisk && !disabled.Contains(name);
            if (!loaded && !isWanted)
            {
                continue;
            }

            if (loaded && isWanted && _loadedStamps.TryGetValue(name, out var stamp) && stamp == Stamp(name))
            {
                continue; // nothing that matters changed (the event was for another file of the folder)
            }
            alert.BeginChange(name);
            if (loaded)
            {
                Unload(name, checkMemory: true);
            }

            if (isWanted)
            {
                Logger.Info(loaded ? $"Reloading plugins/{name}." : $"Loading plugins/{name}.");
                Load(name);
            }

            var running = _plugins.Any(p => string.Equals(p.Folder, name, StringComparison.OrdinalIgnoreCase));
            alert.EndChange(!onDisk ? "unloaded" : !isWanted ? "disabled" : running ? "reloaded" : "failed to reload");
        }
    }

    private string ManifestPath(string name) => Path.Combine(pluginsDirectory, name, name + ".json");

    private string AssemblyPath(string name) => Path.Combine(pluginsDirectory, name, name + ".dll");

    /// <summary>The plugin DLL's write time and size, and the same for its deps file: a reload only happens when
    /// one of them differs from what was loaded.</summary>
    private (DateTime, long, DateTime, long) Stamp(string name)
    {
        var dll = new FileInfo(AssemblyPath(name));
        var deps = new FileInfo(Path.Combine(pluginsDirectory, name, name + ".deps.json"));
        return (dll.Exists ? dll.LastWriteTimeUtc : default, dll.Exists ? dll.Length : -1,
                deps.Exists ? deps.LastWriteTimeUtc : default, deps.Exists ? deps.Length : -1);
    }

    /// <summary>
    /// Unloads every plugin class of the folder (each plugin's Dispose, then its services newest first), then its
    /// load context. With <paramref name="checkMemory"/>, checks over the next frames that the context really left
    /// memory and logs a leak report when it did not.
    /// </summary>
    public void Unload(string name, bool checkMemory)
    {
        var plugins = _plugins.Where(p => string.Equals(p.Folder, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (plugins.Length == 0)
        {
            return;
        }

        var context = plugins[0].LoadContext;
        for (var i = plugins.Length - 1; i >= 0; i--)
        {
            plugins[i].Unload();
            _plugins.Remove(plugins[i]);
        }

        var weak = ReleaseContext(context);
        if (checkMemory)
        {
            _ = CheckUnloadedAsync(name, weak);
        }
    }

    /// <summary>Starts unloading <paramref name="context"/>. Returns a weak reference to watch it leave memory.</summary>
    private static WeakReference ReleaseContext(PluginLoadContext context)
    {
        var weak = new WeakReference(context, trackResurrection: true);
        context.Unload();
        return weak;
    }

    private async Task CheckUnloadedAsync(string name, WeakReference context)
    {
        for (var check = 0; check < UnloadChecks; check++)
        {
            await framework.DelayTicks(UnloadCheckIntervalTicks, CancellationToken.None);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (!context.IsAlive)
            {
                Logger.Info($"plugins/{name} left memory.");
                return;
            }
        }

        Logger.Warning(
            $"plugins/{name} is still in memory after unloading, so something still references its code. " +
            "Usual causes: a thread, timer or task the plugin started and did not stop in Dispose; a handler it " +
            "added to a static event outside Hemisphere's services; a native callback; or an object cached by a " +
            "library. Each reload of a leaking plugin keeps another copy in memory until restart. To find the " +
            "reference, take a dump of the game (dotnet-gcdump collect -p <pid>, or a full dump in WinDbg with SOS " +
            "and !dumpheap -type " + name + " then !gcroot).");
    }

    private void ClearShadowCopies()
    {
        try
        {
            if (Directory.Exists(shadowDirectory))
            {
                Directory.Delete(shadowDirectory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warning($"Could not clear {shadowDirectory}: {ex.Message}");
        }
    }

    private void Load(string name)
    {
        var folder = Path.Combine(pluginsDirectory, name);
        var assemblyPath = AssemblyPath(name);
        if (!File.Exists(assemblyPath))
        {
            Logger.Warning($"Skipping plugins/{name}: expected {name}.dll inside it.");
            return;
        }

        _loadedStamps[name] = Stamp(name);
        var manifest = PluginManifest.Read(ManifestPath(name));
        if (manifest.Incompatibility is { } incompatibility)
        {
            _problems[name] = incompatibility;
            Logger.Error($"Skipping plugins/{name}: {incompatibility.Reason}");
            return;
        }

        _problems[name] = PluginProblem.Failed; // until it is through
        PluginLoadContext loadContext;
        Assembly assembly;
        try
        {
            var shadow = Path.Combine(shadowDirectory, name, (++_generation).ToString());
            loadContext = new PluginLoadContext(assemblyPath, shadow);
            assembly = loadContext.LoadMain();
        }
        catch (Exception ex)
        {
            _problems[name] = PluginProblem.From(ex);
            Logger.Error($"Could not load plugins/{name}/{name}.dll.", ex);
            return;
        }

        Type[] types;
        try
        {
            types = assembly.GetExportedTypes()
                .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IHemispherePlugin).IsAssignableFrom(t))
                .ToArray();
        }
        catch (Exception ex)
        {
            // Usually a plugin built against a different Hemisphere.API.
            _problems[name] = PluginProblem.From(ex);
            Logger.Error($"Could not read types of {name}.dll. Was it built against this Hemisphere version?", ex);
            ReleaseContext(loadContext);
            return;
        }

        if (types.Length == 0)
        {
            Logger.Warning($"{name}.dll has no public class made from HemispherePlugin or implementing IHemispherePlugin.");
            ReleaseContext(loadContext);
            return;
        }

        var keys = new PluginKeyStore(Path.Combine(folder, "keys.json"));
        foreach (var type in types)
        {
            PluginServiceScope scope;
            try
            {
                scope = services.CreateScope(new PluginIdentity(name, FirstText(manifest.Name, name), type.Name, folder, keys));
            }
            catch (Exception ex)
            {
                Logger.Error($"Could not create the services of {type.FullName}; it is disabled.", ex);
                continue;
            }

            IHemispherePlugin? instance = null;
            try
            {
                var required = type.GetCustomAttributes<LoadWhenAttribute>(inherit: true)
                    .Select(static a => a.State)
                    .Distinct()
                    .ToArray();
                foreach (var state in required.Where(static s => !Enum.IsDefined(s)))
                {
                    throw new InvalidOperationException($"[LoadWhen] names {state}, which is not a game state.");
                }

                var screenMethods = ScreenMethod.Find(type);
                instance = (IHemispherePlugin)scope.CreateInstance(type);
                var plugin = new LoadedPlugin(instance, scope, loadContext, type, name, required, screenMethods);
                _plugins.Add(plugin);
                if (plugin.IsReady(states))
                {
                    Start(plugin);
                }
                else
                {
                    plugin.State = PluginState.Waiting;
                    Logger.Info($"Plugin {type.FullName} from plugins/{name} is waiting for " +
                                $"{string.Join(" and ", required.Where(s => !states.HasReached(s)))} before it initialises.");
                }
            }
            catch (Exception ex)
            {
                // Constructors are called through reflection; report the plugin's own exception.
                var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                _problems[name] = PluginProblem.From(cause);
                Logger.Error($"Plugin {type.FullName} failed to load; it is disabled.", cause);
                SafeDispose(instance, scope);
            }
        }

        ReleaseIfUnused(loadContext);
        if (InFolder(name).Any())
        {
            _problems.Remove(name);
        }
    }

    /// <summary>Unloads a context none of whose plugins loaded or initialised.</summary>
    private void ReleaseIfUnused(PluginLoadContext context)
    {
        if (!_plugins.Any(p => p.LoadContext == context))
        {
            ReleaseContext(context);
        }
    }

    /// <summary>Starts every waiting plugin whose states now hold, in load order.</summary>
    private void StartWaiting()
    {
        foreach (var plugin in _plugins.ToArray())
        {
            if (plugin.State == PluginState.Waiting && plugin.IsReady(states))
            {
                Start(plugin);
            }
        }
    }

    /// <summary>Initialises the plugin and connects its screen methods. On failure it is disposed and dropped.</summary>
    private void Start(LoadedPlugin plugin)
    {
        try
        {
            var pluginInterface = (IHemispherePluginInterface)plugin.Scope.Get(typeof(IHemispherePluginInterface), "Hemisphere");
            plugin.Instance.Initialize(pluginInterface);
            plugin.ConnectScreenMethods();
            plugin.State = PluginState.Running;
            Logger.Info($"Loaded plugin '{plugin.Instance.Name}' ({plugin.Type.FullName}) from plugins/{plugin.Folder}" +
                        (plugin.Required.Length > 0 ? $" once {string.Join(" and ", plugin.Required)}." : "."));
        }
        catch (Exception ex)
        {
            var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            Logger.Error($"Plugin {plugin.Type.FullName} failed to initialise; it is disabled.", cause);
            plugin.State = PluginState.Failed;
            _plugins.Remove(plugin);
            _problems[plugin.Folder] = PluginProblem.From(cause);
            SafeDispose(plugin.Instance, plugin.Scope);
            ReleaseIfUnused(plugin.LoadContext);
        }
    }

    private static void SafeDispose(IHemispherePlugin? instance, PluginServiceScope scope)
    {
        try
        {
            instance?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Error("Plugin Dispose threw.", ex);
        }

        scope.Dispose();
    }

    internal sealed class LoadedPlugin(
        IHemispherePlugin instance,
        PluginServiceScope scope,
        PluginLoadContext loadContext,
        Type type,
        string folder,
        GameState[] required,
        IReadOnlyList<ScreenMethod> screenMethods)
    {
        public IHemispherePlugin Instance { get; } = instance;

        public PluginServiceScope Scope { get; } = scope;

        public PluginLoadContext LoadContext { get; } = loadContext;

        public Type Type { get; } = type;

        public string Folder { get; } = folder;

        /// <summary>The states from the plugin's <see cref="LoadWhenAttribute"/>s.</summary>
        public GameState[] Required { get; } = required;

        /// <summary>Logged where it changes: waiting, loaded (running), failed and unloaded.</summary>
        public PluginState State { get; set; } = PluginState.Loading;

        public bool IsReady(GameStates states) => Required.All(states.HasReached);

        /// <summary>Calls the plugin's <see cref="ScreenOpenedAttribute"/> and <see cref="ScreenClosedAttribute"/>
        /// methods from its own <see cref="IGame.ScreenChanged"/>, so they are removed with the plugin.</summary>
        public void ConnectScreenMethods()
        {
            if (screenMethods.Count == 0)
            {
                return;
            }

            var flow = (IGame)Scope.Get(typeof(IGame), "screen methods");
            var log = (IPluginLog)Scope.Get(typeof(IPluginLog), "screen methods");
            var last = flow.CurrentScreen;
            flow.ScreenChanged += screen =>
            {
                var previous = last;
                last = screen;
                if (previous == screen)
                {
                    return;
                }

                foreach (var method in screenMethods)
                {
                    if (!method.Opened && method.Screen == previous)
                    {
                        method.Invoke(Instance, previous, log);
                    }
                }

                foreach (var method in screenMethods)
                {
                    if (method.Opened && method.Screen == screen)
                    {
                        method.Invoke(Instance, screen, log);
                    }
                }
            };

            foreach (var method in screenMethods)
            {
                if (method.Opened && method.Screen == last)
                {
                    method.Invoke(Instance, last, log);
                }
            }
        }

        public void Unload()
        {
            var name = State == PluginState.Running ? Instance.Name : Type.FullName;

            // Counted before the plugin's own Dispose (which may already remove some of it) and again after the
            // services are disposed, where every count should be zero.
            var services = Scope.OwnedServices;
            var had = OwnedReport.Of(services);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            SafeDispose(Instance, Scope);
            State = PluginState.Unloaded;
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
            var left = OwnedReport.Of(services);
            Logger.Info($"Unloaded plugin '{name}' ({elapsed.TotalMilliseconds:F0} ms), removed {had}.");
            if (left.Total > 0)
            {
                Logger.Warning($"Plugin '{name}' still has {left} registered after unloading; Hemisphere could not remove them.");
            }
        }
    }
}
