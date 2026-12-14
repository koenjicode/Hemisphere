using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IJukebox"/>, over the host-wide <see cref="SongListWindow"/>. Disposing it closes the list
/// the plugin has open.</summary>
[ScopedService(typeof(IJukebox))]
internal sealed class Jukebox : IJukebox, IDisposable
{
    private readonly SongListWindow _window;
    private readonly Framework _framework;
    private readonly IPluginLog _log;
    private readonly CancellationTokenSource _unloaded = new();

    [ServiceConstructor]
    public Jukebox(SongListWindow window, Framework framework, IPluginLog log)
    {
        _window = window;
        _framework = framework;
        _log = log;
    }

    public Task ShowSongList(SongListOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!_framework.IsGameThread)
        {
            throw new InvalidOperationException("The song list can only be opened on the game thread. Use IFramework.RunOnGameThread.");
        }

        return _window.Show(options, _log, _unloaded.Token);
    }

    public void Dispose() => _unloaded.Cancel();
}
