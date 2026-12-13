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
    private IMainMenuEntry? _startEntry;
    private IMainMenuEntry? _continueEntry;

    public string Name => "Super Survival";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        var mode = new SuperSurvivalMode(Unlocks, Log);
        
        _menuEntry = MainMenu.AddEntry(MainMenuId.Offline, new MainMenuEntryOptions
        {
            Label = "Super Survival Mode",
            Description = "This mode lets you play Super Survival mode.",
        });

        _startEntry = _menuEntry.AddSubEntry(new MainMenuEntryOptions
        {
            Label = "New Game",
            Description = "Start a new run, fighting relentless wave of ghosts and CPUs until the very end."
        });
        
        _startEntry.OnTriggered += () => _ = GameModes.Start(mode);
        
        _continueEntry = _menuEntry.AddSubEntry(new MainMenuEntryOptions
        {
            Label = "Continue",
            Description = "Resume a previously suspended survival run.",
            Enabled = false
        });
    }

    public void Dispose() => _menuEntry?.Dispose();
}
