using System.Collections;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Plugins;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;
using Hemisphere.Utility;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IPracticeMenu"/>. Disposing it removes every entry the plugin added.</summary>
[ScopedService(typeof(IPracticeMenu))]
internal sealed class PracticeMenu : IPracticeMenu, IDisposable, IOwnedReport
{

    public void Report(OwnedReport report)
    {
        lock (_gate)
        {
            report.Add("practice menu entry", _entries.Count);
        }
    }

    private readonly PracticeMenuHooks _hooks;
    private readonly IPluginLog _log;
    private readonly List<PracticeMenuEntry> _entries = [];
    private readonly Lock _gate = new();
    private bool _disposed;

    [ServiceConstructor]
    public PracticeMenu(PracticeMenuHooks hooks, IPluginLog log)
    {
        _hooks = hooks;
        _log = log;
    }

    public IPracticeMenuEntry AddEntry(PracticeMenuEntryOptions options) => AddEntry(options, isLast: false);

    /// <summary>The same, for an entry of Hemisphere that can stay below those of plugins.</summary>
    internal IPracticeMenuEntry AddEntry(PracticeMenuEntryOptions options, bool isLast)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Label);
        ArgumentNullException.ThrowIfNull(options.SubEntries);

        if (!_hooks.IsInstalled)
        {
            _log.Warning($"Practice menu hooks are not available on this game version; entry '{options.Label}' will not appear.");
        }

        PracticeMenuEntry entry;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            entry = new PracticeMenuEntry(this, options, _log) { IsLast = isLast };
            _hooks.Add(entry);
            _entries.Add(entry);
        }

        try
        {
            foreach (var subEntry in options.SubEntries)
            {
                entry.AddSubEntry(subEntry);
            }
        }
        catch
        {
            entry.Dispose(); // all or nothing: a bad sub entry does not leave half a list behind
            throw;
        }

        return entry;
    }

    /// <summary>Makes a sub entry that the hooks know; <see cref="PracticeMenuEntry.AddSubEntry"/> puts it in a list.</summary>
    internal PracticeMenuSubEntry CreateSubEntry(PracticeMenuEntry parent, PracticeMenuSubEntryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Label);

        PracticeMenuSubEntry subEntry = options switch
        {
            PracticeMenuSelectionOptions selection => new PracticeMenuSelection(this, parent, selection, _log),
            PracticeMenuActionOptions action => new PracticeMenuAction(this, parent, action, _log),
            _ => throw new ArgumentException("Unknown kind of sub entry.", nameof(options)),
        };
        _hooks.Add(subEntry);
        return subEntry;
    }

    internal void Remove(PracticeMenuItem item)
    {
        if (item is PracticeMenuEntry entry)
        {
            lock (_gate)
            {
                _entries.Remove(entry);
            }
        }

        _hooks.Remove(item);
    }

    internal void MarkChanged() => _hooks.MarkChanged();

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
        PracticeMenuEntry[] entries;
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

/// <summary>What entries and sub entries of <see cref="PracticeMenu"/> have in common. <see cref="PracticeMenuHooks"/> reads their
/// state and raises their events.</summary>
internal abstract class PracticeMenuItem(
    PracticeMenu owner, HemisphereText label, HemisphereText? description, bool enabled, bool visible, Action? hovered, IPluginLog log) : IDisposable
{
    private Action? _hovered = hovered;

    protected Lock Gate { get; } = new();

    protected PracticeMenu Owner => owner;

    protected bool IsDisposed { get; private set; }

    /// <summary>ID in the game's menu; set by <see cref="PracticeMenuHooks.Add"/>.</summary>
    public int ItemId { get; set; }

    public HemisphereText Label
    {
        get;
        set
        {
            field = value ?? throw new ArgumentNullException(nameof(value));
            owner.MarkChanged();
        }
    } = label;

    public HemisphereText? Description
    {
        get;
        set
        {
            field = value;
            owner.MarkChanged();
        }
    } = description;

    public bool Enabled
    {
        get;
        set
        {
            field = value;
            owner.MarkChanged();
        }
    } = enabled;

    public bool Visible
    {
        get;
        set
        {
            field = value;
            owner.MarkChanged();
        }
    } = visible;

    public event Action? OnHovered
    {
        add
        {
            lock (Gate)
            {
                ObjectDisposedException.ThrowIf(IsDisposed, this);
                _hovered += value;
            }
        }
        remove
        {
            lock (Gate)
            {
                _hovered -= value;
            }
        }
    }

    public void RaiseHovered()
    {
        Action? handlers;
        lock (Gate)
        {
            handlers = _hovered;
        }

        foreach (var handler in handlers?.GetInvocationList().Cast<Action>() ?? [])
        {
            try
            {
                handler();
            }
            catch (Exception ex)
            {
                log.Error($"{nameof(OnHovered)} handler of Practice menu entry '{Label}' threw.", ex);
            }
        }
    }

    /// <summary>Starts every handler. The task completes when all are done and never fails: each one's exception is logged
    /// against the plugin.</summary>
    protected Task RunAll<T>(T? handlers, Func<T, Task> run, string eventName)
        where T : Delegate
    {
        return handlers is null
            ? Task.CompletedTask
            : Task.WhenAll(handlers.GetInvocationList().Cast<T>().Select(RunOne).ToArray());

        async Task RunOne(T handler)
        {
            try
            {
                await run(handler);
            }
            catch (Exception ex)
            {
                log.Error($"{eventName} handler of Practice menu entry '{Label}' threw.", ex);
            }
        }
    }

    /// <summary>Called once, when the item is disposed, to let go of handlers. <see cref="Gate"/> is held.</summary>
    protected abstract void ClearHandlers();

    /// <summary>Called once, after the item was disposed and before the hooks forget it.</summary>
    protected virtual void OnDisposed()
    {
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (IsDisposed)
            {
                return;
            }

            IsDisposed = true;
            _hovered = null;
            ClearHandlers();
        }

        OnDisposed();
        owner.Remove(this);
    }
}

