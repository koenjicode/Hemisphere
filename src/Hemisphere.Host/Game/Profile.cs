using Hemisphere.Data;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;
using Hemisphere.Utility;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IProfile"/>.</summary>
[ScopedService(typeof(IProfile))]
internal sealed unsafe class Profile : IProfile
{
    // Ranks 0 to 29 are in the first text table, the later ones came with an update.
    private const int FirstUpdatedRank = 30;

    private readonly IPluginLog _log;
    private readonly GameData _gameData;

    [ServiceConstructor]
    public Profile(IPluginLog log, GameData gameData)
    {
        _log = log;
        _gameData = gameData;
        Settings = new PlayerSettings(log);
    }

    public IPlayerSettings Settings { get; }

    public long FightMoney
    {
        get
        {
            if (PlayerProfile.Addresses.GetFightMoney.Value == 0)
            {
                _log.Warning("The player's Fight Money is not available on this game version.");
                return 0;
            }

            return PlayerProfile.GetFightMoney();
        }
    }

    public FighterStats? GetFighterStats(Fighter fighter)
    {
        ArgumentNullException.ThrowIfNull(fighter);
        var data = LocalData();
        if (data == null)
        {
            return null;
        }

        var record = data->GetFighter(fighter.Id);
        if (record == null)
        {
            _log.Warning($"Fighter {fighter.Code} has no play data record.");
            return null;
        }

        return Read(data, fighter, record);
    }

    public FighterStats? GetHighestRankedFighter()
    {
        var data = LocalData();
        if (data == null)
        {
            return null;
        }

        FighterStats? best = null;
        foreach (var fighter in _gameData.Fighters)
        {
            var record = data->GetFighter(fighter.Id);
            if (record == null)
            {
                continue;
            }

            var stats = Read(data, fighter, record);
            if (best is null || stats.HighestRank.Id > best.HighestRank.Id
                || (stats.HighestRank.Id == best.HighestRank.Id && stats.RankedMatch.Battles > best.RankedMatch.Battles))
            {
                best = stats;
            }
        }

        return best is { RankedMatch.Battles: > 0 } || best is { HighestRank.Id: > 0 } ? best : null;
    }

    private PlayerData* LocalData()
    {
        if (PlayerDataList.Addresses.Instance.Value == 0 || ObscuredInt.Addresses.Read.Value == 0)
        {
            _log.Warning("The player's play data is not available on this game version.");
            return null;
        }

        var list = PlayerDataList.Instance();
        return list == null ? null : list->FindLocal();
    }

    private static FighterStats Read(PlayerData* data, Fighter fighter, FighterRecord* record) => new()
    {
        Fighter = fighter,
        Rank = Rank(record->Rank.Read()),
        HighestRank = Rank(record->HighestRank.Read()),
        OfflineRank = Rank(record->OfflineRank.Read()),
        HighestOfflineRank = Rank(record->HighestOfflineRank.Read()),
        RankedMatch = Mode(data, record, (byte*)&record->RankedMatch - (byte*)record, true),
        QuickMatch = Mode(data, record, (byte*)&record->QuickMatch - (byte*)record, true),
        PlayerMatch = Mode(data, record, (byte*)&record->PlayerMatch - (byte*)record, true),
        GroupMatch = Mode(data, record, (byte*)&record->GroupMatch - (byte*)record, true),
        ArcadeBattle = Mode(data, record, (byte*)&record->ArcadeBattle - (byte*)record, false),
        ArcadeQuest = Mode(data, record, (byte*)&record->ArcadeQuest - (byte*)record, false),
    };

    // mode: where the mode's record is in a FighterRecord.
    private static ModeStats Mode(PlayerData* data, FighterRecord* record, long mode, bool hasStreak)
    {
        var own = At(record, mode);
        var battles = Battles(own);
        var wins = own->Wins.Read();

        // The screen's usage rate: this fighter's battles out of all fighters' battles in the mode.
        var all = 0;
        for (var id = 0; id < PlayerData.FighterCount; id++)
        {
            all += Battles(At(data->GetFighter(id), mode));
        }

        return new ModeStats
        {
            Battles = battles,
            Wins = wins,
            WinRate = battles > 0 ? (double)wins / battles : 0,
            LongestWinStreak = hasStreak ? own->LongestWinStreak.Read() : null,
            UsageRate = all > 0 ? (double)battles / all : 0,
        };
    }

    private static ModeRecord* At(FighterRecord* record, long mode) => (ModeRecord*)((byte*)record + mode);

    private static int Battles(ModeRecord* mode) => mode->Wins.Read() + mode->Count2.Read() + mode->Count3.Read();

    private static PlayerRank Rank(int id) => new(id, HemisphereText.Game(id < FirstUpdatedRank
        ? $"TEXT_000_UI_DAN_RANK_{id:000}"
        : $"TEXT_200_UI_DAN_RANK_{id:000}", $"Rank {id}"));
}
