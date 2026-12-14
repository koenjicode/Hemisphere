namespace Hemisphere.Data;

/// <summary>A piece of the game's music, from <see cref="Plugin.Services.IMusic.Songs"/>.</summary>
/// <remarks>Its <see cref="GameDataEntry.Code"/> is the name the game's sound data has for it, such as <c>T7_bgm_01</c>. The
/// final round version of a stage's music has a code of its own, ending in <c>_FinalRound</c>.
/// <see cref="GameDataEntry.DataCode"/> is the same as the code.</remarks>
public sealed class Song : GameDataEntry
{
    private readonly Func<bool> _isUnlocked;

    internal Song(int id, string code, string nameTextId, SongSeries? series, Func<string> name, Func<bool> isUnlocked)
        : base(id, code, code, name)
    {
        NameTextId = nameTextId;
        Series = series;
        _isUnlocked = isUnlocked;
    }

    /// <summary>The game of the series it is from, as the Jukebox groups its songs. Null for music the Jukebox doesn't have, such
    /// as the music of the menus; <see cref="GameDataEntry.Name"/> is then the code.</summary>
    public SongSeries? Series { get; }

    /// <summary>Whether the player can choose it in the Jukebox. True for music the Jukebox doesn't have. Use it on the game
    /// thread.</summary>
    public bool IsUnlocked => _isUnlocked();

    internal string NameTextId { get; }
}
