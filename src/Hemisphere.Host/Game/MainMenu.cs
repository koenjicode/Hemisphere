using System.Collections;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Plugins;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;
using Hemisphere.Utility;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IMainMenu"/>. Disposing it removes every entry and tab the plugin added.</summary>
[ScopedService(typeof(IMainMenu))]
internal sealed class MainMenu : IMainMenu, IDisposable, IOwnedReport
{

    public void Report(OwnedReport report)
    {
        lock (_gate)
        {
            report.Add("main menu entry", _entries.Count);
            report.Add("main menu tab", _tabs.Count);
        }
    }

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
        ArgumentNullException.ThrowIfNull(options.SubEntries);

        var entry = AddItem(menuId, options, null);
        try
        {
            foreach (var subEntry in options.SubEntries)
            {
                entry.AddSubEntry(subEntry);
            }
        }
        catch
        {
            entry.Dispose(); // all or nothing: a bad sub entry does not leave half a menu behind
            throw;
        }

        return entry;
    }

    private MainMenuEntry AddItem(int menuId, MainMenuItemOptions options, MainMenuEntry? parent)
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
            log.Info($"Adding menu entry '{options.Label}' to menu '{menuId}'.");
            var entry = new MainMenuEntry(this, parent, hooks.AllocateItemId(), menuId, options, log);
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

    public IMainMenuEntry AddShortcut(MainMenuEntryOptions options) => AddEntry(MainMenuTabId.Shortcuts, options);

    /// <summary>Adds a sub entry under <paramref name="parent"/>, giving the parent a sub menu on first use.</summary>
    internal MainMenuEntry AddSubEntry(MainMenuEntry parent, MainMenuSubEntryOptions options)
    {
        if (parent.MenuId == MainMenuTabId.Shortcuts)
        {
            throw new InvalidOperationException("Bottom bar buttons cannot have sub entries.");
        }

        // The option types already rule this out, except for an entry added straight to a sub menu by its id.
        if (hooks.IsSubMenu(parent.MenuId))
        {
            throw new InvalidOperationException("Entries of a sub menu cannot have sub entries: the game has no sub menus inside sub menus.");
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

        return AddItem(subMenuId, options, parent);
    }
    
    public IMainMenuTab AddTab(HemisphereText title) => AddTab(new MainMenuTabOptions { Title = title });

    public IMainMenuTab AddTab(MainMenuTabOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Title);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var tab = new MainMenuTab(this, hooks.AllocateTabId(), options);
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
        lock (_gate)
        {
            _disposed = true;
        }

        RemoveAll();
    }

    private void RemoveAll()
    {
        MainMenuEntry[] entries;
        MainMenuTab[] tabs;
        lock (_gate)
        {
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
internal sealed class MainMenuTab(MainMenu owner, int menuId, MainMenuTabOptions options) : IMainMenuTab
{
    private int _disposed;

    public int MenuId { get; } = menuId;

    public HemisphereText Title
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = options.Title;

    public bool RequiresInternetAccess { get; set; } = options.RequiresInternetAccess;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            owner.Remove(this);
        }
    }
}

/// <summary>An entry added through <see cref="MainMenu"/>, or a sub entry of one. <see cref="MainMenuHooks"/> reads its state when the
/// menu is built and drawn, and raises <see cref="Triggered"/> and <see cref="Hovered"/>.</summary>
internal sealed class MainMenuEntry : IMainMenuEntry
{
    private readonly MainMenu owner;
    private readonly MainMenuEntry? parent;
    private readonly Lock _gate = new();
    private readonly List<MainMenuEntry> _children = [];
    private Action? _triggered;
    private Func<Task>? _triggeredAsync;
    private Action? _hovered;
    private bool _disposed;

    public MainMenuEntry(MainMenu owner, MainMenuEntry? parent, int itemId, int menuId, MainMenuItemOptions options, IPluginLog log)
    {
        this.owner = owner;
        this.parent = parent;
        ItemId = itemId;
        MenuId = menuId;
        AfterItemId = options.AfterItemId;
        Label = options.Label;
        Description = options.Description;
        Enabled = options.Enabled;
        RequiresInternetAccess = options.RequiresInternetAccess;
        Visible = options.Visible;
        ShowNewIcon = options.ShowNewIcon;
        if (options is MainMenuEntryOptions entryOptions)
        {
            ShowEventIcon = entryOptions.ShowEventIcon;
            BannerText = entryOptions.BannerText;
        }

        Transition = options.Transition;
        Log = log;
        SubEntries = new SubEntryList(this);
        _triggered = options.OnTriggered;
        _triggeredAsync = options.OnTriggeredAsync;
        _hovered = options.OnHovered;
    }

