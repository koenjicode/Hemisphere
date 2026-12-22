namespace Hemisphere.Data;

/// <summary>A piece of the game's music (background music, as the game calls it), from
/// <see cref="Plugin.Services.IAudio.BGMs"/>.</summary>
/// <remarks>Its <see cref="GameDataEntry.Code"/> is the name the game's sound data has for it, such as <c>T7_bgm_01</c>. The
/// final round version of a stage's music has a code of its own, ending in <c>_FinalRound</c>.
/// <see cref="GameDataEntry.DataCode"/> is the same as the code.</remarks>
public sealed class BGM : GameDataEntry
{
    private readonly Func<bool> _isUnlocked;

    internal BGM(int id, string code, BGMSeries? series, Func<string> name, Func<bool> isUnlocked)
        : base(id, code, code, name)
    {
        Series = series;
        _isUnlocked = isUnlocked;
    }

    /// <summary>The game of the series it is from, as the Jukebox groups its music. Null for music the Jukebox doesn't have, such
    /// as the music of the menus; <see cref="GameDataEntry.Name"/> is then the code.</summary>
    public BGMSeries? Series { get; }

    /// <summary>Whether the player can choose it in the Jukebox. True for music the Jukebox doesn't have. Use it on the game
    /// thread.</summary>
    public bool IsUnlocked => _isUnlocked();
}
