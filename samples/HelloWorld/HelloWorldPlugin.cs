namespace HelloWorld;

/// <summary>Adds an entry to the main menu that says hello. The services (MainMenu, Modal, Log and the others) come with
/// <see cref="HemispherePlugin"/>, and so do the methods to override.</summary>
public sealed class HelloWorldPlugin : HemispherePlugin
{
    // Runs once, when the plugin starts.
    protected override void OnLoad()
    {
        Log.Info($"Hello from Hemisphere! Loaded from plugins/{Plugin.InternalName}");

        // This adds a menu entry, we can use the game's pre-existing tabs or specify our own.
        MainMenu.AddEntry(MainMenuTabId.Offline, "Hello World", SayHello);

        // The same with more settings. MainMenuEntryOptions has them all.
        MainMenu.AddEntry(MainMenuTabId.Offline, new MainMenuEntryOptions
        {
            Label = "Hello Log",
            Description = "Writes a line to Hemisphere.log.",
            OnHovered = () => Log.Info("Hovered the Hello Log menu option."),
            OnTriggered = () => Log.Info("Hello from the menu!"),
        });
    }

    // Runs in every battle, when a round is set up, before "Fight". Type "override" to see the other methods.
    protected override void OnRoundStarted(int round) => Log.Info($"Round {round}, good luck!");

    // Hemisphere removes the menu entries by itself, so there is nothing else to do here.
    protected override void OnUnload() => Log.Info("Goodbye from Hemisphere...");

    // Shows a message in the game's own modal, and goes on once the player has closed it. If something fails here, Hemisphere
    // writes the error to the log.
    private async Task SayHello()
    {
        await Modal.ShowMessage("Hello World from Hemisphere!");
    }
}