    public int ItemId { get; }

    public int MenuId { get; }

    public int? AfterItemId { get; }

    /// <summary>Menu id of this entry's sub menu, given when its first sub entry is added; 0 while it has none.</summary>
    public int SubMenuId { get; set; }

    public IMainMenuSubEntries SubEntries { get; }

    internal MainMenuEntry AddSubEntry(MainMenuSubEntryOptions options)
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

    public HemisphereText Label
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    }

    public HemisphereText? Description { get; set; }

    public bool Enabled { get; set; }

    public bool RequiresInternetAccess { get; set; }

    public bool Visible { get; set; }

    public bool ShowNewIcon { get; set; }

    public bool ShowEventIcon { get; set; }

    public HemisphereText? BannerText { get; set; }

    public MenuTransition? Transition { get; set; }

    public event Action? Triggered
    {
        add
        {
            lock (_gate)
            {
                Handlers.CheckNotAsync(value, nameof(TriggeredAsync));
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

    public event Func<Task>? TriggeredAsync
    {
        add
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _triggeredAsync += value;
            }
        }
        remove
        {
            lock (_gate)
            {
                _triggeredAsync -= value;
            }
        }
    }

    public event Action? Hovered
    {
        add
        {
            lock (_gate)
            {
                Handlers.CheckNotAsync(value, null);
                ObjectDisposedException.ThrowIf(_disposed, this);
                _hovered += value;
            }
        }
        remove
        {
            lock (_gate)
            {
                _hovered -= value;
            }
        }
    }

    /// <summary>Called on the game thread when the player chooses the entry.</summary>
    public void RaiseTriggered()
    {
        Action? handlers;
        Func<Task>? asyncHandlers;
        lock (_gate)
        {
            handlers = _triggered;
            asyncHandlers = _triggeredAsync;
        }

        Raise(handlers, nameof(Triggered));
        foreach (var handler in asyncHandlers?.GetInvocationList().Cast<Func<Task>>() ?? [])
        {
            _ = RunAsync(handler);
        }

        async Task RunAsync(Func<Task> handler)
        {
            try
            {
                await handler();
            }
            catch (Exception ex)
            {
                Log.Error($"{nameof(TriggeredAsync)} handler of main menu entry '{Label}' threw.", ex);
            }
        }
    }

    /// <summary>Called on the game thread when the cursor moves onto the entry.</summary>
    public void RaiseHovered()
    {
        Action? handlers;
        lock (_gate)
        {
            handlers = _hovered;
        }

        Raise(handlers, nameof(Hovered));
    }

    /// <summary>Runs every handler; each one's exception is logged against the plugin.</summary>
    private void Raise(Action? handlers, string eventName)
    {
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
                Log.Error($"{eventName} handler of main menu entry '{Label}' threw.", ex);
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
            _triggeredAsync = null;
            _hovered = null;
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

        parent?.RemoveSubEntry(this);
        owner.Remove(this);
    }

    private void RemoveSubEntry(MainMenuEntry child)
    {
        lock (_gate)
        {
            _children.Remove(child);
        }
    }

    private MainMenuEntry[] SubEntrySnapshot()
    {
        lock (_gate)
        {
            return [.. _children];
        }
    }

    /// <summary>The plugin's view of <see cref="_children"/>. Reads work on a snapshot, so an entry can be disposed
    /// while enumerating.</summary>
    private sealed class SubEntryList(MainMenuEntry entry) : IMainMenuSubEntries
    {
        public int Count => entry.SubEntrySnapshot().Length;

        public IMainMenuItem this[int index] => entry.SubEntrySnapshot()[index];

        public IMainMenuItem Add(MainMenuSubEntryOptions options) => entry.AddSubEntry(options);

        public IEnumerator<IMainMenuItem> GetEnumerator() =>
            ((IEnumerable<IMainMenuItem>)entry.SubEntrySnapshot()).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
