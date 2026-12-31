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

    /// <summary>Whether the player can pick it on stage select. False for DLC they don't own, and on game versions where
    /// Hemisphere can't check.</summary>
    /// <remarks>Early in startup it can be false for DLC the player owns.</remarks>
    /// <exception cref="InvalidOperationException">Not used on the game thread.</exception>
    public bool IsUnlocked => _isUnlocked();
}
