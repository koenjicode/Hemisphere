namespace Hemisphere.Data;

/// <summary>A group of music in the Jukebox, such as Tekken 7. There is one object per series, so <c>==</c> compares them.</summary>
public sealed class BGMSeries
{
    private readonly Func<string> _name;

    internal BGMSeries(string code, Func<string> name)
    {
        Code = code;
        _name = name;
    }

    /// <summary>The game's short name for it, such as <c>TK7</c>, <c>TTT2</c> or <c>TKR</c>.</summary>
    public string Code { get; }

    /// <summary>The name in the player's language. Read like <see cref="GameDataEntry.Name"/>.</summary>
    public string Name => _name();

    /// <summary><see cref="Code"/>.</summary>
    public override string ToString() => Code;
}
