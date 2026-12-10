using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IMainMenu"/>. Disposing it removes every entry and tab the plugin added.</summary>
[ScopedService(typeof(IMainMenu))]
internal sealed class MainMenu : IMainMenu, IDisposable
{
    private readonly MainMenuHooks hooks;
    private readonly IPluginLog log;
    private readonly List<MainMenuEntry> _entries = [];
    private readonly List<MainMenuTab> _tabs = [];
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

    public IMainMenuEntry AddEntry(IMainMenuTab tab, MainMenuEntryOptions options)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return AddEntry(tab.MenuId, options);
    }

    public IMainMenuEntry AddShortcut(MainMenuEntryOptions options) => AddEntry(MainMenuId.Shortcuts, options);

    /// <summary>Adds a sub option under <paramref name="parent"/>, giving the parent a sub menu on first use.</summary>
    internal MainMenuEntry AddSubEntry(MainMenuEntry parent, MainMenuEntryOptions options)
    {
        if (parent.MenuId == MainMenuId.Shortcuts)
        {
            throw new InvalidOperationException("Bottom bar buttons cannot have sub options.");
        }

        int subMenuId;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (parent.SubMenuId == 0)
            {
                parent.SubMenuId = hooks.AllocateSubMenuId(parent.ItemId);
            }

            subMenuId = parent.SubMenuId;
        }

        return (MainMenuEntry)AddEntry(subMenuId, options);
    }

    public IMainMenuTab AddTab(string title)
    {
        ArgumentNullException.ThrowIfNull(title);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var tab = new MainMenuTab(this, hooks.AllocateTabId(), title);
            _tabs.Add(tab);
            hooks.Add(tab);
            return tab;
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

    internal void Remove(MainMenuTab tab)
    {
        lock (_gate)
        {
            _tabs.Remove(tab);
        }

        hooks.Remove(tab);
    }

    public void Dispose()
    {
        MainMenuEntry[] entries;
        MainMenuTab[] tabs;
        lock (_gate)
        {
            _disposed = true;
            entries = [.. _entries];
            tabs = [.. _tabs];
        }

        foreach (var entry in entries)
        {
            entry.Dispose();
        }

        foreach (var tab in tabs)
        {
            tab.Dispose();
        }
    }
}

/// <summary>A tab added through <see cref="MainMenu"/>. <see cref="MainMenuHooks"/> adds it to the main menu while
/// an entry is in it.</summary>
internal sealed class MainMenuTab(MainMenu owner, int menuId, string title) : IMainMenuTab
{
    private int _disposed;

    public int MenuId { get; } = menuId;

    public string Title
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = title;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            owner.Remove(this);
        }
    }
}

/// <summary>An entry added through <see cref="MainMenu"/>. <see cref="MainMenuHooks"/> reads its state when the
/// menu is built and drawn, and raises <see cref="OnTriggered"/>.</summary>
internal sealed class MainMenuEntry : IMainMenuEntry
{
    private readonly MainMenu owner;
    private readonly Lock _gate = new();
    private readonly List<MainMenuEntry> _children = [];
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

    /// <summary>Menu id of this entry's sub menu, given when its first sub option is added; 0 while it has none.</summary>
    public int SubMenuId { get; set; }

    public IMainMenuEntry AddSubEntry(MainMenuEntryOptions options)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        var child = owner.AddSubEntry(this, options);
        lock (_gate)
        {
            if (!_disposed)
            {
                _children.Add(child);
                return child;
            }
        }

        child.Dispose();
        throw new ObjectDisposedException(nameof(MainMenuEntry));
    }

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

        MainMenuEntry[] children;
        lock (_gate)
        {
            children = [.. _children];
            _children.Clear();
        }

        foreach (var child in children)
        {
            child.Dispose();
        }

        owner.Remove(this);
    }
}
