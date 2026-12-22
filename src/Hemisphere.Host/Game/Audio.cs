using Hemisphere.Data;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IAudio"/>, over the host-wide <see cref="MusicPlayer"/>. Disposing it resumes the music
/// the plugin has paused.</summary>
[ScopedService(typeof(IAudio))]
internal sealed class Audio : IAudio, IDisposable
{
    private readonly MusicPlayer _player;
    private readonly Framework _framework;
    private readonly ScopedEvent<BGM> _bgmStarted;

    [ServiceConstructor]
    public Audio(MusicPlayer player, Framework framework, IPluginLog log)
    {
        _player = player;
        _framework = framework;
        _bgmStarted = new(h => player.BGMStarted += h, h => player.BGMStarted -= h, nameof(OnBGMStarted), log);
    }

    public GameDataList<BGM> BGMs => _player.BGMs;

    public BGM? CurrentBGM => _player.Current;

    public event Action<BGM>? OnBGMStarted
    {
        add => _bgmStarted.Add(value);
        remove => _bgmStarted.Remove(value);
    }

    public void PlayBGM(BGM bgm)
    {
        ArgumentNullException.ThrowIfNull(bgm);
        RequireGameThread("The music can only be changed");
        MusicPlayer.Play(bgm);
    }

    public void StopBGM()
    {
        RequireGameThread("The music can only be changed");
        MusicPlayer.Stop();
    }

    public bool PauseBGM()
    {
        RequireGameThread("The music can only be paused");
        return _player.Pause(this);
    }

    public void ResumeBGM()
    {
        RequireGameThread("The music can only be resumed");
        _player.Resume(this);
    }

    public void PlaySound(MenuSound sound)
    {
        RequireGameThread("Sounds can only be played");
        MusicPlayer.PlaySoundEffect((int)sound);
    }

    public void Dispose()
    {
        _bgmStarted.Dispose();
        _ = _framework.RunOnGameThread(() => _player.Resume(this));
    }

    private void RequireGameThread(string what)
    {
        if (!_framework.IsGameThread)
        {
            throw new InvalidOperationException($"{what} on the game thread. Use IFramework.RunOnGameThread.");
        }
    }
}
