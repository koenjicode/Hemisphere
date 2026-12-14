namespace Hemisphere.Data;

/// <summary>One of the game's fighters, from <see cref="Plugin.Services.IGameData.Fighters"/>.</summary>
public sealed class Fighter : GameDataEntry
{
    internal Fighter(int id, string code, string dataCode, Func<string> name)
        : base(id, code, dataCode, name)
    {
    }
}
