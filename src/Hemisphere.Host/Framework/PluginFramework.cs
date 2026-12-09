namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IFramework"/>. Handler exceptions are logged against the plugin and swallowed
/// so they never reach the game or other plugins.</summary>
internal sealed class PluginFramework(FrameworkCore core, IPluginLog log) : IFramework, IDisposable
{
    private bool _registered;

    public event Action<FrameworkUpdate>? Update;

    public event Action<BattleFrameUpdate>? BattleFrame;

    public event Action<BattleFrameUpdate>? BattleFrameEnd;

    public bool IsGameThread => core.IsGameThread;

    public Task RunOnGameThread(Action action) => core.RunOnGameThread(action);

    public Task<T> RunOnGameThread<T>(Func<T> func) => core.RunOnGameThread(func);

    public void Register()
    {
        if (!_registered)
        {
            core.Add(this);
            _registered = true;
        }
    }

    public void Dispose()
    {
        if (_registered)
        {
            core.Remove(this);
            _registered = false;
        }

        Update = null;
        BattleFrame = null;
        BattleFrameEnd = null;
    }

    internal void RaiseUpdate(FrameworkUpdate update) => Raise(Update, update, nameof(Update));

    internal void RaiseBattleFrame(BattleFrameUpdate update) => Raise(BattleFrame, update, nameof(BattleFrame));

    internal void RaiseBattleFrameEnd(BattleFrameUpdate update) => Raise(BattleFrameEnd, update, nameof(BattleFrameEnd));

    private void Raise<T>(Action<T>? handlers, T args, string eventName)
    {
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<T>)handler)(args);
            }
            catch (Exception ex)
            {
                log.Error($"{eventName} handler threw.", ex);
            }
        }
    }
}
