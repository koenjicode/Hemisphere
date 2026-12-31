namespace HelloWorld;

/// <summary>Adds an entry to the main menu that says hello. The services (MainMenu, Modal, Log and the others) come with
/// <see cref="HemispherePlugin"/>.</summary>
public sealed class HelloWorldPlugin : HemispherePlugin
{
    protected override void OnLoad()
    {
        Log.Info($"Hello from Hemisphere! Loaded from plugins/{Plugin.InternalName}");

        MainMenu.AddEntry(MainMenuTabId.Offline, "Hello World", SayHello);

        // MainMenuEntryOptions has more settings.
        MainMenu.AddEntry(MainMenuTabId.Offline, new MainMenuEntryOptions
        {
            Label = "Hello Log",
            Description = "Writes a line to Hemisphere.log.",
            OnHovered = () => Log.Info("Hovered the Hello Log menu option."),
            OnTriggered = () => Log.Info("Hello from the menu!"),
        });
    }

    // Type "override" to see the other methods.
    protected override void OnRoundStarted(int round) => Log.Info($"Round {round}, good luck!");

    // Hemisphere removes the menu entries by itself.
    protected override void OnUnload() => Log.Info("Goodbye from Hemisphere...");

    private async Task SayHello()
    {
        await Modal.ShowMessage("Hello World from Hemisphere!");
    }
}
