using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Internal;

/// <summary>
/// Tells the player when a hot reload left something on screen that no longer works, such as a plugin's rows on an open
/// Options page. Scenes call <see cref="Report"/> while a plugin unloads; once the change is done, one modal names the
/// plugin and says what to do. Reports outside a hot reload change (shutdown) are ignored. Game thread only.
/// </summary>
internal sealed class HotReloadAlert(ModalHooks modal)
{
    private readonly PluginLog _log = new("Hemisphere");
    private readonly List<(string Effect, nint ScreenFiber)> _reports = [];
    private string? _plugin;

    /// <summary>Starts collecting reports for a hot reload change of <paramref name="plugin"/>.</summary>
    public void BeginChange(string plugin)
    {
        _plugin = plugin;
        _reports.Clear();
    }

    /// <summary>Something on screen stopped working because <paramref name="plugin"/> unloaded.</summary>
    /// <param name="plugin">The plugin folder.</param>
    /// <param name="effect">What the player sees and what to do, as a sentence, such as "Its options on this page are
    /// disabled until you reopen the page."</param>
    /// <param name="screenFiber">The fiber of the screen it is on, held still while the modal is open; 0 for none.</param>
    public void Report(string plugin, string effect, nint screenFiber)
    {
        if (_plugin is null || !string.Equals(plugin, _plugin, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!_reports.Any(r => r.Effect == effect))
        {
            _reports.Add((effect, screenFiber));
        }
    }

    /// <summary>Ends the change; shows the modal when something was reported.</summary>
    /// <param name="outcome">"reloaded", "unloaded" or "failed to reload".</param>
    public void EndChange(string outcome)
    {
        var plugin = _plugin;
        _plugin = null;
        if (plugin is null || _reports.Count == 0)
        {
            return;
        }

        var text = $"{plugin} was {outcome}.\n{string.Join("\n", _reports.Select(static r => r.Effect))}";
        var fiber = _reports.Select(static r => r.ScreenFiber).FirstOrDefault(static f => f != 0);
        _reports.Clear();
        Logger.Info(text);
        if (!modal.IsInstalled)
        {
            return;
        }

        modal.CallingScreenFiber = fiber; // holds the page still while the modal is open
        try
        {
            _ = modal.ShowChoice(new ModalChoiceOptions { Text = text, Options = ["OK"] }, _log);
        }
        finally
        {
            modal.CallingScreenFiber = 0;
        }
    }
}
