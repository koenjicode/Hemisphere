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
    [PluginService] private IGameModes GameModes { get; set; } = null!;
    [PluginService] private IUnlocks Unlocks { get; set; } = null!;

    private IMainMenuEntry? _menuEntry;

    public string Name => "Super Survival";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        var mode = new SuperSurvivalMode(Unlocks, Log);
        _menuEntry = MainMenu.AddEntry(MainMenuId.Offline, new MainMenuEntryOptions
        {
            Label = "Super Survival Mode",
            Description = "Fight a relentless wave of ghosts and CPUs until your very last breath.",
            ShowNewIcon = true,
        });
        _menuEntry.OnTriggered += () => _ = GameModes.Start(mode);
    }

    public void Dispose() => _menuEntry?.Dispose();
}
