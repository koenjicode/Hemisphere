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
    [PluginService] private IModalGui Modal { get; set; } = null!;
    [PluginService] private IGameFlow GameFlow { get; set; } = null!;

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

        // Sub options: choosing "Hello World" opens a sub menu with these two.
        var choiceTest = _menuEntry.AddSubEntry(new MainMenuEntryOptions
        {
            Label = "Choice Modal Test",
            Description = "Asks a question in the game's choice modal.",
        });
        choiceTest.OnTriggered += AskFromMenu;

        var helpTest = _menuEntry.AddSubEntry(new MainMenuEntryOptions
        {
            Label = "Help Modal Test",
            Description = "Shows one of training mode's help pages.",
        });
        helpTest.OnTriggered += ShowHelpFromMenu;

        var customHelpTest = _menuEntry.AddSubEntry(new MainMenuEntryOptions
        {
            Label = "Custom Help Modal Test",
            Description = "Shows a help modal made by this plugin.",
        });
        customHelpTest.OnTriggered += ShowCustomHelpFromMenu;
        
        var charSelect = _menuEntry.AddSubEntry(new MainMenuEntryOptions
        {
            Label = "Jump to Character Select",
            Description = "Jumps directly to the character select with specific parameters disabled.",
        });
        charSelect.OnTriggered += () => GameFlow.OpenCharacterSelect(new()
        {
            Type = VersusType.PlayerVsCpu, 
            DisableSideSelect = true, 
            PreferredSide = PlayerSide.P2,
        });
        
        var randomBattleTest = _menuEntry.AddSubEntry(new MainMenuEntryOptions
        {
            Label = "Random Battle",
            Description = "Creates a random match based on",
        });
        randomBattleTest.OnTriggered += () => GameFlow.CreateBattle(new ()
        {
            Mode = GameMode.Versus,
            Type =  VersusType.PlayerVsCpu,
            Player1 = new BattleFighter
            {
                FighterId = FighterId.Jin,
            },
            Player2 = new BattleFighter
            {
                FighterId = FighterId.Kazuya,
            },
            StageId = StageId.ColiseumOfFate,
        });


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

    // Picking the menu entry asks a question in the game's own choice modal.
    private async void AskFromMenu()
    {
        try
        {
            var choice = await Modal.ShowChoice(new ModalChoiceOptions
            {
                Text = "Hello from Hemisphere! Are you enjoying your plugins?",
                Options = ["Yes", "No"],
            });

            Log.Info(choice switch
            {
                0 => "Glad to hear it!",
                1 => "We'll keep working on it.",
                _ => "No answer, maybe next time.",
            });
        }
        catch (Exception ex)
        {
            Log.Error("The hello modal failed.", ex);
        }
    }

    private async void ShowHelpFromMenu()
    {
        try
        {
            await Modal.ShowHelp("practice_help_01");
            Log.Info("The help modal was closed.");
        }
        catch (Exception ex)
        {
            Log.Error("The help modal failed.", ex);
        }
    }

    private static readonly HelpModal HelloHelp = new("Hello World Help",
    [
        new HelpModalPage("This help modal was made by the Hello World plugin. Move left or right to change pages."),
        new HelpModalPage("This page has its own header instead of the modal's name.")
        {
            Header = "A Different Header",
        },
        new HelpModalPage("This page shows one of the game's own textures above its text.")
        {
            Image = "/Game/UI/Rep_Texture/BP_BG/T_UI_BP_BG_0000",
        },
    ]);

    private async void ShowCustomHelpFromMenu()
    {
        try
        {
            await Modal.ShowHelp(HelloHelp);
            Log.Info("The custom help modal was closed.");
        }
        catch (Exception ex)
        {
            Log.Error("The custom help modal failed.", ex);
        }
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
