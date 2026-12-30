namespace PluginNamespaceName;

/// <summary>The plugin. Hemisphere creates it and calls <see cref="OnLoad"/>. The services (MainMenu, Modal, Log and the others)
/// come with <see cref="HemispherePlugin"/>.</summary>
// To start later, once the game is further along, add for example [LoadWhen(GameState.MainMenuReached)].
public sealed class PluginClassName : HemispherePlugin
{
    // Runs once, when the plugin starts. Type "override" in this class to see the other methods, such as OnUpdate.
    protected override void OnLoad()
    {
        Log.Info($"{Plugin.Name} loaded.");

        MainMenu.AddEntry(MainMenuTabId.Offline, new MainMenuEntryOptions
        {
            Label = "MyHemispherePlugin",
            Description = "Added by the MyHemispherePlugin plugin.",
            OnTriggered = ShowHello,
        });
    }

    // Runs when the plugin is turned off or reloaded. Hemisphere removes the menu entry by itself.
    protected override void OnUnload()
    {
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
}
