namespace Hemisphere.Plugin.Services;

/// <summary>The game's fighter IDs, taken from its own ID to character code lookup. The values are the game's, so an
/// ID without a name here can be cast: <c>(FighterId)46</c>.</summary>
public enum FighterId
{
    Paul = 0,
    Law = 1,
    King = 2,
    Yoshimitsu = 3,
    Hwoarang = 4,
    Xiaoyu = 5,
    Jin = 6,
    Bryan = 7,
    Kazuya = 8,
    Steve = 9,
    Jack8 = 10,
    Asuka = 11,
    DevilJin = 12,
    Feng = 13,
    Lili = 14,
    Dragunov = 15,
    Leo = 16,
    Lars = 17,
    Alisa = 18,
    Claudio = 19,
    Shaheen = 20,
    Nina = 21,
    Lee = 22,
    Kuma = 23,
    Panda = 24,
    Zafina = 25,
    Leroy = 26,
    Jun = 27,
    Reina = 28,
    Azucena = 29,
    Victor = 30,
    Raven = 31,
    Azazel = 32,
    Eddy = 33,
    Lidia = 34,
    Heihachi = 35,
    Clive = 36,
    Anna = 37,
    Fahkumram = 38,
    ArmorKing = 39,
    MiaryZo = 40,
    Kunimitsu = 41,
    Bob = 42,
    RogerJr = 43,

    // Not on character select; not tested in a match made with CreateBattle.
    PracticeDummy = 116,
    AngelJin = 117,
    TrueDevilKazuya = 118,
    Jack7 = 119,
    Soldier = 120,
    DevilJinStory = 121,
    TekkenMonk = 122,
    Seiryu = 123,
}

/// <summary>The game's stage IDs, for the stages meant to be played on; the summaries give the game's own stage key.
/// Story versions use other IDs, which can be cast: <c>(StageId)2</c>.</summary>
public enum StageId
{
    /// <summary>Arena. Key <c>Arena</c>.</summary>
    Arena = 0,

    /// <summary>Arena (Underground). Key <c>Arena_Battle1</c>.</summary>
    ArenaUnderground = 1,

    /// <summary>Urban Square (Evening). Key <c>NeoCity</c>.</summary>
    UrbanSquareEvening = 4,

    /// <summary>Urban Square. Key <c>NeoCity_Battle1</c>.</summary>
    UrbanSquare = 5,

    /// <summary>Yakushima. Key <c>Island</c>.</summary>
    Yakushima = 7,

    /// <summary>Coliseum of Fate. Key <c>Colosseum</c>.</summary>
    ColiseumOfFate = 9,

    /// <summary>Rebel Hangar. Key <c>Hangar</c>.</summary>
    RebelHangar = 11,

    /// <summary>Fallen Destiny. Key <c>FinalBattle</c>.</summary>
    FallenDestiny = 13,

    /// <summary>Descent into Subconscious. Key <c>SpiritWorld</c>.</summary>
    DescentIntoSubconscious = 21,

    /// <summary>Sanctum. Key <c>Mountains</c>.</summary>
    Sanctum = 23,

    /// <summary>Into the Stratosphere. Key <c>VolcanicBomb</c>.</summary>
    IntoTheStratosphere = 25,

    /// <summary>Ortiz Farm. Key <c>InTheMist</c>.</summary>
    OrtizFarm = 27,

    /// <summary>Celebration on the Seine. Key <c>River</c>.</summary>
    CelebrationOnTheSeine = 28,

    /// <summary>Secluded Training Ground. Key <c>Garden</c>.</summary>
    SecludedTrainingGround = 29,

    /// <summary>Elegant Palace. Key <c>Penthouse</c>.</summary>
    ElegantPalace = 30,

    /// <summary>Midnight Siege. Key <c>WarZone</c>.</summary>
    MidnightSiege = 31,

    /// <summary>the Tekken Ball beach. Key <c>BeachSide</c>.</summary>
    BeachBall = 32,

    /// <summary>Seaside Resort. Key <c>Sea</c>.</summary>
    SeasideResort = 33,

    /// <summary>Genmaji Temple. Key <c>Shiren</c>.</summary>
    GenmajiTemple = 34,

    /// <summary>Genmaji Temple (Daytime). Key <c>Shiren_Battle1</c>.</summary>
    GenmajiTempleDaytime = 35,

    /// <summary>Phoenix Gate. Key <c>Okm</c>.</summary>
    PhoenixGate = 45,

    /// <summary>PAC-PIXELS. Key <c>Ruins</c>.</summary>
    PacPixels = 46,

    /// <summary>Baobab Horizon. Key <c>Nature</c>.</summary>
    BaobabHorizon = 47,
}
