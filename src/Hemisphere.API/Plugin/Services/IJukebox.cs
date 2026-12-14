using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>The song list of the game's Jukebox, for choosing a song anywhere in the game.</summary>
/// <example><code>
/// await Jukebox.ShowSongList(new SongListOptions
/// {
///     Selected = Music.Current,
///     OnSelected = Music.Play,
/// });
/// </code></example>
public interface IJukebox : IHemisphereService
{
    /// <summary>Opens the song list. It stays open while the player chooses songs, until they go back.</summary>
    /// <remarks>The screen it was opened from takes no input meanwhile, and the Practice menu hides. The list only changes the
    /// music through <see cref="SongListOptions.OnSelected"/>, and doesn't touch the player's own Jukebox settings. It marks the
    /// song that is playing. Use it on the game thread.</remarks>
    /// <returns>A task that completes once the list has closed. It also closes when the game goes to another screen.</returns>
    /// <exception cref="InvalidOperationException">A list is already open, also one of
    /// <see cref="IQuickSelect"/>, or the game's is not available.</exception>
    Task ShowSongList(SongListOptions options);
}

/// <summary>What <see cref="IJukebox.ShowSongList"/> shows and does.</summary>
public sealed class SongListOptions
{
    /// <summary>The song the cursor starts on. Null or a song that isn't in the Jukebox starts on the first song.</summary>
    public Song? Selected { get; init; }

    /// <summary>Runs on the game thread each time the player chooses a song. Locked songs can't be chosen.</summary>
    public required Action<Song> OnSelected
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    }
}
