namespace Hemisphere.Data;

/// <summary>One of the game's stages, from <see cref="Plugin.Services.IGameData.Stages"/>.</summary>
public sealed class Stage : GameDataEntry
{
    internal Stage(int id, string code, string dataCode, Func<string> name)
        : base(id, code, dataCode, name)
    {
    }
}
