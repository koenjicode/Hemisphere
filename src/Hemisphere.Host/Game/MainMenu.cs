using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IMainMenu"/>. Disposing it removes every entry the plugin added.</summary>
[ScopedService(typeof(IMainMenu))]
internal sealed class MainMenu : IMainMenu, IDisposable
{
    private readonly MainMenuHooks hooks;
    private readonly IPluginLog log;
    private readonly List<MainMenuEntry> _entries = [];
    private readonly Lock _gate = new();
    private bool _disposed;

    [ServiceConstructor]
    public MainMenu(MainMenuHooks hooks, IPluginLog log)
    {
        this.hooks = hooks;
        this.log = log;
    }

    public IMainMenuEntry AddEntry(int menuId, MainMenuEntryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Label);

        if (!hooks.IsInstalled)
        {
            log.Warning($"Main menu hooks are not available on this game version; entry '{options.Label}' will not appear.");
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var entry = new MainMenuEntry(this, hooks.AllocateItemId(), menuId, options, log);
            _entries.Add(entry);
            hooks.Add(entry);
            return entry;
        }
    }

    internal void Remove(MainMenuEntry entry)
    {
        lock (_gate)
        {
            _entries.Remove(entry);
        }

        hooks.Remove(entry);
    }

    public void Dispose()
    {
        MainMenuEntry[] entries;
        lock (_gate)
        {
            _disposed = true;
            entries = [.. _entries];
        }

        foreach (var entry in entries)
        {
            entry.Dispose();
        }
    }
}

/// <summary>An entry added through <see cref="MainMenu"/>. <see cref="MainMenuHooks"/> reads its state when the
/// menu is built and drawn, and raises <see cref="OnTriggered"/>.</summary>
internal sealed class MainMenuEntry : IMainMenuEntry
{
    private readonly MainMenu owner;
    private readonly Lock _gate = new();
    private Action? _triggered;
    private bool _disposed;

    public MainMenuEntry(MainMenu owner, int itemId, int menuId, MainMenuEntryOptions options, IPluginLog log)
    {
        this.owner = owner;
        ItemId = itemId;
        MenuId = menuId;
        AfterItemId = options.AfterItemId;
        Label = options.Label;
        Description = options.Description;
        Enabled = options.Enabled;
        ShowNewIcon = options.ShowNewIcon;
        Log = log;
    }

    public int ItemId { get; }

    public int MenuId { get; }

    public int? AfterItemId { get; }

    /// <summary>The owning plugin's log.</summary>
    public IPluginLog Log { get; }

    public string Label
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    }

    public string? Description { get; set; }

    public bool Enabled { get; set; }

    public bool ShowNewIcon { get; set; }

    public event Action? OnTriggered
    {
        add
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _triggered += value;
            }
        }
        remove
        {
            lock (_gate)
            {
                _triggered -= value;
            }
        }
    }

    /// <summary>Called on the game thread when the player chooses the entry. Each handler's exception is logged
    /// against the plugin.</summary>
    public void RaiseTriggered()
    {
        Action? handlers;
        lock (_gate)
        {
            handlers = _triggered;
        }

        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList().Cast<Action>())
        {
            try
            {
                handler();
            }
            catch (Exception ex)
            {
                Log.Error($"OnTriggered handler of main menu entry '{Label}' threw.", ex);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _triggered = null;
        }

        owner.Remove(this);
    }
}