/// <summary>An entry added through <see cref="PracticeMenu"/>.</summary>
internal sealed class PracticeMenuEntry : PracticeMenuItem, IPracticeMenuEntry
{
    private readonly List<PracticeMenuSubEntry> _subEntries = [];
    private Func<Task>? _triggered;

    public PracticeMenuEntry(PracticeMenu owner, PracticeMenuEntryOptions options, IPluginLog log)
        : base(owner, options.Label, options.Description, options.Enabled, options.Visible, options.OnHovered, log)
    {
        _triggered = options.OnTriggered;
        SubEntries = new SubEntryList(this);
    }

    /// <summary>Goes below the entries of plugins, just above Return to Main Menu.</summary>
    public bool IsLast { get; init; }

    public IPracticeMenuSubEntries SubEntries { get; }

    public event Func<Task>? OnTriggered
    {
        add
        {
            lock (Gate)
            {
                ObjectDisposedException.ThrowIf(IsDisposed, this);
                _triggered += value;
            }
        }
        remove
        {
            lock (Gate)
            {
                _triggered -= value;
            }
        }
    }

    /// <inheritdoc cref="PracticeMenuItem.RunAll"/>
    public Task RaiseTriggered()
    {
        Func<Task>? handlers;
        lock (Gate)
        {
            handlers = _triggered;
        }

        return RunAll(handlers, static h => h(), nameof(OnTriggered));
    }

    internal PracticeMenuSubEntry AddSubEntry(PracticeMenuSubEntryOptions options)
    {
        lock (Gate)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
        }

        var subEntry = Owner.CreateSubEntry(this, options);
        lock (Gate)
        {
            if (!IsDisposed)
            {
                _subEntries.Add(subEntry);
                Owner.MarkChanged();
                return subEntry;
            }
        }

