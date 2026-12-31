using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using PolarisStructs.Tekken.Battle;

namespace Hemisphere.Host.Framework;

/// <summary>Pauses the battle for plugins and modals. The game has one pause flag that every menu switches on and off, so
/// while anyone here holds the pause, the game's own changes to it are only remembered. Game thread only.</summary>
internal sealed unsafe class BattlePause(Framework framework, BattleState state, PadReader pads)
{
    private const byte MenuBit = 1; // GamePauseFlags.Menu

    private delegate void SetPauseFlagFn(GameContext* context, byte bit, byte isPaused);

    private readonly HashSet<object> _owners = new(ReferenceEqualityComparer.Instance);
    private Hook<SetPauseFlagFn>? _hook;

    // What the game itself wants while there are owners.
    private bool _isPausedByGame;
    private bool _isInputBlockedByGame;

    public void Install()
    {
        var address = GameContext.Addresses.SetPauseFlag.Value;
        if (address == 0)
        {
            Logger.Warning("No pause function on this game version: plugins can't pause the battle.");
            return;
        }

        _hook = new Hook<SetPauseFlagFn>((nint)address, OnSetPauseFlag);
        _hook.Enable();
        framework.Update += _ => Update();
    }

    /// <summary>Pauses the battle until <paramref name="owner"/> releases it, or the battle ends.</summary>
    /// <returns>Null, or why it could not.</returns>
    public string? Pause(object owner)
    {
        var context = GameContext.Instance();
        var problem = state.Mode is null || context == null ? "no battle is running"
            : state.IsOnline ? "online matches can't be paused"
            : _hook is null ? "it is not available on this game version"
            : null;
        if (problem is not null || !_owners.Add(owner) || _owners.Count > 1)
        {
            return problem;
        }

        _isPausedByGame = state.IsPaused;
        _isInputBlockedByGame = pads.IsBattleInputBlocked;
        _hook!.Original(context, MenuBit, 1);
        pads.IsBattleInputBlocked = true;
        return null;
    }

    public void Release(object owner)
    {
        if (_owners.Remove(owner) && _owners.Count == 0)
        {
            Restore();
        }
    }

    /// <summary>For when a battle ends or another starts.</summary>
    public void ReleaseAll()
    {
        if (_owners.Count != 0)
        {
            _owners.Clear();
            Restore();
        }
    }

    private void Restore()
    {
        var context = GameContext.Instance();
        if (context != null && !_isPausedByGame)
        {
            _hook!.Original(context, MenuBit, 0);
        }

        if (!_isInputBlockedByGame)
        {
            pads.IsBattleInputBlocked = false;
        }
    }

    private void Update()
    {
        if (_owners.Count == 0)
        {
            return;
        }

        if (state.IsOnline)
        {
            ReleaseAll();
        }
        else if (!pads.IsBattleInputBlocked)
        {
            // A menu that closed has unblocked it.
            _isInputBlockedByGame = false;
            pads.IsBattleInputBlocked = true;
        }
    }

    private void OnSetPauseFlag(GameContext* context, byte bit, byte isPaused)
    {
        if (bit == MenuBit && _owners.Count != 0)
        {
            _isPausedByGame = isPaused != 0;
            return;
        }

        _hook!.Original(context, bit, isPaused);
    }
}
