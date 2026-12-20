using Hemisphere.Helper;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Plugins;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="INavBar"/>. Disposing it removes every entry the plugin added.</summary>
[ScopedService(typeof(INavBar))]
internal sealed class NavBar : INavBar, IDisposable, IOwnedReport, IPluginCleanup
{
    void IPluginCleanup.CleanUp() => RemoveAll();

    public void Report(OwnedReport report)
    {
        lock (_gate)
        {
            report.Add("nav bar button", _entries.Count);
        }
    }

    private readonly NavBarHooks hooks;
    private readonly IPluginLog log;
    private readonly List<NavBarEntry> _entries = [];
    private readonly Lock _gate = new();
    private bool _disposed;

    [ServiceConstructor]
    public NavBar(NavBarHooks hooks, IPluginLog log)
    {
        this.hooks = hooks;
        this.log = log;
    }

    public INavBarEntry AddEntry(NavBarEntryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Text);

        if (!hooks.IsInstalled)
        {
            log.Warning($"Navigation bar hooks are not available on this game version; entry '{options.Text}' will not appear.");
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var entry = new NavBarEntry(this, hooks.AllocateId(), options, log);
            _entries.Add(entry);
            hooks.Add(entry);
            return entry;
        }
    }

    internal bool IsShown(NavBarEntry entry) => hooks.IsShown(entry);

    internal void Remove(NavBarEntry entry)
    {
        lock (_gate)
        {
            _entries.Remove(entry);
        }

        hooks.Remove(entry);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }

        RemoveAll();
    }

    public void RemoveAll()
    {
        NavBarEntry[] entries;
        lock (_gate)
        {
            entries = [.. _entries];
        }

        foreach (var entry in entries)
        {
            entry.Dispose();
        }
    }
}

/// <summary>An entry added through <see cref="NavBar"/>. <see cref="NavBarHooks"/> reads it whenever the game
/// redraws the bar.</summary>
internal sealed class NavBarEntry(NavBar owner, int id, NavBarEntryOptions options, IPluginLog log) : INavBarEntry
{
    private int _disposed;

    public int Id { get; } = id;

    /// <summary>The owning plugin's log.</summary>
    public IPluginLog Log { get; } = log;

    public NavBarIcon Icon { get; set; } = options.Icon;

    public HemisphereText Text
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = options.Text;

    public Func<NavBarContext, bool>? ShowWhen { get; set; } = options.ShowWhen;

    public bool Visible { get; set; } = true;

    public bool IsShown => owner.IsShown(this);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            owner.Remove(this);
        }
    }
}
