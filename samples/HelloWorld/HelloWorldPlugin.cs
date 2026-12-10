using Hemisphere;
using Hemisphere.IoC;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace HelloWorld;

/// <summary>Says hello, then counts battle frames. Services arrive through <see cref="PluginServiceAttribute"/>
/// properties, filled by Hemisphere before <see cref="Initialize"/>.</summary>
public sealed class HelloWorldPlugin : IHemispherePlugin
{
    private ulong _battleFrames;

    [PluginService] private IPluginLog Log { get; set; } = null!;
    [PluginService] private IBattle Battle { get; set; } = null!;
    [PluginService] private IGameAddresses Addresses { get; set; } = null!;
    [PluginService] private IMainMenu MainMenu { get; set; } = null!;
    [PluginService] private INavBar NavBar { get; set; } = null!;
    [PluginService] private IPadState Pad { get; set; } = null!;

    private IMainMenuTab? _menuTab;
    private IMainMenuEntry? _menuEntry;
    private IMainMenuEntry? _shortcut;
    private INavBarEntry? _navEntry;

    public string Name => "Hello World";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        Log.Info($"Hello from Hemisphere! Loaded from plugins/{pluginInterface.InternalName}");
        Log.Info($"Known game addresses: {string.Join(", ", Addresses.Names)}");

        Battle.PreBattleFrame += OnPreBattleFrame;

        // Plugins create their own tabs; a tab only shows once it has an entry.
        _menuTab = MainMenu.AddTab("Hemisphere");
        _menuEntry = MainMenu.AddEntry(_menuTab, new MainMenuEntryOptions
        {
            Label = "Hello World",
            Description = "Added by the Hello World plugin.",
            ShowNewIcon = true,
        });
        _menuEntry.OnTriggered += () => Log.Info("Hello from the main menu!");

        // A button in the bar along the bottom of the main menu, just before Quit.
        _shortcut = MainMenu.AddShortcut(new MainMenuEntryOptions
        {
            Label = "Hello",
            Description = "Added by the Hello World plugin.",
        });
        _shortcut.OnTriggered += () => Log.Info("Hello from the bottom bar!");

        // A prompt on the navigation bar, only on the main menu. The bar only draws it; the press is read from the pad.
        _navEntry = NavBar.AddEntry(new NavBarEntryOptions
        {
            Icon = NavBarIcon.View,
            Text = "Hello World",
            ShowWhen = context => context.Screen == NavBarScreen.MainMenu,
        });
        Pad.ButtonsPressed += OnButtonsPressed;
    }

    private void OnButtonsPressed(PadInput input)
    {
        if (input.IsPressed(PadButtons.SpecialLeft) && _navEntry?.IsShown == true)
        {
            Log.Info("Hello from the navigation bar!");
        }
    }

    private void OnPreBattleFrame(BattleFrameUpdate update)
    {
        if (_battleFrames++ == 0)
        {
            Log.Info("Hello from Hemisphere inside a battle!");
        }
    }

    public void Dispose()
    {
        // Unregister related actions.
        Battle.PreBattleFrame -= OnPreBattleFrame;
        Pad.ButtonsPressed -= OnButtonsPressed;
        _menuEntry?.Dispose();
        _shortcut?.Dispose();
        _navEntry?.Dispose();
        _menuTab?.Dispose();

        Log.Info("Goodbye from Hemisphere...");
    }
}
