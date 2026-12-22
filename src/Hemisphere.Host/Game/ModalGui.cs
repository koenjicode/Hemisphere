using Hemisphere.Helper;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IModalGui"/>. Disposing it closes the text entry or waiting modal the plugin has open.</summary>
[ScopedService(typeof(IModalGui))]
internal sealed class ModalGui : IModalGui, IDisposable
{
    private readonly ModalHooks _hooks;
    private readonly IPluginLog _log;
    private readonly CancellationTokenSource _unloaded = new();

    [ServiceConstructor]
    public ModalGui(ModalHooks hooks, IPluginLog log)
    {
        _hooks = hooks;
        _log = log;
    }

    public Task<int> ShowChoice(ModalChoiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Text);
        ArgumentNullException.ThrowIfNull(options.Options);
        if (options.Options.Count == 0)
        {
            throw new ArgumentException("A choice modal needs at least one option.", nameof(options));
        }

        if (options.Options.Any(static o => o is null))
        {
            throw new ArgumentException("Options cannot be null.", nameof(options));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(options.DefaultOption);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(options.DefaultOption, options.Options.Count);

        if (!_hooks.IsInstalled)
        {
            _log.Warning($"Modals are not available on this game version; '{options.Text}' will not be shown.");
        }

        return _hooks.ShowChoice(options, _log);
    }

    public async Task ShowUntil(HemisphereText text, Task until)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(until);
        if (_hooks.IsInstalled)
        {
            try
            {
                await _hooks.ShowUntil(text, until.WaitAsync(_unloaded.Token), _log);
            }
            catch (Exception)
            {
                // Could not open, which the hooks have logged. The plugin still gets to wait for its work.
            }
        }
        else
        {
            _log.Warning($"Modals are not available on this game version; '{text}' will not be shown.");
        }

        await until.WaitAsync(_unloaded.Token);
    }

    public Task ShowHelp(string helpId)
    {
        ArgumentException.ThrowIfNullOrEmpty(helpId);
        if (!_hooks.IsHelpInstalled)
        {
            _log.Warning($"Help modals are not available on this game version; '{helpId}' will not be shown.");
        }

        return _hooks.ShowHelp(helpId, _log);
    }

    public Task ShowHelp(HelpModal modal)
    {
        ArgumentNullException.ThrowIfNull(modal);
        if (!_hooks.IsCustomHelpInstalled)
        {
            _log.Warning($"Plugin help modals are not available on this game version; '{modal.Header}' will not be shown.");
        }

        return _hooks.ShowHelp(modal, _log);
    }

    public async Task<string?> ShowTextInput(TextInputOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Title, nameof(options));
        ArgumentNullException.ThrowIfNull(options.Text, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MinLength, 1, nameof(options.MinLength));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxLength, options.MinLength, nameof(options.MaxLength));
        if (options.Text.Length > options.MaxLength)
        {
            throw new ArgumentException($"The starting text is longer than {options.MaxLength} characters.", nameof(options));
        }

        if (!_hooks.IsTextInputInstalled)
        {
            throw new InvalidOperationException("The text entry modal is not available on this game version.");
        }

        var text = await _hooks.ShowTextInput(options, _log, _unloaded.Token);
        if (_unloaded.IsCancellationRequested)
        {
            return null;
        }

        if (text is null)
        {
            RunBind(nameof(options.OnCancelled), options.OnCancelled);
            return null;
        }

        RunBind(nameof(options.OnCommitted), options.OnCommitted is { } onCommitted ? () => onCommitted(text) : null);
        if (options.OnCommittedAsync is { } onCommittedAsync)
        {
            try
            {
                await onCommittedAsync(text);
            }
            catch (Exception ex)
            {
                _log.Error($"{nameof(options.OnCommittedAsync)} handler of text entry '{options.Title}' threw.", ex);
            }
        }

        return text;

        void RunBind(string name, Action? bind)
        {
            try
            {
                bind?.Invoke();
            }
            catch (Exception ex)
            {
                _log.Error($"{name} handler of text entry '{options.Title}' threw.", ex);
            }
        }
    }

    public void Dispose() => _unloaded.Cancel();
}
