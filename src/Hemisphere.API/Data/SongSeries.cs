namespace Hemisphere.Data;

/// <summary>A group of songs in the Jukebox, such as Tekken 7. There is one object per series, so <c>==</c> compares them.</summary>
public sealed class SongSeries
{
    private readonly Func<string> _name;

    internal SongSeries(string code, int row, string nameTextId, string logoTexture, Func<string> name)
    {
        Code = code;
        Row = row;
        NameTextId = nameTextId;
        LogoTexture = logoTexture;
        _name = name;
    }

    /// <summary>The game's short name for it, such as <c>TK7</c>, <c>TTT2</c> or <c>TKR</c>.</summary>
    public string Code { get; }

    /// <summary>The name in the player's language. Read like <see cref="GameDataEntry.Name"/>.</summary>
    public string Name => _name();

    /// <summary>Its row in the game's table.</summary>
    internal int Row { get; }

    internal string NameTextId { get; }

    internal string LogoTexture { get; }

    /// <summary><see cref="Code"/>.</summary>
    public override string ToString() => Code;
}
