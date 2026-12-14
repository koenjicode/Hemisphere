using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IPracticeMenu"/>. Disposing it removes every entry the plugin added.</summary>
[ScopedService(typeof(IPracticeMenu))]
internal sealed class PracticeMenu : IPracticeMenu, IDisposable
{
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

    public IPracticeMenuEntry AddEntry(PracticeMenuEntryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Label);

        if (!_hooks.IsInstalled)
        {
            _log.Warning($"Practice menu hooks are not available on this game version; entry '{options.Label}' will not appear.");
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var entry = new PracticeMenuEntry(this, options, _log);
            _hooks.Add(entry);
            _entries.Add(entry);
            return entry;
        }
    }

    internal void Remove(PracticeMenuEntry entry)
    {
        lock (_gate)
        {
            _entries.Remove(entry);
        }

        _hooks.Remove(entry);
    }

    internal void MarkChanged() => _hooks.MarkChanged();

    public void Dispose()
    {
        PracticeMenuEntry[] entries;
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

/// <summary>An entry added through <see cref="PracticeMenu"/>. <see cref="PracticeMenuHooks"/> reads its state and raises its
/// events.</summary>
internal sealed class PracticeMenuEntry(PracticeMenu owner, PracticeMenuEntryOptions options, IPluginLog log) : IPracticeMenuEntry
{
    private readonly Lock _gate = new();
    private Func<Task>? _triggered = options.OnTriggered;
    private Action? _hovered = options.OnHovered;
    private bool _disposed;

    /// <summary>Row ID in the game's menu; set by <see cref="PracticeMenuHooks.Add"/>.</summary>
    public int RowId { get; set; }

    public string Label
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = options.Label;

    public string? Description { get; set; } = options.Description;

    public bool Enabled
    {
        get;
        set
        {
            field = value;
            owner.MarkChanged();
        }
    } = options.Enabled;

    public bool Visible
    {
        get;
        set
        {
            field = value;
            owner.MarkChanged();
        }
    } = options.Visible;

    public event Func<Task>? OnTriggered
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

    public event Action? OnHovered
    {
        add
        {
            lock (_gate)
            {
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

    /// <summary>Starts every handler. The task completes when all are done and never fails: each one's exception is logged
    /// against the plugin.</summary>
    public Task RaiseTriggered()
    {
        Func<Task>? handlers;
        lock (_gate)
        {
            handlers = _triggered;
        }

        return handlers is null
            ? Task.CompletedTask
            : Task.WhenAll(handlers.GetInvocationList().Cast<Func<Task>>().Select(RunTriggered).ToArray());
    }

    private async Task RunTriggered(Func<Task> handler)
    {
        try
        {
            await handler();
        }
        catch (Exception ex)
        {
            log.Error($"{nameof(OnTriggered)} handler of Practice menu entry '{Label}' threw.", ex);
        }
    }

    public void RaiseHovered()
    {
        Action? handlers;
        lock (_gate)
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
            _hovered = null;
        }

        owner.Remove(this);
    }
}
