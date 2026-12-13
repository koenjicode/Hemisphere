using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IModalGui"/>.</summary>
[ScopedService(typeof(IModalGui))]
internal sealed class ModalGui : IModalGui
{
    private readonly ModalHooks _hooks;
    private readonly IPluginLog _log;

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
}
