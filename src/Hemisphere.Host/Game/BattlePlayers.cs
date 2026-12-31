using System.Collections;
using System.Numerics;
using Hemisphere.Data;
using Hemisphere.Host.Logging;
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

    // Tekken units (millimetres) to Unreal's centimetres; the game's own conversion (+2EAD040).
    private const float UnrealScale = 0.1f;

    // Where SetPosition wants each fighter, until the next battle frame.
    private readonly Vector3?[] _moves = new Vector3?[2];

    public BattlePlayers(BattleState state, IGameData gameData)
    {
        _state = state;
        _gameData = gameData;
        _entries = [new Entry(this, 0), new Entry(this, 1)];
        Battle.HostPreBattleFrame += ApplyMoves;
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

    /// <summary>The stage behind <see cref="IBattle.Stage"/>.</summary>
    public Stage? Stage
    {
        get
        {
            var settings = FindSettings();
            return settings != null && _gameData.Stages.TryGetById(settings->StageId, out var stage) ? stage : null;
        }
    }

    /// <summary>Drops the moves that did not run, so that they don't run in the next battle.</summary>
    public void ForgetMoves() => Array.Clear(_moves);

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

    /// <summary>The settings of the running match, or null outside battle.</summary>
    private MatchSettings* FindSettings() =>
        _state.IsBattleScreen && BattleModule.Instance() != null ? MatchSettings.Instance() : null;

    private bool Move(int index, Vector3 position)
    {
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y))
        {
            throw new ArgumentException($"{position} is not a place on the stage.", nameof(position));
        }

        var problem = Find(index) == null ? "no battle is running"
            : _state.IsOnline ? "fighters can't be moved in online matches"
            : Player.Addresses.Place.Value == 0 ? "it is not available on this game version"
            : null;
        if (problem is not null)
        {
            Logger.Warning($"{nameof(BattlePlayer.SetPosition)} did not move {(PlayerSide)index}: {problem}.");
            return false;
        }

        _moves[index] = position;
        return true;
    }

    /// <summary>Runs at the start of a battle frame, inside the game's battle update. Never throws.</summary>
    private void ApplyMoves()
    {
        for (var i = 0; i < _moves.Length; i++)
        {
            if (_moves[i] is not { } position)
            {
                continue;
            }

            _moves[i] = null;
            try
            {
                var player = Find(i);
                if (player != null && !_state.IsOnline)
                {
                    var place = FromUnreal(position);
                    player->Place(&place, player->BaseRotation, player->BaseAngle, player->FloorHeight);
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"Moving {(PlayerSide)i} failed.", ex);
            }
        }
    }

    /// <summary>Unreal's X is the game's Z, its Y the game's X the other way round, and its Z the height.</summary>
    internal static Vector3 ToUnreal(Vector3 floor, float height) =>
        new(floor.Z * UnrealScale, -floor.X * UnrealScale, height * UnrealScale);

    /// <summary>The reverse of <see cref="ToUnreal"/>, without the height.</summary>
    internal static Vector3 FromUnreal(Vector3 position) => new(-position.Y / UnrealScale, 0, position.X / UnrealScale);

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

        public override int RoundsWon
        {
            get
            {
                var player = owner.Find(index);
                var battle = BattleModule.Instance();
                return player == null || battle == null || (uint)player->Side >= (uint)battle->Sides.Length
                    ? 0
                    : battle->Sides[player->Side].RoundsWon;
            }
        }

        public override Vector3 Position
        {
            get
            {
                var player = owner.Find(index);
                return player == null ? Vector3.Zero : ToUnreal(player->BasePosition, player->FloorHeight);
            }
        }

        public override bool SetPosition(Vector3 position) => owner.Move(index, position);

        public override int CostumeType
        {
            get
            {
                var settings = owner.FindSettings();
                if (settings == null)
                {
                    return 0;
                }

                var forced = settings->CostumeOverrides[index];
                return forced >= 0 ? forced : settings->Customizes[index].CostumeType;
            }
        }

        public override int CustomizeSlot
        {
            get
            {
                var settings = owner.FindSettings();
                return settings == null ? -1 : settings->CustomizeSlots[index];
            }
        }

        public override BattlePlayer? Opponent => owner[1 - index];

        public override bool IsMale => Check(MovesetRequirement.SelfIsMale);

        public override bool IsFemale => Check(MovesetRequirement.SelfIsFemale);

        public override bool IsBig => Check(MovesetRequirement.SelfIsBig);

        public override bool IsBear => Check(MovesetRequirement.SelfIsBear);

        private bool Check(uint requirementId)
        {
            var player = owner.Find(index);
            return player != null && player->CheckRequirement(requirementId);
        }

        public override nint Address => (nint)owner.Find(index);
    }
}
