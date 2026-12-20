using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>The game's music: what is playing, and playing something else.</summary>
/// <example><code>
/// Music.OnSongStarted += song => Log.Info($"Now playing {song.Name}.");
/// Music.Play(Music.Songs["T7_bgm_01"]);
/// </code></example>
public interface IMusic : IHemisphereService
{
    /// <summary>Removes every handler this plugin added to this service's events. The events keep working, so handlers
    /// can be added again afterwards.</summary>
    void UnbindAll();

    /// <summary>All of the game's music, read from its own data: first the songs of the Jukebox in its order, then the rest.
    /// Looked up by code, such as <c>T7_bgm_01</c>.</summary>
    GameDataList<Song> Songs { get; }

    /// <summary>The song that plays now. Null when no music plays.</summary>
    Song? Current { get; }

    /// <summary>A song started playing: the game's choice or a plugin's, anywhere in the game. Raised on the game thread, on the
    /// first frame after it started.</summary>
    /// <remarks>Not raised when the game asks for the song that is already playing, as it can do for a new round. A song that
    /// starts again after the music had stopped is raised again.</remarks>
    event Action<Song>? OnSongStarted;

    /// <summary>Plays a song and keeps it: when the game would change the music, this song plays on. The game can still stop
    /// the music; the song comes back when the game next starts some.</summary>
    /// <remarks>Lasts until <see cref="Release"/>, until another song is played, or until the plugin unloads. The last plugin to
    /// play a song has the music. Locked songs play too: check <see cref="Song.IsUnlocked"/>. Use it on the game thread.</remarks>
    void Play(Song song);

    /// <summary>Gives the music back to the game, which goes on with the song it last asked for. Does nothing when the music is not
    /// this plugin's. Use it on the game thread.</summary>
    void Release();
}
