namespace Hemisphere.Data;

/// <summary>One of the game's fighters, from <see cref="Plugin.Services.IGameData.Fighters"/>.</summary>
public sealed class Fighter : GameDataEntry
{
    private readonly Func<bool> _isUnlocked;

    internal Fighter(int id, string code, string dataCode, Func<string> name, Func<bool> isUnlocked)
        : base(id, code, dataCode, name)
    {
        _isUnlocked = isUnlocked;
    }

    /// <summary>Whether the player can pick it on character select. False for DLC they don't own, and on game versions where
    /// Hemisphere can't check.</summary>
    /// <remarks>Early in startup it can be false for DLC the player owns.</remarks>
    /// <exception cref="InvalidOperationException">Not used on the game thread.</exception>
    public bool IsUnlocked => _isUnlocked();
}
