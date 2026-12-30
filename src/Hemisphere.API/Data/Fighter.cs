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

    /// <summary>Whether character select lets the player pick it. False for DLC they don't own, and on game versions Hemisphere
    /// can't check it on.</summary>
    /// <remarks>Asks the game each time. Early in startup it can be false for DLC the player owns, because the game has not
    /// finished checking yet.</remarks>
    /// <exception cref="InvalidOperationException">Not used on the game thread.</exception>
    public bool IsUnlocked => _isUnlocked();
}
