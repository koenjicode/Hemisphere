using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>The game's music (BGM) and menu sounds. Use it on the game thread.</summary>
/// <example><code>
/// Audio.BGMStarted += bgm => Log.Info($"Now playing {bgm.Name}.");
/// Audio.PlayBGM(Audio.BGMs["T7_bgm_01"]);
/// Audio.PlaySound(MenuSound.Decide);
/// </code></example>
public interface IAudio : IHemisphereService
{
    /// <summary>All of the game's music, read from its own data: first the Jukebox's in its order, then the rest.
    /// Looked up by code, such as <c>T7_bgm_01</c>.</summary>
    GameDataList<BGM> BGMs { get; }

    /// <summary>The BGM that plays now. Null when no music plays.</summary>
    BGM? CurrentBGM { get; }

    /// <summary>A BGM started playing, by the game's choice or a plugin's. Raised on the game thread, on the first frame after
    /// it started.</summary>
    /// <remarks>Not raised when the game asks for the BGM that is already playing, as it can do for a new round.</remarks>
    event Action<BGM>? BGMStarted;

    /// <summary>Plays a BGM in place of the one that plays now, also one the player hasn't unlocked
    /// (<see cref="BGM.IsUnlocked"/>).</summary>
    /// <remarks>The game can still change the music, such as on the next screen. To keep a BGM, play it again from
    /// <see cref="BGMStarted"/>.</remarks>
    void PlayBGM(BGM bgm);

    /// <summary>Stops the music. The game can start new music later, such as on the next screen.</summary>
    void StopBGM();

    /// <summary>Pauses the music until <see cref="ResumeBGM"/>. <see cref="CurrentBGM"/> stays, and a BGM that starts
    /// meanwhile is paused too.</summary>
    /// <remarks>When more than one plugin has paused the music, it goes on once all of them have resumed it or
    /// unloaded.</remarks>
    /// <returns>False when the music can't be paused on this game version.</returns>
    bool PauseBGM();

    /// <summary>Goes on with the music from where <see cref="PauseBGM"/> paused it. Does nothing when this plugin has not
    /// paused it. Use it on the game thread.</summary>
    void ResumeBGM();

    /// <summary>Plays one of the game's menu sounds once, on any screen. The music plays on. Use it on the game
    /// thread.</summary>
    void PlaySound(MenuSound sound);
}
