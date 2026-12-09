using Hemisphere;

namespace HelloWorld;

/// <summary>Logs a heartbeat every 600 engine frames and counts battle frames.</summary>
public sealed class HelloWorldPlugin : IHemispherePlugin
{
    private IPluginContext? _context;
    private ulong _battleFrames;

    public string Name => "Hello World";

    public void Initialize(IPluginContext context)
    {
        _context = context;
        context.Log.Info($"Hello from Hemisphere! Game thread: {context.Framework.IsGameThread}.");
        context.Log.Info($"Known game addresses: {string.Join(", ", context.Addresses.Names)}");

        context.Framework.Update += OnUpdate;
        context.Framework.BattleFrame += OnBattleFrame;
    }

    private void OnUpdate(FrameworkUpdate update)
    {
        if (update.FrameCount % 600 == 0)
        {
            _context!.Log.Info($"Engine frame {update.FrameCount} (last frame took {update.DeltaTime.TotalMilliseconds:F2} ms), battle frames so far: {_battleFrames}.");
        }
    }

    private void OnBattleFrame(BattleFrameUpdate update)
    {
        if (_battleFrames++ == 0)
        {
            _context!.Log.Info($"First battle frame (flag={update.Flag}, step={update.StepTime}).");
        }
    }

    public void Dispose()
    {
        if (_context is not null)
        {
            _context.Framework.Update -= OnUpdate;
            _context.Framework.BattleFrame -= OnBattleFrame;
            _context.Log.Info("Goodbye.");
        }
    }
}
