using Hemisphere.Data;
using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>Hemisphere's own hooks on the game loop. They feed <see cref="Framework"/>.</summary>
internal sealed class EngineHooks(Framework.Framework framework, GameAddresses addresses)
{
    [Function(CallingConventions.Microsoft)]
    public delegate void EngineLoopTick(nint engineLoop);

    // bool arrives in CL; take it as a byte so the delegate stays blittable.
    [Function(CallingConventions.Microsoft)]
    public delegate void BattleUpdateFrame(byte flag, float stepTime);

    private Hook<EngineLoopTick>? _tick;
    private Hook<BattleUpdateFrame>? _battle;

    public bool TickInstalled => _tick?.IsEnabled == true;

    /// <param name="battle">False to hook only the engine tick, as on a game build Hemisphere doesn't support.</param>
    public void Install(bool battle = true)
    {
        if (addresses.TryGet(GameAddress.EngineLoopTick, out var tick))
        {
            _tick = new Hook<EngineLoopTick>(tick, OnTick);
            _tick.Enable();
            Logger.Debug("Engine tick hook installed.");
        }
        else
        {
            Logger.Warning("No engine tick hook: plugin Update events and game-thread dispatch will not run.");
        }

        if (!battle)
        {
            return;
        }

        if (addresses.TryGet(GameAddress.BattleUpdateFrame, out var battleFrame))
        {
            _battle = new Hook<BattleUpdateFrame>(battleFrame, OnBattleFrame);
            _battle.Enable();
            Logger.Debug("Battle frame hook installed.");
        }
        else
        {
            Logger.Warning("No battle frame hook: the battle frame, intro, round and K.O. events of IBattle will not run.");
        }
    }

    private void OnTick(nint engineLoop)
    {
        try
        {
            framework.OnEngineTick();
        }
        catch (Exception ex)
        {
            // Never let an exception unwind into the engine.
            Logger.Error("Engine tick dispatch failed.", ex);
        }

        _tick!.Original(engineLoop);
    }

    private void OnBattleFrame(byte flag, float stepTime)
    {
        var update = new BattleFrameUpdate(flag != 0, stepTime);
        try
        {
            Battle.OnPreBattleFrame(update);
        }
        catch (Exception ex)
        {
            Logger.Error("Pre battle frame dispatch failed.", ex);
        }

        _battle!.Original(flag, stepTime);

        try
        {
            BattleWatcher.Update();
            Battle.OnPostBattleFrame(update);
        }
        catch (Exception ex)
        {
            Logger.Error("Post battle frame dispatch failed.", ex);
        }
    }
}
