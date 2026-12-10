using Hemisphere;
using Hemisphere.IoC;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace HelloWorld;

/// <summary>Says hello, then counts battle frames. Services arrive through <see cref="PluginServiceAttribute"/>
/// properties, filled by Hemisphere before <see cref="Initialize"/>.</summary>
public sealed class HelloWorldPlugin : IHemispherePlugin
{
    private ulong _battleFrames;

    [PluginService] private IPluginLog Log { get; set; } = null!;
    [PluginService] private IBattle Battle { get; set; } = null!;
    [PluginService] private IGameAddresses Addresses { get; set; } = null!;

    public string Name => "Hello World";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        Log.Info($"Hello from Hemisphere! Loaded from plugins/{pluginInterface.InternalName}");
        Log.Info($"Known game addresses: {string.Join(", ", Addresses.Names)}");

        Battle.PreBattleFrame += OnPreBattleFrame;
    }

    private void OnPreBattleFrame(BattleFrameUpdate update)
    {
        if (_battleFrames++ == 0)
        {
            Log.Info("Hello from Hemisphere inside a battle!");
        }
    }

    public void Dispose()
    {
        // Unregister related actions.
        Battle.PreBattleFrame -= OnPreBattleFrame;
        
        Log.Info("Goodbye from Hemisphere...");
    }
}
