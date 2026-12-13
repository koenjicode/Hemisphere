using System.Collections;
using Hemisphere.Data;
using Hemisphere.Host.Hooking;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Match;

namespace Hemisphere.Host.Framework;

/// <summary>The fighters behind <see cref="IBattle.Players"/> and <see cref="IBattle.LocalPlayer"/>. Nothing is cached: each
/// read looks the fighter up in the game again. Game thread only.</summary>
internal sealed unsafe class BattlePlayers : IReadOnlyList<BattlePlayer?>
{
    private readonly Framework _framework;
    private readonly GameFlowHooks _flow;
    private readonly IGameData _gameData;
    private readonly Entry[] _entries;

    public BattlePlayers(Framework framework, GameFlowHooks flow, IGameData gameData)
    {
        _framework = framework;
        _flow = flow;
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

    /// <summary>The fighter the local player controls, or null.</summary>
    public BattlePlayer? Local
    {
        get
        {
            ThrowIfNotGameThread();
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
        ThrowIfNotGameThread();

        // The screens between battles, in case the game still has the last battle's fighters there. Not the loading screen:
        // the first intro starts a few frames before the game leaves it.
        if (_flow.CurrentScreen is GameScreen.Title or GameScreen.MainMenu or GameScreen.SideSelect
            or GameScreen.CharacterSelect or GameScreen.StageSelect)
        {
            return null;
        }

        var players = PlayerManager.Instance();
        return players == null ? null : players->GetPlayer(index);
    }

    private void ThrowIfNotGameThread()
    {
        if (_framework.HasGameThread && !_framework.IsGameThread)
        {
            throw new InvalidOperationException(
                "The fighters of a battle can only be read on the game thread. Use IFramework.RunOnGameThread.");
        }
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

        public override BattlePlayer? Opponent => owner[1 - index];

        public override nint Address => (nint)owner.Find(index);
    }
}
