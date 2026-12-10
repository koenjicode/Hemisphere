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
    [PluginService] private IMainMenu MainMenu { get; set; } = null!;

    private IMainMenuEntry? _menuEntry;

    public string Name => "Hello World";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        Log.Info($"Hello from Hemisphere! Loaded from plugins/{pluginInterface.InternalName}");
        Log.Info($"Known game addresses: {string.Join(", ", Addresses.Names)}");

        Battle.PreBattleFrame += OnPreBattleFrame;

        _menuEntry = MainMenu.AddEntry(MainMenuId.Story,new MainMenuEntryOptions
        {
            Label = "Hello World",
            Description = "Added by the Hello World plugin.",
            ShowNewIcon = true,
        });
        _menuEntry.OnTriggered += () => Log.Info("Hello from the main menu!");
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
        _menuEntry?.Dispose();

        Log.Info("Goodbye from Hemisphere...");
    }
}
