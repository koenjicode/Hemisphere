using Hemisphere.Host.Plugins;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>
/// One plugin's handlers for one of the host's events. The plugin-facing event's <c>add</c> / <c>remove</c>
/// accessors go through this: each handler is wrapped so an exception is logged against the plugin instead of
/// reaching the game, subscribed to the host event, and tracked so <see cref="Dispose"/> can remove every handler
/// the plugin left behind.
/// </summary>
internal sealed class ScopedEvent<T>(
    Action<Action<T>> subscribe, Action<Action<T>> unsubscribe, string eventName, IPluginLog log) : IDisposable, IScopedEvent
{
    public string EventName => eventName;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _handlers.Count;
            }
        }
    }

    // A handler added twice is wrapped twice, like a normal event; remove takes the most recent one.
    private readonly List<(Action<T> Handler, Action<T> Wrapper)> _handlers = [];
    private readonly Lock _gate = new();
    private bool _disposed;

    public void Add(Action<T>? handler)
    {
        if (handler is null)
        {
            return;
        }

        void Wrapper(T args)
        {
            try
            {
                handler(args);
            }
            catch (Exception ex)
            {
                log.Error($"{eventName} handler threw.", ex);
            }
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _handlers.Add((handler, Wrapper));
            subscribe(Wrapper);
        }
    }

    public void Remove(Action<T>? handler)
    {
        if (handler is null)
        {
            return;
        }

        lock (_gate)
        {
            var index = _handlers.FindLastIndex(h => h.Handler == handler);
            if (index < 0)
            {
                return;
            }

            unsubscribe(_handlers[index].Wrapper);
            _handlers.RemoveAt(index);
        }
    }

    /// <summary>Removes every handler this plugin still has on the event.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Clear();
        }
    }

    /// <summary>Removes every handler, leaving the event usable (<c>UnbindAll</c>).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            foreach (var (_, wrapper) in _handlers)
            {
                unsubscribe(wrapper);
            }

            _handlers.Clear();
        }
    }
}

/// <summary><see cref="ScopedEvent{T}"/> for events without arguments.</summary>
internal sealed class ScopedEvent(Action<Action> subscribe, Action<Action> unsubscribe, string eventName, IPluginLog log)
    : IDisposable, IScopedEvent
{
    public string EventName => eventName;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _handlers.Count;
            }
        }
    }

    private readonly List<(Action Handler, Action Wrapper)> _handlers = [];
    private readonly Lock _gate = new();
    private bool _disposed;

    public void Add(Action? handler)
    {
        if (handler is null)
        {
            return;
        }

        void Wrapper()
        {
            try
            {
                handler();
            }
            catch (Exception ex)
            {
                log.Error($"{eventName} handler threw.", ex);
            }
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _handlers.Add((handler, Wrapper));
            subscribe(Wrapper);
        }
    }

    public void Remove(Action? handler)
    {
        if (handler is null)
        {
            return;
        }

        lock (_gate)
        {
            var index = _handlers.FindLastIndex(h => h.Handler == handler);
            if (index < 0)
            {
                return;
            }

            unsubscribe(_handlers[index].Wrapper);
            _handlers.RemoveAt(index);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Clear();
        }
    }

    /// <summary>Removes every handler, leaving the event usable (<c>UnbindAll</c>).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            foreach (var (_, wrapper) in _handlers)
            {
                unsubscribe(wrapper);
            }

            _handlers.Clear();
        }
    }
}
