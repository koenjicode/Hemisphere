using Hemisphere;
using Hemisphere.IoC;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace SuperSurvival;

/// <summary>Adds Super Survival to the Offline tab of the main menu.</summary>
public sealed class SuperSurvivalPlugin : IHemispherePlugin
{
    [PluginService] private IPluginLog Log { get; set; } = null!;
    [PluginService] private IMainMenu MainMenu { get; set; } = null!;
    [PluginService] private ICustomGameModes CustomGameModes { get; set; } = null!;
    [PluginService] private IUnlocks Unlocks { get; set; } = null!;
    [PluginService] private IModalGui Modal { get; set; } = null!;

    private IMainMenuEntry? _menuEntry;

    public string Name => "Super Survival";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        var survivalMode = new SuperSurvivalMode(pluginInterface, Unlocks, Modal, Log);
        
        _menuEntry = MainMenu.AddEntry(MainMenuId.Offline, new MainMenuEntryOptions
        {
            Label = "Super Survival Mode",
            Description = "Fight a relentless waves of ghosts and CPUs until the very end.",
            ShowNewIcon = true,
        });
        
        CustomGameModes.OnMatchFinished += survivalMode.OnMatchFinished;
        _menuEntry.OnTriggered += () => _ = CustomGameModes.Start(survivalMode);
    }

    public void Dispose() => _menuEntry?.Dispose();
}
