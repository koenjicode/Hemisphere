using Hemisphere.Host.Plugins;
using Hemisphere.Data;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IMusic"/>, over the host-wide <see cref="MusicPlayer"/>. Disposing it gives back the music
/// the plugin holds.</summary>
[ScopedService(typeof(IMusic))]
internal sealed class Music : IMusic, IDisposable, IPluginCleanup
{
    public void UnbindAll() => ScopedEvents.ClearAll(this);

    void IPluginCleanup.CleanUp() => UnbindAll();

    private readonly MusicPlayer _player;
    private readonly Framework _framework;
    private readonly ScopedEvent<Song> _songStarted;

    [ServiceConstructor]
    public Music(MusicPlayer player, Framework framework, IPluginLog log)
    {
        _player = player;
        _framework = framework;
        _songStarted = new(h => player.SongStarted += h, h => player.SongStarted -= h, nameof(OnSongStarted), log);
    }

    public GameDataList<Song> Songs => _player.Songs;

    public Song? Current => _player.Current;

    public event Action<Song>? OnSongStarted
    {
        add => _songStarted.Add(value);
        remove => _songStarted.Remove(value);
    }

    public void Play(Song song)
    {
        ArgumentNullException.ThrowIfNull(song);
        RequireGameThread();
        _player.Play(song, this);
    }

    public void Release()
    {
        RequireGameThread();
        _player.Release(this);
    }

    public void Dispose()
    {
        _songStarted.Dispose();
        _ = _framework.RunOnGameThread(() => _player.Release(this));
    }

    private void RequireGameThread()
    {
        if (!_framework.IsGameThread)
        {
            throw new InvalidOperationException("The music can only be changed on the game thread. Use IFramework.RunOnGameThread.");
        }
    }
}
