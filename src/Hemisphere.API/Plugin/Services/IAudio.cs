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

    /// <summary>Plays a BGM and keeps it: when the game would change the music, this one plays on. The game can still stop
    /// the music; the BGM comes back when the game next starts some.</summary>
    /// <remarks>Lasts until <see cref="ReleaseBGM"/>, until another BGM is played, or until the plugin unloads. The last plugin
    /// to play one has the music. Locked ones play too: check <see cref="BGM.IsUnlocked"/>. Use it on the game thread.</remarks>
    void PlayBGM(BGM bgm);

    /// <summary>Gives the music back to the game, which goes on with the BGM it last asked for. Does nothing when the music is
    /// not this plugin's. Use it on the game thread.</summary>
    void ReleaseBGM();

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
