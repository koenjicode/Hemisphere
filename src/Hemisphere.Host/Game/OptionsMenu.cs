using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Plugins;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;
using Hemisphere.Utility;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IOptionsMenu"/>. Disposing it removes every row the plugin added and shows the rows it
/// hid again.</summary>
[ScopedService(typeof(IOptionsMenu))]
internal sealed class OptionsMenu : IOptionsMenu, IDisposable, IOwnedReport
{

    public void Report(OwnedReport report)
    {
        // Rows from the host's own list, so a row left there after unloading shows up.
        report.Add("option row", _hooks.CountRows(_owner));
        lock (_gate)
        {
            report.Add("hidden game row", _owned.Count(static o => o is Handle));
            report.Add("options page", _owned.Count(static o => o is PluginPage));
            report.Add("page Opened handler", _opened.Values.Sum(static h => h?.GetInvocationList().Length ?? 0));
            report.Add("page Closed handler", _closed.Values.Sum(static h => h?.GetInvocationList().Length ?? 0));
        }
    }

    private readonly OptionsMenuHooks _hooks;
    private readonly IPluginLog _log;
    private readonly string _owner;
    private readonly List<IDisposable> _owned = [];
    private readonly Dictionary<string, Action?> _closed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action?> _opened = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private bool _disposed;
    private bool _warned;

    [ServiceConstructor]
    public OptionsMenu(OptionsMenuHooks hooks, IPluginLog log, PluginIdentity identity)
    {
        _hooks = hooks;
        _log = log;
        _owner = identity.InternalName;
        _hooks.PageClosed += OnPageClosed;
        _hooks.PageOpened += OnPageOpened;
    }

    public IOptionPage Page(string titleKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(titleKey);
        return new OptionPage(this, titleKey);
    }

    public IOptionPluginPage AddPage(OptionPageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Title);
        ArgumentNullException.ThrowIfNull(options.InsertBefore);
        WarnIfMissing();
        if (_hooks.IsInstalled && !_hooks.ArePagesInstalled)
        {
            _log.Warning("The Options list hooks are not available on this game version; the page's entry will not appear.");
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var page = _hooks.AddPage(options, _log)
                ?? throw new InvalidOperationException("The Options list already has as many plugin pages as it can take (255).");
            var handle = new PluginPage(this, page);
            _owned.Add(handle);
            return handle;
        }
    }

    public IOptionPluginPage AddSettingsPage(HemisphereText title)
    {
        ArgumentNullException.ThrowIfNull(title);
        WarnIfMissing();
        if (_hooks.IsInstalled && !_hooks.ArePagesInstalled)
        {
            _log.Warning("The Options list hooks are not available on this game version; the settings page can't be opened.");
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var page = _hooks.AddPage(new OptionPageOptions { Title = title }, _log, settingsOwner: _owner)
                ?? throw new InvalidOperationException("Options already has as many plugin pages as it can take (255).");
            var handle = new PluginPage(this, page);
            _owned.Add(handle);
            return handle;
        }
    }

    internal IOptionRow Add(string pageKey, OptionRowOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Label);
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
            case OptionListOptions list:
                ArgumentNullException.ThrowIfNull(list.GetValues);
                break;
            case OptionGaugeOptions or OptionButtonOptions:
                break;
            default:
                throw new ArgumentException("Unknown kind of row.", nameof(options));
        }

        WarnIfMissing();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var row = new OptionRow(this, _hooks, _hooks.AddRow(pageKey, options, _log, _owner));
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

    internal void AddOpened(string pageKey, Action? handler)
    {
        lock (_gate)
        {
            _opened[pageKey] = (Action?)Delegate.Combine(_opened.GetValueOrDefault(pageKey), handler);
        }
    }

    internal void RemoveOpened(string pageKey, Action? handler)
    {
        lock (_gate)
        {
            _opened[pageKey] = (Action?)Delegate.Remove(_opened.GetValueOrDefault(pageKey), handler);
        }
    }

    private void OnPageOpened(string pageKey) => Raise(_opened, pageKey, "opening");

    private void OnPageClosed(string pageKey) => Raise(_closed, pageKey, "closing");

    private void Raise(Dictionary<string, Action?> events, string pageKey, string what)
    {
        Action? handlers;
        lock (_gate)
        {
            if (_disposed || !events.TryGetValue(pageKey, out handlers) || handlers is null)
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
                _log.Error($"A handler for the Options page {pageKey} {what} failed.", ex);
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

    private void RemoveAll()
    {
        List<IDisposable> owned;
        lock (_gate)
        {
            owned = [.. _owned];
            _owned.Clear();
            _closed.Clear();
            _opened.Clear();
        }

        foreach (var item in owned)
        {
            item.Dispose();
        }

        // Its rows on a page that is open now stay there greyed out (and skipped) until the page is reopened.
        _hooks.OwnerUnloaded(_owner);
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
        }

        _hooks.PageClosed -= OnPageClosed;
        _hooks.PageOpened -= OnPageOpened;
        RemoveAll();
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

    private sealed class PluginPage(OptionsMenu menu, OptionsMenuHooks.PluginPage page) : IOptionPluginPage
    {
        private int _disposed;

        public string Key => page.Key;

        public IOptionRow Add(OptionRowOptions options)
        {
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            return menu.Add(page.Key, options);
        }

        /// <summary>Does nothing: a plugin page has only the plugin's rows.</summary>
        public IDisposable Hide(string rowKey) => new Handle(menu, () => { });

        public event Action? Opened
        {
            add => menu.AddOpened(page.Key, value);
            remove => menu.RemoveOpened(page.Key, value);
        }

        public event Action? Closed
        {
            add => menu.AddClosed(page.Key, value);
            remove => menu.RemoveClosed(page.Key, value);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                menu.RemovePage(page);
                menu.Forget(this);
            }
        }
    }

    private void RemovePage(OptionsMenuHooks.PluginPage page) => _hooks.RemovePage(page);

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