        subEntry.Dispose();
        throw new ObjectDisposedException(nameof(PracticeMenuEntry));
    }

    internal void RemoveSubEntry(PracticeMenuSubEntry subEntry)
    {
        lock (Gate)
        {
            _subEntries.Remove(subEntry);
        }
    }

    internal PracticeMenuSubEntry[] SubEntrySnapshot()
    {
        lock (Gate)
        {
            return [.. _subEntries];
        }
    }

    protected override void ClearHandlers() => _triggered = null;

    protected override void OnDisposed()
    {
        foreach (var subEntry in SubEntrySnapshot())
        {
            subEntry.Dispose();
        }
    }

    /// <summary>The plugin's view of <see cref="_subEntries"/>. Reads work on a snapshot, so a sub entry can be disposed while
    /// enumerating.</summary>
    private sealed class SubEntryList(PracticeMenuEntry entry) : IPracticeMenuSubEntries
    {
        public int Count => entry.SubEntrySnapshot().Length;

        public IPracticeMenuSubEntry this[int index] => entry.SubEntrySnapshot()[index];

        public IPracticeMenuSelection Add(PracticeMenuSelectionOptions options) => (IPracticeMenuSelection)entry.AddSubEntry(options);

        public IPracticeMenuAction Add(PracticeMenuActionOptions options) => (IPracticeMenuAction)entry.AddSubEntry(options);

        public IEnumerator<IPracticeMenuSubEntry> GetEnumerator() =>
            ((IEnumerable<IPracticeMenuSubEntry>)entry.SubEntrySnapshot()).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>A sub entry of a <see cref="PracticeMenuEntry"/>.</summary>
internal abstract class PracticeMenuSubEntry(
    PracticeMenu owner, PracticeMenuEntry parent, PracticeMenuSubEntryOptions options, IPluginLog log)
    : PracticeMenuItem(owner, options.Label, options.Description, options.Enabled, options.Visible, options.OnHovered, log),
        IPracticeMenuSubEntry
{
    protected override void OnDisposed() => parent.RemoveSubEntry(this);
}

internal sealed class PracticeMenuAction(PracticeMenu owner, PracticeMenuEntry parent, PracticeMenuActionOptions options, IPluginLog log)
    : PracticeMenuSubEntry(owner, parent, options, log), IPracticeMenuAction
{
    private Func<Task>? _triggered = options.OnTriggered;

    public event Func<Task>? OnTriggered
    {
        add
        {
            lock (Gate)
            {
                ObjectDisposedException.ThrowIf(IsDisposed, this);
                _triggered += value;
            }
        }
        remove
        {
            lock (Gate)
            {
                _triggered -= value;
            }
        }
    }

    /// <inheritdoc cref="PracticeMenuItem.RunAll"/>
    public Task RaiseTriggered()
    {
        Func<Task>? handlers;
        lock (Gate)
        {
            handlers = _triggered;
        }

        return RunAll(handlers, static h => h(), nameof(OnTriggered));
    }

    protected override void ClearHandlers() => _triggered = null;
}

internal sealed class PracticeMenuSelection : PracticeMenuSubEntry, IPracticeMenuSelection
{
    private readonly Option[] _options;
    private Func<int, Task>? _changed;
    private int _selected;

    public PracticeMenuSelection(PracticeMenu owner, PracticeMenuEntry parent, PracticeMenuSelectionOptions options, IPluginLog log)
        : base(owner, parent, options, log)
    {
        ArgumentNullException.ThrowIfNull(options.Options);
        if (options.Options.Count == 0)
        {
            throw new ArgumentException("A selection needs at least one option.", nameof(options));
        }

        _options = [.. options.Options.Select(o => new Option(owner, o))];
        DefaultOption = CheckIndex(options.DefaultOption);
        _selected = CheckIndex(options.SelectedOption ?? options.DefaultOption);
        _changed = options.OnChanged;
    }

    public IReadOnlyList<Option> Options => _options;

    IReadOnlyList<IPracticeMenuOption> IPracticeMenuSelection.Options => _options.AsReadOnly();

    public int DefaultOption { get; }

    public int SelectedOption
    {
        get
        {
            var selected = _selected;
            return _options[selected].Visible ? selected
                : _options[DefaultOption].Visible ? DefaultOption
                : Array.FindIndex(_options, static o => o.Visible);
        }
        set
        {
            _selected = CheckIndex(value);
            Owner.MarkChanged();
        }
    }

    public event Func<int, Task>? OnChanged
    {
        add
        {
            lock (Gate)
            {
                ObjectDisposedException.ThrowIf(IsDisposed, this);
                _changed += value;
            }
        }
        remove
        {
            lock (Gate)
            {
                _changed -= value;
            }
        }
    }

    /// <summary>The player picked an option. Raises <see cref="OnChanged"/> when it is another one.</summary>
    /// <param name="optionId"><see cref="Option.Id"/> of the option.</param>
    /// <returns>See <see cref="PracticeMenuItem.RunAll"/>.</returns>
    public Task Pick(int optionId)
    {
        var index = Array.FindIndex(_options, o => o.Id == optionId);
        if (index < 0 || index == SelectedOption)
        {
            return Task.CompletedTask;
        }

        SelectedOption = index;
        Func<int, Task>? handlers;
        lock (Gate)
        {
            handlers = _changed;
        }

        return RunAll(handlers, h => h(index), nameof(OnChanged));
    }

    protected override void ClearHandlers() => _changed = null;

    private int CheckIndex(int index) => index >= 0 && index < _options.Length
        ? index
        : throw new ArgumentOutOfRangeException(nameof(index), index, $"'{Label}' has options 0 to {_options.Length - 1}.");

    internal sealed class Option(PracticeMenu owner, PracticeMenuOption options) : IPracticeMenuOption
    {
        /// <summary>Number in the option's text IDs; set by <see cref="PracticeMenuHooks.Add"/>.</summary>
        public int Id { get; set; }

        public HemisphereText Label
        {
            get;
            set
            {
                field = value ?? throw new ArgumentNullException(nameof(value));
                owner.MarkChanged();
            }
        } = options.Label ?? throw new ArgumentNullException(nameof(options), "An option needs a label.");

        public HemisphereText? Description
        {
            get;
            set
            {
                field = value;
                owner.MarkChanged();
            }
        } = options.Description;

        public bool Visible
        {
            get;
            set
            {
                field = value;
                owner.MarkChanged();
            }
        } = options.Visible;
    }
}
