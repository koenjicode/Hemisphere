using Hemisphere;
using Hemisphere.IoC;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace PluginNamespaceName;

/// <summary>The plugin. Hemisphere finds it because it implements <see cref="IHemispherePlugin"/>, fills the
/// <see cref="PluginServiceAttribute"/> properties, then calls <see cref="Initialize"/>.</summary>
// To start later, once the game is further along, add for example [LoadWhen(GameState.MainMenuReached)].
public sealed class PluginClassName : IHemispherePlugin
{
    [PluginService] private IPluginLog Log { get; set; } = null!;
    [PluginService] private IMainMenu MainMenu { get; set; } = null!;
    [PluginService] private IModalGui Modal { get; set; } = null!;

    private IMainMenuEntry? _menuEntry;

    public string Name => "MyHemispherePlugin";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        Log.Info($"Loaded from {pluginInterface.GetPluginDirectory}.");

        _menuEntry = MainMenu.AddEntry(MainMenuTabId.Offline, new MainMenuEntryOptions
        {
            Label = "MyHemispherePlugin",
            Description = "Added by the MyHemispherePlugin plugin.",
            OnTriggered = ShowHello,
        });
    }

    private async void ShowHello()
    {
        try
        {
            await Modal.ShowChoice(new ModalChoiceOptions
            {
                Text = "Hello from MyHemispherePlugin!",
                Options = ["Close"],
            });
        }
        catch (Exception ex)
        {
            Log.Error("The hello modal failed.", ex);
        }
    }

    public void Dispose()
    {
        // Hemisphere also removes this plugin's hooks and event handlers when it unloads.
        _menuEntry?.Dispose();
    }
}
