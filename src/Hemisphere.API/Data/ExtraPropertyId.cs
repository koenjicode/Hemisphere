namespace Hemisphere.Data;

/// <summary>Moveset extra property IDs for <see cref="Plugin.Services.ModeContext.ApplyExtraProperty"/>. Only IDs checked
/// against the game's code are listed; any other ID can be passed as a number.</summary>
/// <remarks>The community moveset sheet lists the rest:
/// https://docs.google.com/spreadsheets/d/1DBkC-HfqD0KWQNeOTKjJWmPxdbEuCcGZxkPxQpsLkOY (tab Extra Move Properties).</remarks>
public static class ExtraPropertyId
{
    /// <summary>Damages the fighter's opponent by the value. Read by the game from the opponent's side on the next frame.
    /// Found in the game's code, not in the sheet.</summary>
    public const int DamageOpponent = 0x8086;

    /// <summary>Damages the fighter by the value (permanent health). Applied on the next frame.</summary>
    public const int SelfDamage = 0x8087;

    /// <summary>Heals the fighter by the value (permanent health). Applied on the next frame.</summary>
    public const int Heal = 0x8088;

    /// <summary>Removes the value from the fighter's recoverable (grey) health.</summary>
    public const int RemoveRecoverableHealth = 0x8386;

    /// <summary>Removes the value from the opponent's recoverable (grey) health.</summary>
    public const int RemoveOpponentRecoverableHealth = 0x8387;

    /// <summary>Adds the value to the fighter's stock level (negative subtracts); it never goes below 0 and has
    /// fighter-specific ceilings.</summary>
    public const int AddStocks = 0x83EE;

    /// <summary>Heihachi's Warrior Instinct: value 1 turns it on, 0 turns it off.</summary>
    public const int WarriorInstinct = 0x83F9;

    /// <summary>Puts the fighter in the weakened state (Anna's Fragile): value 1 applies it, 0 removes it. The game also removes
    /// it when the weakened fighter lands a hit.</summary>
    public const int Weaken = 0x8405;
}
