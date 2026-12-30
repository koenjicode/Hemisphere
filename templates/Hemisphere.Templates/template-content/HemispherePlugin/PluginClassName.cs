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

        MainMenu.AddEntry(MainMenuTabId.Offline, "MyHemispherePlugin", ShowHello);
    }

    // Runs when the plugin is turned off or reloaded. Hemisphere removes the menu entry by itself.
    protected override void OnUnload()
    {
    }

    // Runs when the player chooses the menu entry. Errors in it go to Hemisphere.log.
    private async Task ShowHello()
    {
        await Modal.ShowMessage("Hello from MyHemispherePlugin!");
        Log.Info("The message was closed.");
    }
}
