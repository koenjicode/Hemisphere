using Hemisphere.Host.Plugins;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IPadState"/>. Its event goes through <see cref="ScopedEvent{T}"/>, so handler
/// exceptions stay with the plugin and disposing removes every handler it registered.</summary>
[ScopedService(typeof(IPadState))]
internal sealed class PadState : IPadState, IDisposable, IPluginCleanup
{
    public void UnbindAll() => ScopedEvents.ClearAll(this);

    void IPluginCleanup.CleanUp() => UnbindAll();

    private readonly PadReader _reader;
    private readonly ScopedEvent<PadInput> _buttonsPressed;

    [ServiceConstructor]
    public PadState(PadReader reader, IPluginLog log)
    {
        _reader = reader;
        _buttonsPressed = new(h => reader.ButtonsPressed += h, h => reader.ButtonsPressed -= h, nameof(ButtonsPressed), log);
        if (!reader.IsInstalled)
        {
            log.Warning("The pad state is not available on this game version; IPadState will stay empty.");
        }
    }

    public PadInput Current => _reader.Current;

    public PadButtons Decide => _reader.Decide;

    public PadButtons Cancel => _reader.Decide == PadButtons.FaceRight ? PadButtons.FaceBottom : PadButtons.FaceRight;

    public event Action<PadInput>? ButtonsPressed
    {
        add => _buttonsPressed.Add(value);
        remove => _buttonsPressed.Remove(value);
    }

    public void Dispose() => _buttonsPressed.Dispose();
}
