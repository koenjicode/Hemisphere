using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IOptionsMenu"/>. Disposing it removes every row the plugin added and shows the rows it
/// hid again.</summary>
[ScopedService(typeof(IOptionsMenu))]
internal sealed class OptionsMenu : IOptionsMenu, IDisposable
{
    private readonly OptionsMenuHooks _hooks;
    private readonly IPluginLog _log;
    private readonly List<IDisposable> _owned = [];
    private readonly Dictionary<string, Action?> _closed = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private bool _disposed;
    private bool _warned;

    [ServiceConstructor]
    public OptionsMenu(OptionsMenuHooks hooks, IPluginLog log)
    {
        _hooks = hooks;
        _log = log;
        _hooks.PageClosed += OnPageClosed;
    }

    public IOptionPage Page(string titleKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(titleKey);
        return new OptionPage(this, titleKey);
    }

    internal IOptionRow Add(string pageKey, OptionRowOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Text);
        ArgumentNullException.ThrowIfNull(options.InsertBefore);
        switch (options)
        {
            case OptionSelectionOptions selection:
                ArgumentNullException.ThrowIfNull(selection.Values);
                if (selection.Values.Count == 0)
                {
                    throw new ArgumentException("A selection needs at least one value.", nameof(options));
                }

                break;
            case OptionGaugeOptions gauge when gauge.Steps is not (10 or 11):
                throw new ArgumentException("A gauge has 10 or 11 steps.", nameof(options));
            case OptionGaugeOptions or OptionButtonOptions:
                break;
            default:
                throw new ArgumentException("Unknown kind of row.", nameof(options));
        }

        WarnIfMissing();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var row = new OptionRow(this, _hooks, _hooks.AddRow(pageKey, options, _log));
            _owned.Add(row);
            return row;
        }
    }

    internal IDisposable Hide(string pageKey, string rowKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(rowKey);
        WarnIfMissing();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var hidden = _hooks.AddHide(pageKey, rowKey);
            var handle = new Handle(this, () => _hooks.RemoveHide(hidden));
            _owned.Add(handle);
            return handle;
        }
    }

    internal void AddClosed(string pageKey, Action? handler)
    {
        lock (_gate)
        {
            _closed[pageKey] = (Action?)Delegate.Combine(_closed.GetValueOrDefault(pageKey), handler);
        }
    }

    internal void RemoveClosed(string pageKey, Action? handler)
    {
        lock (_gate)
        {
            _closed[pageKey] = (Action?)Delegate.Remove(_closed.GetValueOrDefault(pageKey), handler);
        }
    }

    private void OnPageClosed(string pageKey)
    {
        Action? handlers;
        lock (_gate)
        {
            if (_disposed || !_closed.TryGetValue(pageKey, out handlers) || handlers is null)
            {
                return;
            }
        }

        foreach (var handler in handlers.GetInvocationList().Cast<Action>())
        {
            try
            {
                handler();
            }
            catch (Exception ex)
            {
                _log.Error($"A handler for the Options page {pageKey} closing failed.", ex);
            }
        }
    }

    internal void Forget(IDisposable owned)
    {
        lock (_gate)
        {
            _owned.Remove(owned);
        }
    }

    private void WarnIfMissing()
    {
        if (!_hooks.IsInstalled && !_warned)
        {
            _warned = true;
            _log.Warning("Options menu hooks are not available on this game version; Options rows will not appear.");
        }
    }

    public void Dispose()
    {
        List<IDisposable> owned;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            owned = [.. _owned];
            _owned.Clear();
            _closed.Clear();
        }

        _hooks.PageClosed -= OnPageClosed;

        foreach (var item in owned)
        {
            item.Dispose();
        }
    }

    private sealed class OptionPage(OptionsMenu menu, string key) : IOptionPage
    {
        public string Key => key;

        public IOptionRow Add(OptionRowOptions options) => menu.Add(key, options);

        public IDisposable Hide(string rowKey) => menu.Hide(key, rowKey);

        public event Action? Closed
        {
            add => menu.AddClosed(key, value);
            remove => menu.RemoveClosed(key, value);
        }
    }

    private sealed class OptionRow(OptionsMenu menu, OptionsMenuHooks hooks, OptionsMenuHooks.Row row) : IOptionRow
    {
        private bool _disposed;

        public int Value
        {
            get => row.Value;
            set
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                hooks.SetValue(row, value);
            }
        }

        public bool Enabled
        {
            get => row.Enabled;
            set
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                hooks.SetEnabled(row, value);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            hooks.RemoveRow(row);
            menu.Forget(this);
        }
    }

    private sealed class Handle(OptionsMenu menu, Action release) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                release();
                menu.Forget(this);
            }
        }
    }
}
