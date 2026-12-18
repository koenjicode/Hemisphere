using System.Collections;
using Hemisphere.Data;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Match;

namespace Hemisphere.Host.Framework;

/// <summary>The fighters behind <see cref="IBattle.Players"/> and <see cref="IBattle.LocalPlayer"/>. Host-wide, so
/// every plugin and event has the same objects. Nothing is cached: each read looks the fighter up in the game again. Game thread only.</summary>
internal sealed unsafe class BattlePlayers : IReadOnlyList<BattlePlayer?>
{
    private readonly BattleState _state;
    private readonly IGameData _gameData;
    private readonly Entry[] _entries;

    public BattlePlayers(BattleState state, IGameData gameData)
    {
        _state = state;
        _gameData = gameData;
        _entries = [new Entry(this, 0), new Entry(this, 1)];
    }

    public int Count => _entries.Length;

    public BattlePlayer? this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _entries.Length);
            return Find(index) == null ? null : _entries[index];
        }
    }

    /// <summary>The fighter on a side, for an event that has the player index. Null when the index is neither side. Unlike the
    /// indexer it does not look whether a battle is running.</summary>
    public BattlePlayer? Get(int index) => (uint)index < (uint)_entries.Length ? _entries[index] : null;

    /// <summary>The fighter the local player controls, or null.</summary>
    public BattlePlayer? Local
    {
        get
        {
            if (!_state.IsBattleScreen)
            {
                return null;
            }

            var settings = MatchSettings.Instance();
            if (settings == null || settings->LocalSide >= _entries.Length)
            {
                return null;
            }

            var player = Find(settings->LocalSide);
            return player == null || player->ControlKind != Player.ControlledByInput ? null : _entries[settings->LocalSide];
        }
    }

    public IEnumerator<BattlePlayer?> GetEnumerator()
    {
        for (var i = 0; i < Count; i++)
        {
            yield return this[i];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private Player* Find(int index)
    {
        if (!_state.IsBattleScreen)
        {
            return null;
        }

        var players = PlayerManager.Instance();
        return players == null ? null : players->GetPlayer(index);
    }

    private sealed class Entry(BattlePlayers owner, int index) : BattlePlayer
    {
        public override int Index => index;

        public override Fighter? Fighter
        {
            get
            {
                var player = owner.Find(index);
                return player != null && owner._gameData.Fighters.TryGetById(player->FighterId, out var fighter) ? fighter : null;
            }
        }

        public override float Health
        {
            get
            {
                var player = owner.Find(index);
                return player == null ? 0 : Math.Max(0, player->Health.FixedValue);
            }
        }

        public override float MaxHealth
        {
            get
            {
                var player = owner.Find(index);
                return player == null ? 0 : player->MaxHealth.FixedValue;
            }
        }

        public override FighterGender Gender
        {
            get
            {
                var player = owner.Find(index);
                if (player == null)
                {
                    return FighterGender.None;
                }

                return FighterTraits.IsFemale(player->FighterId) ? FighterGender.Female
                    : FighterTraits.IsMale(player->FighterId) ? FighterGender.Male
                    : FighterGender.None;
            }
        }

        public override bool IsBig => Check(MovesetRequirement.SelfIsBig);

        public override bool IsBear => Check(MovesetRequirement.SelfIsBear);

        public override BattlePlayer? Opponent => owner[1 - index];

        /// <summary>Asks the game's moveset requirement check about this fighter, with a one-entry requirement.</summary>
        private bool Check(uint requirementId)
        {
            var player = owner.Find(index);
            if (player == null)
            {
                return false;
            }

            var requirement = new MovesetRequirement { Id = requirementId };
            return MovesetRequirement.Check(&requirement, player, player->Opponent);
        }

        public override nint Address => (nint)owner.Find(index);
    }
}
