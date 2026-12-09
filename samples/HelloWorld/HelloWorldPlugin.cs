using Hemisphere;

namespace HelloWorld;

/// <summary>Says hello, then counts battle frames. Shows the two ways to receive services: constructor
/// parameters and <see cref="PluginServiceAttribute"/> properties.</summary>
public sealed class HelloWorldPlugin(IPluginLog log) : IHemispherePlugin
{
    private ulong _battleFrames;

    // Filled by Hemisphere after the constructor, before Initialize.
    [PluginService]
    private IFramework Framework { get; set; } = null!;

    public string Name => "Hello World";

    public void Initialize(IPluginContext context)
    {
        log.Info($"Hello from Hemisphere! Game thread: {Framework.IsGameThread}.");
        log.Info($"Known game addresses: {string.Join(", ", context.Addresses.Names)}");

        Framework.BattleFrame += OnBattleFrame;
    }

    private void OnBattleFrame(BattleFrameUpdate update)
    {
        if (_battleFrames++ == 0)
        {
            log.Info("Hello from Hemisphere inside a battle!");
        }
    }

    public void Dispose()
    {
        // Optional: Hemisphere removes this plugin's handlers when it unloads anyway.
        Framework.BattleFrame -= OnBattleFrame;
        log.Info("Goodbye from Hemisphere...");
    }
}
