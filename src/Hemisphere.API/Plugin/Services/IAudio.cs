using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>The game's audio: which music (BGM) is playing, playing something else, and the menu sounds.</summary>
/// <example><code>
/// Audio.OnBGMStarted += bgm => Log.Info($"Now playing {bgm.Name}.");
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

    /// <summary>A BGM started playing: the game's choice or a plugin's, anywhere in the game. Raised on the game thread, on the
    /// first frame after it started.</summary>
    /// <remarks>Not raised when the game asks for the BGM that is already playing, as it can do for a new round. One that
    /// starts again after the music had stopped is raised again.</remarks>
    event Action<BGM>? OnBGMStarted;

    /// <summary>Plays a BGM in place of the one that plays now.</summary>
    /// <remarks>The game goes on choosing its music, so it can change this one, such as on the next screen. To keep a BGM, play
    /// it again from <see cref="OnBGMStarted"/> when another one has started. Locked ones play too: check
    /// <see cref="BGM.IsUnlocked"/>. Use it on the game thread.</remarks>
    void PlayBGM(BGM bgm);

    /// <summary>Stops the music.</summary>
    /// <remarks>The game can start new music later, such as on the next screen. To go on with the music from where it was, use
    /// <see cref="PauseBGM"/>. Use it on the game thread.</remarks>
    void StopBGM();

    /// <summary>Pauses the music, whoever plays it, until <see cref="ResumeBGM"/>. <see cref="CurrentBGM"/> stays, and a BGM that
    /// starts meanwhile is paused too.</summary>
    /// <remarks>When more than one plugin has paused the music, it goes on once all of them have resumed it. A plugin that
    /// unloads resumes it. Use it on the game thread.</remarks>
    /// <returns>False when the music can't be paused on this game version.</returns>
    bool PauseBGM();

    /// <summary>Goes on with the music from where <see cref="PauseBGM"/> paused it. Does nothing when this plugin has not paused
    /// it. Use it on the game thread.</summary>
    void ResumeBGM();

    /// <summary>Plays one of the game's menu sounds once, on any screen. The music plays on. Use it on the game thread.</summary>
    void PlaySound(MenuSound sound);
}

/// <summary>Sounds of the game's menus, for <see cref="IAudio.PlaySound"/> and
/// <see cref="ScreenContext{TResult}.PlaySound"/>.</summary>
public enum MenuSound
{
    /// <summary>The cursor moves.</summary>
    Move = 0x111,

    /// <summary>Something is chosen.</summary>
    Decide = 0x110,

    /// <summary>Going back.</summary>
    Cancel = 0xEF,

    /// <summary>What was chosen can't be used.</summary>
    NotAvailable = 0x2AB0,
}
