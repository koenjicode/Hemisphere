namespace Hemisphere.Data;

/// <summary>One of the game's stages, from <see cref="Plugin.Services.IGameData.Stages"/>.</summary>
public sealed class Stage : GameDataEntry
{
    private readonly Func<bool> _isUnlocked;

    internal Stage(int id, string code, string dataCode, Func<string> name, Func<bool> isUnlocked)
        : base(id, code, dataCode, name)
    {
        _isUnlocked = isUnlocked;
    }

    /// <summary>Whether stage select lets the player pick it. False for DLC they don't own, and on game versions Hemisphere
    /// can't check it on.</summary>
    /// <remarks>Asks the game each time. Early in startup it can be false for DLC the player owns, because the game has not
    /// finished checking yet.</remarks>
    /// <exception cref="InvalidOperationException">Not used on the game thread.</exception>
    public bool IsUnlocked => _isUnlocked();
}
