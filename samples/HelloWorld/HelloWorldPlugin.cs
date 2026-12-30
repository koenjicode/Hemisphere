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
        MainMenu.AddEntry(MainMenuTabId.Offline, new MainMenuEntryOptions
        {
            Label = "Hello World",
            Description = "Added by the Hello World plugin.",
            ShowNewIcon = false,
            OnHovered = () => Log.Info("Hovered Hello World menu option."),
            OnTriggered = AskFromMenu,
        });
    }

    // Runs in every battle, when the fighters can move. Type "override" to see the other methods.
    protected override void OnRoundStarted(int round) => Log.Info($"Round {round}, good luck!");

    // Hemisphere removes the menu entry by itself, so there is nothing else to do here.
    protected override void OnUnload() => Log.Info("Goodbye from Hemisphere...");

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
}
