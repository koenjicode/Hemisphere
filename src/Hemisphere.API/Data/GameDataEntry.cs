namespace Hemisphere.Data;

/// <summary>What <see cref="Fighter"/> and <see cref="Stage"/> have in common. There is one object per fighter or stage,
/// shared by all plugins, so <c>==</c> compares them.</summary>
public abstract class GameDataEntry
{
    private readonly Func<string> _name;

    private protected GameDataEntry(int id, string code, string dataCode, Func<string> name)
    {
        Id = id;
        Code = code;
        DataCode = dataCode;
        _name = name;
    }

    /// <summary>The number the game uses for it, such as 6 for Jin.</summary>
    public int Id { get; }

    /// <summary>The game's internal name, such as <c>ANT</c> for Jin or <c>Arena</c> for a stage. The key to look it up by.</summary>
    public string Code { get; }

    /// <summary>Its entry in the game's data files, such as <c>chr_0006</c> or <c>stg_0100</c>. The number in it is not
    /// <see cref="Id"/>.</summary>
    public string DataCode { get; }

    /// <summary>The name in the player's language, or <see cref="Code"/> when the game has none (story-only fighters).</summary>
    /// <remarks>Read from the game on the game thread. Other threads get the name that was read last, or
    /// <see cref="Code"/> if it never was.</remarks>
    public string Name => _name();

    /// <summary><see cref="Code"/>.</summary>
    public override string ToString() => Code;
}
