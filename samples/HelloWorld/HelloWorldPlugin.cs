using Hemisphere;
using Hemisphere.IoC;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace HelloWorld;

/// <summary>Says hello, then counts battle frames. Services arrive through <see cref="PluginServiceAttribute"/>
/// properties, filled by Hemisphere before <see cref="Initialize"/>.</summary>
public sealed class HelloWorldPlugin : IHemispherePlugin
{
    [PluginService] private IPluginLog Log { get; set; } = null!;
    [PluginService] private IMainMenu MainMenu { get; set; } = null!;
    [PluginService] private IModalGui Modal { get; set; } = null!;
    
    private IMainMenuEntry? _menuEntry;

    public string Name => "Hello World";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        Log.Info($"Hello from Hemisphere! Loaded from plugins/{pluginInterface.InternalName}");
        
        // This adds a menu entry, we can use the game's pre-existing tabs or specify our own.
        _menuEntry = MainMenu.AddEntry(MainMenuTabId.Offline, new MainMenuEntryOptions
        {
            Label = "Hello World",
            Description = "Added by the Hello World plugin.",
            ShowNewIcon = false,
            OnHovered = () => Log.Info("Hovered Hello World menu option."),
            OnTriggered = AskFromMenu,
        });
    }

    // Picking the menu entry asks a question in the game's own choice modal.
    private async void AskFromMenu()
    {
        try
        {
            var choice = await Modal.ShowChoice(new ModalChoiceOptions
            {
                Text = "Hello World from Hemisphere! Are you enjoying your plugins?",
                Options = ["Close"],
            });

            Log.Info(choice switch
            {
                0 => "Modal choice closed!",
                _ => "No answer, maybe next time.",
            });
        }
        catch (Exception ex)
        {
            Log.Error("The hello modal failed.", ex);
        }
    }

    public void Dispose()
    {
        _menuEntry?.Dispose();
        Log.Info("Goodbye from Hemisphere...");
    }
}
