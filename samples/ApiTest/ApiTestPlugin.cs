using System.Numerics;
using Hemisphere.Hooking;
using OnlineMatchKind = PolarisStructs.Tekken.Flow.OnlineMatchKind;

namespace ApiTest;

/// <summary>Adds an "API Test" tab to the main menu, with an entry for each part of the API to try in the game, and entries
/// to the menu of Practice mode. Results go to <c>Hemisphere.log</c>: what can be checked by code is logged as PASS or FAIL,
/// the rest says what happened.</summary>
public sealed class ApiTestPlugin : IHemispherePlugin
{
    private const string LaunchCountKey = "launch-count";
    private const string NewIconSeenKey = "new-icon-seen";

    [PluginService] private IHemispherePluginInterface Plugin { get; set; } = null!;
    [PluginService] private IPluginLog Log { get; set; } = null!;
    [PluginService] private IFramework Framework { get; set; } = null!;
    [PluginService] private IGame Game { get; set; } = null!;
    [PluginService] private IMainMenu MainMenu { get; set; } = null!;
    [PluginService] private IPracticeMenu PracticeMenu { get; set; } = null!;
    [PluginService] private IModalGui Modal { get; set; } = null!;
    [PluginService] private IGameData GameData { get; set; } = null!;
    [PluginService] private IProfile Profile { get; set; } = null!;
    [PluginService] private IAudio Audio { get; set; } = null!;
    [PluginService] private IWidgets Widgets { get; set; } = null!;
    [PluginService] private INavBar NavBar { get; set; } = null!;
    [PluginService] private IBattle Battle { get; set; } = null!;
    [PluginService] private IOptionsMenu OptionsMenu { get; set; } = null!;
    [PluginService] private IGameMemory Memory { get; set; } = null!;

    private ApiTestMode? _mode;
    private IMainMenuTab? _tab;
    private int _battleFrame;
    private IMainMenuEntry? _menuEntry;
    private IMainMenuItem? _hiddenEntry;
    private IPracticeMenuEntry? _hiddenPracticeEntry;
    private BattlePlayer? _lastPlayer;
    private bool _isInBattle;
    private OnlineMatchKind? _onlineKind;
    private bool _wasQueuePaused;
    private int _gameMode;
    private bool _wasPaused;

    public string Name => "API Test";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        // Goes up by one each time the game starts, if keys are really kept.
        var launches = Plugin.GetKey(LaunchCountKey, 0) + 1;
        Plugin.SetKey(LaunchCountKey, launches);
        Log.Info($"Launch number {launches}, counted with a saved key.");

        // What Plugin Settings opens for this plugin on the Hemisphere Plugins page.
        Plugin.OpenSettings = () => Widgets.Show(new TextTestScreen(Log));

        Battle.BattleStarted += LogBattleStarted;
        Battle.BattleEnded += LogBattleEnded;
        Battle.PlayerIntroStarted += LogIntro;
        Battle.RoundStarted += LogRound;
        Battle.RoundFightStarted += LogRoundFight;
        Battle.KnockedOut += LogKo;
        Battle.PreBattleFrame += CountFrame;
        Battle.HitLanded += LogHit;
        Battle.HitGuarded += LogGuard;
        Battle.WallHit += LogWallHit;
        Battle.WallBroken += LogWallBreak;
        Battle.TimeUp += LogTimeUp;
        Battle.RageChanged += LogRageChanged;
        Battle.RageArtStarted += LogRageArtStarted;
        Battle.RageArtEnded += LogRageArtEnded;
        Battle.HeatStarted += LogHeatStarted;
        Battle.HeatEnded += LogHeatEnded;
        Game.ScreenChanged += LogScreen;
        Game.OnlineStateChanged += LogOnline;
        Framework.Update += LogOnlineKind;
        Framework.Update += LogPauses;
        Framework.Update += LogMode;
        Audio.BGMStarted += LogBGM;

        _mode = new ApiTestMode(GameData, Modal, Battle, Audio, Log, Plugin);

        AddOptionsTests();

        _tab = MainMenu.AddTab("API Test");
        AddMenuTests(_tab);
        AddModalTests(_tab);
        AddQuickSelectTests(_tab);
        AddDataTests(_tab);
        AddBattleTests(_tab);
        AddAudioTests(_tab);
        _screenShortcut = MainMenu.AddShortcut(new MainMenuEntryOptions
        {
            Label = "API Screen",
            Description = "A bottom bar button that wipes like Tekken Shop, then opens the logo screen.",
            Transition = MenuTransition.Wipe,
            OnTriggered = Test("Plugin screen: from the bottom bar", () => ShowTestScreen("bottom bar")),
        });
        MainMenu.AddEntry(_tab, new MainMenuEntryOptions
        {
            Label = "Plugin screens",
            Description = "Screens a plugin shows on top of this menu, made from the game's widgets.",
            SubEntries =
            [
                new()
                {
                    Label = "Logo screen",
                    Description = "The start-up logo screen. Select swaps the logos, back closes it and comes back to this menu.",
                    OnTriggered = Test("Plugin screen: logos", () => ShowTestScreen("main menu")),
                },
                new()
                {
                    Label = "Logo screen over the menu",
                    Description = "The same screen, but this menu stays on screen under it (no wipe).",
                    Transition = MenuTransition.None,
                    OnTriggered = Test("Plugin screen: logos over the menu",
                        () => ShowTestScreen("main menu", MenuTransition.None)),
                },
                new()
                {
                    Label = "No wipe",
                    Description = "Logs a line without the main menu's wipe (Transition None).",
                    Transition = MenuTransition.None,
                    OnTriggered = () => Log.Info("Transition: 'No wipe' was chosen; the menu should not have faded."),
                },
                new()
                {
                    Label = "Friend list",
                    Description = "The game's friend list, as Player Match shows it. It handles back itself. Its parts are logged.",
                    OnTriggered = Test("Plugin screen: friend list", async () =>
                    {
                        var closedItself = await Widgets.Show(new FriendListScreen(Log, Widgets));
                        Log.Info($"Friend list: back on the main menu ({(closedItself ? "the list closed itself" : "closed with back")}).");
                    }),
                },
                new()
                {
                    Label = "Text test",
                    Description = "Hemisphere's own widget, WBP_UI_TextTest. Triangle shows a random text, back closes it.",
                    OnTriggered = Test("Plugin screen: text test", ShowTextTestScreen),
                },
                new()
                {
                    Label = "Images",
                    Description = "Pictures from PNG files and the game, with their load times. The last two should stay plain squares.",
                    OnTriggered = Test("Plugin screen: images", () => Widgets.Show(new ImageTestScreen(Log, Widgets, Check))),
                },
                new()
                {
                    Label = "Levels",
                    Description = "Triangle opens a level, Square a second screen, select a modal. Back goes up one at a time.",
                    OnTriggered = Test("Plugin screen: levels", async () =>
                    {
                        var backs = await Widgets.Show(new LevelTestScreen(Log, Modal, Widgets, Check));
                        Log.Info($"Levels: closed after {backs} levels; back on the main menu.");
                    }),
                },
            ],
        });
        MainMenu.AddEntry(_tab, new MainMenuEntryOptions
        {
            Label = "Widgets",
            Description = "Moves this menu, then one part of it, hides the part, and puts all back. The menu's parts are logged.",
            OnTriggered = Test("Widgets", () => TestWidgets("WBP_UI_MainMenu")),
        });
        MainMenu.AddEntry(_tab, new MainMenuEntryOptions
        {
            Label = ApiTestText.Localisation,
            Description = "Shows a modal in the game's language. The entries are in ApiTestText.cs.",
            OnTriggered = Test("Localisation", TestLocalisation),
        });
        AddPracticeMenuTests();
    }

    /// <summary>Check by eye: the modal names the game's language, in that language.</summary>
    private async Task TestLocalisation()
    {
        Log.Info($"Localisation: the game's language is {Game.Language} ({Game.LanguageCode}).");
        // The game's own "OK" (TEXT_000_UI_COMMON_008), in its current language.
        await Modal.ShowChoice(new ModalChoiceOptions
        {
            Text = ApiTestText.ModalLanguage, Options = [HemisphereText.Game("TEXT_000_UI_COMMON_008", "OK")],
        });
    }

    // ---- Menu entries ------------------------------------------------------------------------------------------

    private bool _isBannerLong;

    private void AddMenuTests(IMainMenuTab tab)
    {
        _menuEntry = MainMenu.AddEntry(tab, new MainMenuEntryOptions
        {
            Label = "Menu Entries",
            Description = "Sub entries, hovering, and entries that are disabled, hidden or added later.",
            ShowNewIcon = !Plugin.GetKey(NewIconSeenKey, false),
            OnHovered = MarkAsSeen,
            SubEntries =
            [
                new()
                {
                    Label = "Hover and Trigger",
                    Description = "Logs when the cursor arrives and when it is chosen.",
                    OnHovered = () => Log.Info("Menu: 'Hover and Trigger' hovered."),
                    OnTriggered = () => Log.Info("Menu: 'Hover and Trigger' triggered."),
                },
                new()
                {
                    Label = "Disabled",
                    Description = "Can be hovered, but choosing it shows the game's \"not available\" message.",
                    Enabled = false,
                    OnHovered = () => Log.Info("Menu: 'Disabled' hovered (expected)."),
                    OnTriggered = () => Log.Error("FAIL: Menu: 'Disabled' was triggered."),
                },
                new()
                {
                    Label = "Requires Internet",
                    Description = "While the game is not connected: greyed out, and choosing it offers to log in.",
                    RequiresInternetAccess = true,
                    OnTriggered = () => Log.Info("Menu: 'Requires Internet' triggered (expected only with a connection)."),
                },
                new()
                {
                    Label = "Show or Hide an Entry",
                    Description = "Shows or hides \"Hidden Entry\" from the next time the main menu opens.",
                    OnTriggered = ToggleHiddenEntry,
                },
            ],
        });

        // Added later, to test changing the sub entries of an existing entry.
        _hiddenEntry = _menuEntry.SubEntries.Add(new MainMenuSubEntryOptions
        {
            Label = "Hidden Entry",
            Description = "Hidden until \"Show or Hide an Entry\" is chosen.",
            Visible = false,
            OnTriggered = () => Log.Info("Menu: 'Hidden Entry' triggered."),
        });

        // Check by eye: the clock alone, the clock and the new icon in turns, and banners as wide as their text.
        MainMenu.AddEntry(tab, new MainMenuEntryOptions
        {
            Label = "Event Icon",
            Description = "Should show the clock icon.",
            ShowEventIcon = true,
        });
        MainMenu.AddEntry(tab, new MainMenuEntryOptions
        {
            Label = "Event and New Icon",
            Description = "Should fade between the clock and the new icon.",
            ShowNewIcon = true,
            ShowEventIcon = true,
        });
        IMainMenuEntry banner = null!;
        banner = MainMenu.AddEntry(tab, new MainMenuEntryOptions
        {
            Label = "Banner",
            Description = "Should show a banner with \"API TEST\". Choosing it makes the text longer or shorter from the next time the main menu opens.",
            ShowEventIcon = true,
            BannerText = "API TEST",
            OnTriggered = () =>
            {
                _isBannerLong = !_isBannerLong;
                banner.BannerText = _isBannerLong ? "A MUCH LONGER BANNER" : "API TEST";
                Log.Info($"Menu: the banner says \"{banner.BannerText}\" from the next time the main menu opens.");
            },
        });

        // The game changes every entry in its Online tab when it opens offline and when it connects. This one should stay
        // disabled through both.
        MainMenu.AddEntry(MainMenuTabId.Online, new MainMenuEntryOptions
        {
            Label = "API Test: Disabled",
            Description = "Should always be greyed out, with and without a connection.",
            Enabled = false,
            OnTriggered = () => Log.Error("FAIL: Menu: 'API Test: Disabled' in the Online tab was triggered."),
        });
    }

    private void MarkAsSeen()
    {
        Log.Info("Menu: 'Menu Entries' hovered; its new icon is gone the next time the main menu opens.");
        if (!Plugin.GetKey(NewIconSeenKey, false))
        {
            Plugin.SetKey(NewIconSeenKey, true);
        }

        _menuEntry!.ShowNewIcon = false;
    }

    private void ToggleHiddenEntry()
    {
        _hiddenEntry!.Visible = !_hiddenEntry.Visible;
        Log.Info($"Menu: 'Hidden Entry' is {(_hiddenEntry.Visible ? "shown" : "hidden")} the next time the main menu opens.");
    }

    // ---- Practice menu -----------------------------------------------------------------------------------------

    /// <summary>All of these should be just before Return to Main Menu, in this order.</summary>
    private void AddPracticeMenuTests()
    {
        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Trigger",
            Description = "Logs when the cursor arrives and when it is chosen. The menu stays open.",
            OnHovered = () => Log.Info("Practice menu: 'Trigger' hovered."),
            OnTriggeredAsync = () => Run("Practice menu: trigger", () => Task.CompletedTask),
        });
        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Modal",
            Description = "Shows a choice modal. This menu should hide, and come back after it.",
            OnTriggeredAsync = () => Run("Practice menu: modal", TestChoice),
        });
        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Screen",
            Description = "Opens a plugin screen on the start-up logo screen. Select swaps the logos, back closes it. This menu should hide, and come back after it.",
            OnTriggeredAsync = () => Run("Practice menu: screen", () => ShowTestScreen("Practice menu")),
        });
        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Wait",
            Description = "This menu should take no input for two seconds.",
            OnTriggeredAsync = () => Run("Practice menu: wait", () => Task.Delay(TimeSpan.FromSeconds(2))),
        });
        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Disabled",
            Description = "Greyed out, and the cursor skips it.",
            Enabled = false,
            OnHovered = () => Log.Error("FAIL: Practice menu: 'Disabled' was hovered."),
            OnTriggered = () =>
            {
                Log.Error("FAIL: Practice menu: 'Disabled' was triggered.");
            },
        });
        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Show or Hide an Entry",
            Description = "Shows or hides \"API Test: Hidden\" from the next time this menu opens.",
            OnTriggeredAsync = () => Run("Practice menu: show or hide", () =>
            {
                _hiddenPracticeEntry!.Visible = !_hiddenPracticeEntry.Visible;
                Log.Info($"'Hidden' is {(_hiddenPracticeEntry.Visible ? "shown" : "hidden")} the next time the Practice menu opens.");
                return Task.CompletedTask;
            }),
        });
        _hiddenPracticeEntry = PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Hidden",
            Description = "Hidden until \"Show or Hide an Entry\" is chosen.",
            Visible = false,
            OnTriggeredAsync = () => Run("Practice menu: hidden entry", () => Task.CompletedTask),
        });

        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Move Player",
            Description = "Once the menu is closed: moves you half a metre away from the opponent, then back.",
            OnTriggered = () => _ = Run("Practice menu: move player", TestSetPosition),
        });
        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Pause",
            Description = "Close the menu within 5 seconds. The battle then pauses for 3 seconds, and once more behind a modal.",
            OnTriggered = () => _ = Run("Practice menu: pause", TestSetPaused),
        });
        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Play BGM",
            Description = "Plays the next unlocked music of the Jukebox.",
            OnTriggeredAsync = () => Run("Practice menu: play BGM", PlayNextBGM),
        });
        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Stop BGM",
            Description = "Stops the music.",
            OnTriggeredAsync = () => Run("Practice menu: stop BGM", StopBGM),
        });

        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Widgets",
            Description = "Moves this menu, then one part of it, hides the part, and puts all back. The menu's parts are logged.",
            OnTriggeredAsync = () => Run("Practice menu: widgets", () => TestWidgets("WBP_UI_PracticeMenu")),
        });

        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Character List",
            Description = "The 1P cursor starts on Jin. This menu should hide, and come back after it.",
            OnTriggeredAsync = () => Run("Practice menu: character list", () => TestCharacterList(CharacterListCursor.Player1, "ANT")),
        });
        PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Stage List",
            Description = "Starts on Arena. This menu should hide, and come back after it. The stage should not change.",
            OnTriggeredAsync = () => Run("Practice menu: stage list", () => TestStageList("Arena")),
        });

        AddPracticeSubEntryTests();

        // Enough of them to scroll through: the game's own list has room for one.
        for (var i = 1; i <= 6; i++)
        {
            var name = $"Scroll {i}";
            PracticeMenu.AddEntry(new PracticeMenuEntryOptions
            {
                Label = $"API Test: {name}",
                Description = $"Entry {i} of 6 to scroll through.",
                OnTriggeredAsync = () => Run($"Practice menu: {name}", () => Task.CompletedTask),
            });
        }
    }

    /// <summary>An entry built like the game's Training Mode: its first sub entry decides which of the others are
    /// shown.</summary>
    private void AddPracticeSubEntryTests()
    {
        var entry = PracticeMenu.AddEntry(new PracticeMenuEntryOptions
        {
            Label = "API Test: Sub Entries",
            Description = "Choosing this should move the cursor to its sub entries.",
            OnTriggered = () =>
            {
                Log.Error("FAIL: Practice menu: 'Sub Entries' was triggered, but it has sub entries.");
            },
        });

        var offense = new List<IPracticeMenuSubEntry>();
        var defense = new List<IPracticeMenuSubEntry>();
        var cpu = new List<IPracticeMenuSubEntry>();
        List<IPracticeMenuSubEntry>[] modes = [offense, defense, cpu];
        entry.SubEntries.Add(new PracticeMenuSelectionOptions
        {
            Label = "Mode",
            Description = "Offense (the default) should be blue. The other sub entries follow this one.",
            Options =
            [
                new PracticeMenuOption("Offense", "Shows Attack and an action."),
                new PracticeMenuOption("Defense", "Shows Guard, an action and a disabled entry."),
                new PracticeMenuOption("CPU", "Shows 24 entries to scroll through."),
            ],
            OnHovered = () => Log.Info("Practice menu: 'Mode' hovered."),
            OnChangedAsync = mode => Run("Practice menu: mode", () =>
            {
                for (var i = 0; i < modes.Length; i++)
                {
                    foreach (var subEntry in modes[i])
                    {
                        subEntry.Visible = i == mode;
                    }
                }

                Log.Info($"Mode {mode} was picked. Its sub entries should show now, without opening the menu again.");
                return Task.CompletedTask;
            }),
        });

        // Offense: a selection that starts on another option than the default, and an option that can be hidden.
        var attack = entry.SubEntries.Add(new PracticeMenuSelectionOptions
        {
            Label = "Attack",
            Description = "Should start on Mid, in white. The default is High.",
            Options =
            [
                new PracticeMenuOption("High", "The default option."),
                new PracticeMenuOption("Mid"),
                new PracticeMenuOption("Low", "Can be hidden with \"Show or Hide Low\"."),
            ],
            SelectedOption = 1,
            OnChangedAsync = option => Run("Practice menu: attack", () =>
            {
                Log.Info($"Attack option {option} was picked.");
                return Task.CompletedTask;
            }),
        });
        Check("a Practice menu selection starts on its SelectedOption", attack.SelectedOption == 1);
        offense.Add(attack);
        offense.Add(entry.SubEntries.Add(new PracticeMenuActionOptions
        {
            Label = "Show or Hide Low",
            Description = "Hides or shows the option Low of Attack. Attack should go to High when Low was selected.",
            OnTriggeredAsync = () => Run("Practice menu: show or hide an option", () =>
            {
                var low = attack.Options[2];
                var wasSelected = attack.SelectedOption == 2;
                low.Visible = !low.Visible;
                if (wasSelected)
                {
                    Check("hiding the selected option selects the default", attack.SelectedOption == attack.DefaultOption);
                }

                Log.Info($"Low is {(low.Visible ? "shown" : "hidden")}. Attack option {attack.SelectedOption} is selected.");
                return Task.CompletedTask;
            }),
        }));

        // Defense: a selection that an action changes, and a sub entry that can't be chosen.
        var guard = entry.SubEntries.Add(new PracticeMenuSelectionOptions
        {
            Label = "Guard",
            Description = "\"Reset Guard\" puts this back on No Guard.",
            Options = [new PracticeMenuOption("No Guard"), new PracticeMenuOption("Guard All"), new PracticeMenuOption("Random")],
            Visible = false,
            OnChangedAsync = option => Run("Practice menu: guard", () =>
            {
                Log.Info($"Guard option {option} was picked.");
                return Task.CompletedTask;
            }),
        });
        defense.Add(guard);
        defense.Add(entry.SubEntries.Add(new PracticeMenuActionOptions
        {
            Label = "Reset Guard",
            Description = "Asks first. This menu should hide, and come back after it.",
            Visible = false,
            OnTriggeredAsync = () => Run("Practice menu: reset guard", async () =>
            {
                var answer = await Modal.ShowChoice(new ModalChoiceOptions { Text = "Reset Guard?", Options = ["Yes", "No"], DefaultOption = 1 });
                if (answer == 0)
                {
                    guard.SelectedOption = guard.DefaultOption;
                }

                Log.Info($"The answer was {answer}. Guard option {guard.SelectedOption} is selected.");
            }),
        }));
        defense.Add(entry.SubEntries.Add(new PracticeMenuActionOptions
        {
            Label = "Disabled",
            Description = "Greyed out, and the cursor skips it.",
            Enabled = false,
            Visible = false,
            OnTriggered = () =>
            {
                Log.Error("FAIL: Practice menu: the disabled sub entry was triggered.");
            },
        }));

        // CPU: enough options and sub entries to scroll through.
        cpu.Add(entry.SubEntries.Add(new PracticeMenuSelectionOptions
        {
            Label = "Level",
            Description = "Has 30 options to scroll through.",
            Options = [.. Enumerable.Range(1, 30).Select(static i => new PracticeMenuOption($"Level {i}", $"Option {i} of 30."))],
            DefaultOption = 4,
            Visible = false,
        }));
        for (var i = 1; i <= 23; i++)
        {
            var name = $"Scroll {i}";
            cpu.Add(entry.SubEntries.Add(new PracticeMenuActionOptions
            {
                Label = name,
                Description = $"Sub entry {i} of 23 to scroll through.",
                Visible = false,
                OnTriggeredAsync = () => Run($"Practice menu: sub entry {name}", () => Task.CompletedTask),
            }));
        }
    }

    // ---- Widgets and audio -------------------------------------------------------------------------------------

    /// <summary>Check by eye: the menu goes down and comes back, then one part of it goes right, disappears and comes
    /// back.</summary>
    private async Task TestWidgets(string name)
    {
        Check("Find returns null for a widget that does not exist", Widgets.Find("WBP_Hemisphere_None") is null);
        var menu = Widgets.Find(name);
        Check($"Find returns {name}", menu is not null);
        if (menu is null)
        {
            return;
        }

        Log.Info($"Widgets: {Widgets.FindAll(name).Count} with this name; using {menu}.");
        Widgets.LogTree(menu);

        Log.Info("Widgets: the menu should be lower for a second.");
        menu.Offset = new Vector2(0, 200);
        Check("Offset returns what was set", menu.Offset == new Vector2(0, 200));
        await Framework.DelayTicks(60);
        menu.Reset();
        Check("Reset puts the offset back to zero", menu.Offset == Vector2.Zero);

        var root = menu.Children.FirstOrDefault();
        var part = root?.Children.OrderByDescending(static c => c.Size.X * c.Size.Y)
            .FirstOrDefault(static c => c.Visibility is not (WidgetVisibility.Collapsed or WidgetVisibility.Hidden));
        Check("The menu has a part to change", part is not null);
        if (root is null || part is null)
        {
            return;
        }

        Check("Parent of a part is the panel it is in", root.Equals(part.Parent));
        Check("FindPart finds the part", part.Equals(menu.FindPart(part.Name)));

        await Framework.DelayTicks(60);
        Log.Info($"Widgets: {part} should be to the right for a second, then hidden for a second.");
        var visibility = part.Visibility;
        part.Offset = new Vector2(300, 0);
        await Framework.DelayTicks(60);
        part.Visibility = WidgetVisibility.Hidden;
        Check("Visibility returns what was set", !part.IsValid || part.Visibility == WidgetVisibility.Hidden);
        await Framework.DelayTicks(60);
        part.Reset();
        Check("Reset puts the visibility back", !part.IsValid || part.Visibility == visibility);
    }

    private void AddAudioTests(IMainMenuTab tab) => MainMenu.AddEntry(tab, new MainMenuEntryOptions
    {
        Label = "Audio",
        Description = "Plays, stops and pauses the music, and plays menu sounds.",
        SubEntries =
        [
            new()
            {
                Label = "Play Next BGM",
                Description = "Plays the next unlocked music of the Jukebox, until the game changes it.",
                Transition = MenuTransition.None,
                OnTriggered = Test("Audio: play next BGM", PlayNextBGM),
            },
            new()
            {
                Label = "Stop BGM",
                Description = "Silence until Play Next BGM, or until the game starts new music.",
                Transition = MenuTransition.None,
                OnTriggered = Test("Audio: stop BGM", StopBGM),
            },
            new()
            {
                Label = "Pause BGM",
                Description = "Silence until Resume BGM, which goes on from the same place.",
                Transition = MenuTransition.None,
                OnTriggered = Test("Audio: pause BGM", PauseBGM),
            },
            new()
            {
                Label = "Resume BGM",
                Description = "Goes on with the paused music.",
                Transition = MenuTransition.None,
                OnTriggered = Test("Audio: resume BGM", ResumeBGM),
            },
            new()
            {
                Label = "Menu Sounds",
                Description = "Plays the four menu sounds, one per second: cancel, decide, move, not available.",
                Transition = MenuTransition.None,
                OnTriggered = Test("Audio: menu sounds", PlayMenuSounds),
            },
        ],
    });

    /// <summary>Check by ear: other music starts at once, and plays until the game changes it.</summary>
    private Task PlayNextBGM()
    {
        var choices = Audio.BGMs.Where(static b => b.Series is not null && b.IsUnlocked).ToList();
        Check("The Jukebox has unlocked music", choices.Count > 0);
        if (choices.Count > 0)
        {
            var next = choices[(choices.FindIndex(b => b == Audio.CurrentBGM) + 1) % choices.Count];
            Log.Info($"{Audio.BGMs.Count} BGMs. Playing now: {Describe(Audio.CurrentBGM)}. Next: {Describe(next)}.");
            Audio.PlayBGM(next);
        }

        return Task.CompletedTask;
    }

    private Task StopBGM()
    {
        Audio.StopBGM();
        return Task.CompletedTask;
    }

    private Task PauseBGM()
    {
        Check("The BGM was paused", Audio.PauseBGM());
        return Task.CompletedTask;
    }

    private Task ResumeBGM()
    {
        Audio.ResumeBGM();
        return Task.CompletedTask;
    }

    /// <summary>Check by ear: four different sounds, one per second.</summary>
    private async Task PlayMenuSounds()
    {
        foreach (var sound in Enum.GetValues<MenuSound>())
        {
            await Framework.DelayTicks(60);
            Log.Info($"Audio: {sound}.");
            Audio.PlaySound(sound);
        }
    }

    private void LogBGM(BGM bgm)
    {
        Log.Info($"Audio: {nameof(IAudio.BGMStarted)}: {Describe(bgm)}.");
        Check("The BGM that started is the current one", Audio.CurrentBGM == bgm);
    }

    private static string Describe(BGM? bgm) =>
        bgm is null ? "nothing" : $"{bgm.Name} ({bgm.Code}, {bgm.Series?.Name ?? "not in the Jukebox"})";

    // ---- Quick Select lists ------------------------------------------------------------------------------------

    private void AddQuickSelectTests(IMainMenuTab tab) => MainMenu.AddEntry(tab, new MainMenuEntryOptions
    {
        Label = "Quick Select Lists",
        Description = "The game's character and stage lists. The log says what was chosen.",
        SubEntries =
        [
            new() { Label = "Characters", Description = "The 1P cursor should start on the first character.", OnTriggered = Test("Character list", () => TestCharacterList(CharacterListCursor.Player1, null)) },
            new() { Label = "Characters, 2P on Kazuya", Description = "The 2P cursor should start on Kazuya.", OnTriggered = Test("Character list with 2P", () => TestCharacterList(CharacterListCursor.Player2, "GRL")) },
            new() { Label = "Characters, Centered", Description = "The same list in the centre of the screen, starting on Jin.", OnTriggered = Test("Centered character list", () => TestCharacterList(CharacterListCursor.Player1, "ANT", true)) },
            new() { Label = "Stages", Description = "The cursor should start on the first stage.", OnTriggered = Test("Stage list", () => TestStageList(null)) },
            new() { Label = "Stages, on Yakushima", Description = "The cursor should start on Yakushima.", OnTriggered = Test("Stage list with a start", () => TestStageList("Island")) },
        ],
    });

    private async Task TestCharacterList(CharacterListCursor cursor, string? start, bool isCentered = false)
    {
        var fighter = await Modal.ShowCharacterList(new CharacterListOptions
        {
            Selected = start is null ? null : GameData.Fighters[start],
            Cursor = cursor,
            IsCentered = isCentered,
        });
        Log.Info(fighter is null ? "Character list: went back." : $"Character list: chose {fighter.Name} ({fighter.Code}, ID {fighter.Id}).");
    }

    private async Task TestStageList(string? start)
    {
        var stage = await Modal.ShowStageList(new StageListOptions { Selected = start is null ? null : GameData.Stages[start] });
        Log.Info(stage is null ? "Stage list: went back." : $"Stage list: chose {stage.Name} ({stage.Code}, ID {stage.Id}).");
    }

    // ---- Modals ------------------------------------------------------------------------------------------------

    private void AddModalTests(IMainMenuTab tab) => MainMenu.AddEntry(tab, new MainMenuEntryOptions
    {
        Label = "Modals",
        Description = "The game's choice, help and text entry modals.",
        SubEntries =
        [
            new() { Label = "Choice", Description = "Three options, starting on the second.", OnTriggered = Test("Choice modal", TestChoice) },
            new() { Label = "Message", Description = "A text with a Close button.", OnTriggered = Test("Message", () => Modal.ShowMessage("Close this message.")) },
            new()
            {
                Label = "Error in an async Handler",
                Description = "Shows a message, then fails. The log should have the error, and nothing else should happen.",
                OnTriggeredAsync = async () =>
                {
                    await Modal.ShowMessage("Closing this writes an error to Hemisphere.log.");
                    throw new InvalidOperationException("Expected: API Test threw this to test async handlers.");
                },
            },
            new() { Label = "Choice without Cancel", Description = "The cancel button should do nothing.", OnTriggered = Test("Choice without cancel", TestChoiceWithoutCancel) },
            new() { Label = "Wait", Description = "No options. Buttons should do nothing, and it should close by itself after 3 seconds.", OnTriggered = Test("Wait modal", TestWaitModal) },
            new() { Label = "Custom Help", Description = "A help modal with pages made by this plugin.", OnTriggered = Test("Custom help modal", TestCustomHelp) },
            new() { Label = "Game Help", Description = "One of training mode's own help modals.", OnTriggered = Test("Game help modal", () => Modal.ShowHelp("practice_help_01")) },
            new() { Label = "Text Entry", Description = "Asks for 3 to 20 characters. Fewer should show a warning and cancel.", OnTriggered = Test("Text entry modal", TestTextInput) },
        ],
    });

    private async Task TestChoice()
    {
        HemisphereText[] options = ["First", "Second", "Third"];
        var choice = await Modal.ShowChoice(new ModalChoiceOptions
        {
            Text = "Pick an option, or cancel.\nThe cursor should start on Second.",
            Options = options,
            DefaultOption = 1,
        });
        Log.Info($"Choice modal: {(choice < 0 ? "cancelled" : $"picked {options[choice]}")} (result {choice}).");
    }

    private async Task TestChoiceWithoutCancel()
    {
        var choice = await Modal.ShowChoice(new ModalChoiceOptions
        {
            Text = "Try to cancel this, then pick OK.",
            Options = ["OK"],
            CanCancel = false,
        });
        Check("Choice modal without cancel returns the option", choice == 0);
    }

    private async Task TestWaitModal()
    {
        var work = Task.Delay(TimeSpan.FromSeconds(3));
        await Modal.ShowUntil("Waiting for 3 seconds.\nThis closes by itself.", work);
        Check("Wait modal closes after its task", work.IsCompleted);
    }

    private async Task TestTextInput()
    {
        string? committed = null;
        var isCancelled = false;
        var text = await Modal.ShowTextInput(new TextInputOptions
        {
            Title = "API Test: enter 3 to 20 characters.",
            Text = "Starting text",
            MinLength = 3,
            MaxLength = 20,
            OnCommitted = entered => committed = entered,
            OnCancelled = () => isCancelled = true,
        });
        Log.Info($"Text entry modal: {(text is null ? "cancelled" : $"entered '{text}'")}.");
        Check("Text entry modal runs the handler that fits its result", committed == text && isCancelled == (text is null));
        Check("Text entry modal keeps to its limits", text is null || text.Length is >= 3 and <= 20);
    }

    private Task TestCustomHelp() => Modal.ShowHelp(new HelpModal
    {
        Header = "API Test Help",
        Pages =
        [
            new() { Description = "This page uses the modal's header. Move left or right to change pages." },
            new() { Header = "A Header of Its Own", Description = "This page has its own header." },
            new()
            {
                Header = "Page with an Image",
                Description = "This page shows one of the game's textures above its text.",
                Image = "/Game/UI/Rep_Texture/BP_BG/T_UI_BP_BG_0000",
            },
        ],
    });

    // ---- Saved keys, game data and unlocks ---------------------------------------------------------------------

    private void AddDataTests(IMainMenuTab tab) => MainMenu.AddEntry(tab, new MainMenuEntryOptions
    {
        Label = "Keys and Game Data",
        Description = "Saved keys, fighters, stages and unlocks. The results are in the log.",
        SubEntries =
        [
            new() { Label = "Saved Keys", Description = "Saves, reads and clears a few keys.", OnTriggered = Test("Saved keys", TestKeys) },
            new() { Label = "Clear All Keys", Description = "Also resets the launch count and the new icon.", OnTriggered = Test("Clear all keys", TestClearKeys) },
            new() { Label = "Game Data", Description = "Looks up fighters and stages.", OnTriggered = Test("Game data", TestGameData) },
            new() { Label = "Game Info", Description = "The game's version, language and connection.", OnTriggered = Test("Game info", TestGame) },
            new() { Label = "Unlocks", Description = "Lists the fighters and stages you can pick.", OnTriggered = Test("Unlocks", TestUnlocks) },
            new() { Label = "Player Settings", Description = "Your options and stats, to compare with the game's screens.", OnTriggered = Test("Player settings", TestPlayerSettings) },
        ],
    });

    private void TestPlayerSettings()
    {
        var game = Profile.Settings.Game;
        Log.Info($"Game options: {game with { Tournament = new() }}");
        Log.Info($"Tournament: {game.Tournament}");
        Log.Info($"Sound: {Profile.Settings.Sound}");
        Log.Info($"Camera: {Profile.Settings.Camera}");
        Log.Info($"Player: {Profile.Settings.Player}");
        Log.Info($"Fight Money: {Profile.FightMoney}");

        var highest = Profile.GetHighestRankedFighter();
        Log.Info($"Highest ranked fighter: {highest?.Fighter.Name ?? "none"}, rank {highest?.HighestRank}");
        foreach (var fighter in GameData.Fighters)
        {
            // Only the fighters the player has played, to keep the log short.
            if (Profile.GetFighterStats(fighter) is { } stats
                && stats.RankedMatch.Battles + stats.QuickMatch.Battles + stats.PlayerMatch.Battles + stats.GroupMatch.Battles
                + stats.ArcadeBattle.Battles + stats.ArcadeQuest.Battles > 0)
            {
                Log.Info($"{fighter.Name}: {stats}");
            }
        }
    }

    /// <summary>A type of the plugin's own, saved as a key.</summary>
    public sealed record SavedRecord(string Name, int[] Numbers);

    private void TestKeys()
    {
        Plugin.SetKey("test-number", 1);
        Plugin.SetKey("test-number", 8);
        Check("SetKey replaces a number", Plugin.GetKey("test-number", 0) == 8);

        Plugin.SetKey("test-text", "Tekken");
        Check("GetKey reads text", Plugin.GetKey("test-text", "") == "Tekken");
        Check("GetKey falls back on the wrong type", Plugin.GetKey("test-text", -1) == -1);

        Plugin.SetKey("test-record", new SavedRecord("Jin", [1, 2, 3]));
        Check("TryGetKey reads a record", Plugin.TryGetKey<SavedRecord>("test-record", out var saved)
                                          && saved.Name == "Jin" && saved.Numbers.SequenceEqual([1, 2, 3]));

        Check("ClearKey removes a key", Plugin.ClearKey("test-number") && !Plugin.HasKey("test-number"));
        Check("ClearKey returns false for a missing key", !Plugin.ClearKey("test-number"));
        Check("GetKey falls back on a missing key", Plugin.GetKey("test-number", 5) == 5);
        Check("Other keys are kept", Plugin.HasKey(LaunchCountKey));

        Plugin.ClearKey("test-text");
        Plugin.ClearKey("test-record");
    }

    private async Task TestClearKeys()
    {
        var answer = await Modal.ShowChoice(new ModalChoiceOptions
        {
            Text = "Clear all of API Test's saved keys?",
            Options = ["Yes", "No"],
            DefaultOption = 1,
        });
        if (answer != 0)
        {
            Log.Info("The keys were kept.");
            return;
        }

        Plugin.ClearKeys();
        Check("ClearKeys removes every key", !Plugin.HasKey(LaunchCountKey) && !Plugin.HasKey(NewIconSeenKey));
    }

    private void TestGameData()
    {
        Log.Info($"{GameData.Fighters.Count} fighters and {GameData.Stages.Count} stages.");

        var jin = GameData.Fighters["ANT"];
        Log.Info($"Fighters[\"ANT\"]: {jin.Name}, ID {jin.Id}, data code {jin.DataCode}.");
        Check("ANT is ID 6 (Jin)", jin.Id == 6);
        Check("Codes ignore upper and lower case", GameData.Fighters["ant"] == jin);
        Check("TryGetById finds the same fighter", GameData.Fighters.TryGetById(jin.Id, out var byId) && byId == jin);
        Check("TryGet returns false for an unknown code", !GameData.Fighters.TryGet("NOPE", out _));

        var arena = GameData.Stages["Arena"];
        Log.Info($"Stages[\"Arena\"]: {arena.Name}, ID {arena.Id}, data code {arena.DataCode}.");
    }

    private void TestGame()
    {
        // Check by eye: the version, the Steam language of the game, and the connection.
        Log.Info($"Version {Game.Version}, texts in {Game.Language} ({Game.LanguageCode}), {(Game.IsLoggedIn ? "logged in" : "not logged in")}.");
        Check("The version is known", Game.Version.Length > 0);
        Check("The language is known", Game.Language != GameLanguage.Unknown && Game.LanguageCode.Length > 0);
    }

    private void TestUnlocks()
    {
        var fighters = GameData.Fighters.Where(f => f.IsUnlocked).ToList();
        var stages = GameData.Stages.Where(s => s.IsUnlocked).ToList();
        Log.Info($"{fighters.Count} fighters unlocked: {string.Join(", ", fighters.Select(f => f.Name))}.");
        Log.Info($"{stages.Count} stages unlocked: {string.Join(", ", stages.Select(s => s.Name))}.");
        Check("Some fighters and stages are unlocked", fighters.Count > 0 && stages.Count > 0);
        Check("Paul is unlocked", GameData.Fighters["GRF"].IsUnlocked);
        Check("Arena is unlocked", GameData.Stages["Arena"].IsUnlocked);
    }

    // ---- Battles and the custom game mode ----------------------------------------------------------------------

    private void AddBattleTests(IMainMenuTab tab) => MainMenu.AddEntry(tab, new MainMenuEntryOptions
    {
        Label = "Battles",
        Description = "Start a match or a custom game mode. Battle events are logged in every match.",
        SubEntries =
        [
            new() { Label = "Jin vs Kazuya", Description = "A match against an easy CPU with low health.", OnTriggered = Test("Create battle", TestCreateBattle) },
            new() { Label = "Character Select on 2P", Description = "Versus CPU without side select.", OnTriggered = Test("Character select", TestCharacterSelect) },
            new() { Label = "Custom Game Mode", Description = "One-round matches with a post menu of its own. Starts with the opening movie the first time.", OnTriggered = Test("Custom game mode", TestCustomMode) },
            new()
            {
                Label = "Show the Video Again",
                Description = "Forgets that you have seen the custom game mode's video, so it plays the next time.",
                Transition = MenuTransition.None,
                OnTriggered = () => Log.Info($"Custom game mode: the video plays again. It was seen: {Plugin.ClearKey(ApiTestMode.SeenIntroKey)}."),
            },
            new() { Label = "Players Outside Battle", Description = "There should be none. Play a match first to test a kept one too.", OnTriggered = Test("Players outside battle", TestNoPlayers) },
        ],
    });

    private async Task TestCreateBattle()
    {
        var started = await Game.StartBattle(new BattleOptions
        {
            Mode = GameMode.Versus,
            Type = VersusType.PlayerVsCpu,
            Player1 = new BattleFighter { Fighter = GameData.Fighters["ANT"] },
            Player2 = new BattleFighter { Fighter = GameData.Fighters["GRL"], CpuLevel = 0, MaxHealth = 60 },
            Stage = GameData.Stages["Arena"],
            RoundCount = 2,
        });
        Check("StartBattle opened the loading screen", started);
    }

    private async Task TestCharacterSelect()
    {
        var opened = await Game.OpenCharacterSelect(new CharacterSelectOptions
        {
            Type = VersusType.PlayerVsCpu,
            DisableSideSelect = true,
            PreferredSide = PlayerSide.P2,
        });
        Check("OpenCharacterSelect was accepted", opened);
    }

    private async Task TestCustomMode()
    {
        // Completes once the mode has ended.
        var ran = await Game.StartMode(_mode!);
        Check("The custom game mode ran", ran);
    }

    private void LogBattleStarted()
    {
        Log.Info($"Battle: started on {Battle.Stage?.Name.ToString() ?? "an unknown stage"}, {Battle.GameMode}, frame {_battleFrame}.");
        Check("The last battle ended before this one started", !_isInBattle);
        Check("The stage is known", Battle.Stage is not null);

        // Check by eye: offline, also in Practice while waiting for a match, this is "offline".
        Log.Info($"Battle: {(Battle.IsOnline ? "online" : "offline")}, match {Game.OnlineMatch}, spectating {Game.IsSpectating}.");
        Check("IsOnline is the same as Game says",
            Battle.IsOnline == (Game.OnlineMatch != OnlineMatchType.None || Game.IsSpectating));
        _isInBattle = true;
        foreach (var player in Battle.Players)
        {
            Check("Both fighters are there when the battle starts", player?.Fighter is not null);

            // Check by eye: the costume.
            Log.Info($"Battle: {player}, costume {player?.CostumeType}, customize slot {player?.CustomizeSlot}, at {player?.Position}.");
            Check("No rounds won yet", player?.RoundsWon == 0);
        }
    }

    private void LogBattleEnded(BattleEndedEvent result)
    {
        Log.Info($"Battle: ended, {(result.IsFinished ? $"winner: {result.Winner?.ToString() ?? "none (draw)"}" : "left before the end")}.");
        Check("A battle had started before this one ended", _isInBattle);
        _isInBattle = false;
        if (result.Winner is { } winner)
        {
            Log.Info($"Battle: rounds {Battle.Players[0]?.RoundsWon} to {Battle.Players[1]?.RoundsWon}.");
            Check("The winner has won enough rounds", winner.RoundsWon >= Battle.RoundCount);
        }
    }

    // Not waited for by the menu, because the battle stands still while the menu is open.
    private async Task TestSetPaused()
    {
        await Framework.DelayTicks(300);
        Check("The menu was closed in time, so nothing pauses the battle", !Battle.IsPaused);
        Check("SetPaused is accepted", Battle.SetPaused(true));
        Check("The battle is paused", Battle.IsPaused);
        await Framework.DelayTicks(180);
        Check("The battle is still paused", Battle.IsPaused);
        Check("Ending the pause is accepted", Battle.SetPaused(false));
        Check("The battle goes on", !Battle.IsPaused);

        await Framework.DelayTicks(120);
        var modal = Modal.ShowChoice(new ModalChoiceOptions
        {
            Text = "The battle should be paused until you close this.",
            Options = ["OK"],
            PausesGame = true,
        });
        await Framework.DelayTicks(30);
        Check("The modal pauses the battle", modal.IsCompleted || Battle.IsPaused);
        await modal;
        Check("The battle goes on after the modal", !Battle.IsPaused);
    }

    private async Task TestSetPosition()
    {
        if (Battle.LocalPlayer is not { Opponent: { } opponent } player)
        {
            Log.Info("There is no local player to move.");
            return;
        }

        var start = player.Position;
        var away = Vector3.Normalize(start - opponent.Position) * 50;
        foreach (var target in new[] { start + away, start })
        {
            Check("SetPosition is accepted", player.SetPosition(target));
            var frame = _battleFrame;
            while (_battleFrame < frame + 2)
            {
                if (!player.IsValid)
                {
                    Log.Info("The battle was left before the player was moved.");
                    return;
                }

                await Framework.DelayTicks(1);
            }

            // Standing still, a fighter moves a little on its own.
            var distance = Vector3.Distance(player.Position, target);
            Check($"The player is where SetPosition put them ({player.Position}, {distance:F1} cm off)", distance < 10);
            await Framework.DelayTicks(60);
        }
    }

    private void LogIntro(BattlePlayer player)
    {
        Log.Info($"Battle: {player} started their intro.");
        Check("The player in the intro has a fighter", player.Fighter is not null);
    }

    private int _startedRound;

    // Check by eye: this should come with "Fight", a few seconds after "round started".
    private void LogRoundFight(int round)
    {
        Log.Info($"Battle: the fight of round {round} started, {Time()} left.");
        Check("The round had started before its fight", _startedRound == round);
        _startedRound = 0;
    }

    private void LogRound(int round)
    {
        _startedRound = round;
        Log.Info($"Battle: round {round} started.");

        // Check by eye: the mode, the rounds to win and the time, which should be the round's full time here.
        Log.Info($"Battle: {Battle.GameMode} (mode 0x{Game.CurrentMode:X}), first to {Battle.RoundCount}, {Time()} left.");
        Check("CurrentRound is the round that started", Battle.CurrentRound == round);
        Check("GameMode is known in battle", Battle.GameMode is not null);
        for (var i = 0; i < Battle.Players.Count; i++)
        {
            var player = Battle.Players[i];
            Check($"Players[{i}] is there", player is not null);
            if (player is null)
            {
                continue;
            }

            Log.Info($"Battle: {Side(i)} is {player.Fighter?.Name ?? "unknown"}, health {player.Health:0} of {player.MaxHealth:0}, at {player.Position}.");

            // Check by eye: Kuma and Panda are bears, Jack-8 and Fahkumram are big, Panda is female, Jack-8 and Azazel are
            // neither.
            Log.Info($"Battle: {Side(i)} male {player.IsMale}, female {player.IsFemale}, big {player.IsBig}, " +
                     $"bear {player.IsBear}, opponent bear {player.Opponent?.IsBear}.");
            Check($"Players[{i}] has its own index, a fighter and an address", player.Index == i && player.Fighter is not null && player.Address != 0);

            // A custom mode can start a fighter with less.
            Check($"Players[{i}] has health", player.Health > 0 && player.Health <= player.MaxHealth);
            Check($"Players[{i}] is in its place", player.Position != Vector3.Zero);
            Check($"Players[{i}]'s opponent is the other player", player.Opponent is not null && player.Opponent == Battle.Players[1 - i]);
        }

        // Check by eye: this should be your fighter and side, and nobody in CPU vs CPU.
        var local = Battle.LocalPlayer;
        Log.Info(local is null ? "Battle: you control nobody." : $"Battle: you control {local.Fighter?.Name ?? "unknown"} on {Side(local.Index)}.");
        _lastPlayer = Battle.Players[0];
    }

    private void LogKo(BattlePlayer player)
    {
        Log.Info($"Battle: {player} was knocked out{(player == Battle.LocalPlayer ? " (you)" : "")}, with {Time()} left.");
        Check("The knocked out player has no health", player.Health == 0);
        Check("The knocked out player is the one in Players", player == Battle.Players[player.Index]);
    }

    // The game's own battle events, with the battle frame so that an event raised twice by online rollback shows.
    private void LogHit(HitEvent args) => LogEvent(nameof(IBattle.HitLanded), args);

    private void LogGuard(GuardEvent args) => LogEvent(nameof(IBattle.HitGuarded), args);

    private void LogWallHit(WallHitEvent args) => LogEvent(nameof(IBattle.WallHit), args);

    private void LogWallBreak(WallBreakEvent args) => LogEvent(nameof(IBattle.WallBroken), args);

    private void LogTimeUp(BattlePlayer? winner) => LogEvent(nameof(IBattle.TimeUp), winner is null ? "draw" : $"{winner} won");

    private void LogRageChanged(RageChangedEvent args) => LogEvent(nameof(IBattle.RageChanged), args);

    private void LogRageArtStarted(BattlePlayer player) => LogEvent(nameof(IBattle.RageArtStarted), player);

    private void LogRageArtEnded(BattlePlayer player) => LogEvent(nameof(IBattle.RageArtEnded), player);

    private void LogHeatStarted(HeatStartedEvent args) => LogEvent(nameof(IBattle.HeatStarted), args);

    private void LogHeatEnded(HeatEndedEvent args) => LogEvent(nameof(IBattle.HeatEnded), args);

    private void LogEvent(string name, object args) =>
        Log.Info($"Battle: {name} in frame {_battleFrame}, {Time()} left: {args}");

    private void CountFrame(BattleFrameUpdate update) => _battleFrame++;

    private void TestNoPlayers()
    {
        Check("There are no players outside battle", Battle.Players.All(p => p is null));
        Check("There is no local player outside battle", Battle.LocalPlayer is null);
        Check("There is no round, time or mode outside battle",
            Battle is { CurrentRound: 0, RoundCount: 0, Time: null, GameMode: null });
        Check("There is no stage outside battle", Battle.Stage is null);
        Check("There is no online battle outside battle", !Battle.IsOnline);
        Check("The game is not paused outside battle", !Battle.IsPaused);
        Check("There is no battle to pause outside battle", !Battle.SetPaused(true));
        Check("The last battle has ended", !_isInBattle);
        if (_lastPlayer is null)
        {
            Log.Info("Play a match first to also test a player kept from it.");
            return;
        }

        Check("A player kept from the last match is no longer valid", _lastPlayer is { IsValid: false, Health: 0, Fighter: null });
        Check("That player can't be moved", !_lastPlayer.SetPosition(Vector3.Zero));
    }

    private void LogOnline(OnlineState state) =>
        Log.Info($"Online: {state.Match}, spectating {state.IsSpectating} (mode 0x{Game.CurrentMode:X}, kind {ReadOnlineKind()}).");

    // The game's own number for the kind of match, which OnlineMatch comes from. It is already set while waiting for a match, so
    // starting to look for one is enough to see it.
    private void LogOnlineKind(FrameworkUpdate update)
    {
        if (!Game.HasReached(GameState.MainMenuReached))
        {
            return;
        }

        var kind = ReadOnlineKind();
        if (kind == _onlineKind)
        {
            return;
        }

        _onlineKind = kind;
        Log.Info($"Online kind: {kind} (mode 0x{Game.CurrentMode:X}, OnlineMatch {Game.OnlineMatch}).");
    }

    // Check by eye: open each menu once to see the number of its mode, and its name where PolarisStructs has one.
    private void LogMode(FrameworkUpdate update)
    {
        if (Game.CurrentMode == _gameMode)
        {
            return;
        }

        _gameMode = Game.CurrentMode;
        var name = Enum.GetName((PolarisStructs.Tekken.Flow.GameMode)_gameMode) ?? "(no name yet)";
        Log.Info($"Mode: 0x{_gameMode:X2} {name}");
    }

    // Check by eye: opening and closing a pause menu or the Practice menu, and the same while waiting for a match.
    private void LogPauses(FrameworkUpdate update)
    {
        if (Battle.IsPaused != _wasPaused)
        {
            _wasPaused = !_wasPaused;
            Log.Info($"Battle: {(_wasPaused ? "paused" : "no longer paused")} (mode 0x{Game.CurrentMode:X}).");
        }

        if (Game.IsQueuePaused != _wasQueuePaused)
        {
            _wasQueuePaused = !_wasQueuePaused;
            Log.Info($"Queue: {(_wasQueuePaused ? "paused" : "no longer paused")} (mode 0x{Game.CurrentMode:X}, kind {ReadOnlineKind()}).");
        }
    }

    private unsafe OnlineMatchKind? ReadOnlineKind() =>
        Memory.TryGetAddress(GameAddress.OnlineMatchState, out var address) ? *((delegate* unmanaged<OnlineMatchKind*>)address)() : null;

    private void LogScreen(GameScreen screen) => Log.Info($"Screen: {screen} (mode {Game.CurrentMode}).");

    private string Time() => Battle.Time is { } time ? $"{time.TotalSeconds:0.0} s" : "unlimited time";

    private static string Side(int playerIndex) => playerIndex == 0 ? "1P (left)" : "2P (right)";

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private Action Test(string name, Action test) => Test(name, () =>
    {
        test();
        return Task.CompletedTask;
    });

    /// <summary>Rows on the game's Options pages: one of each kind on Game Option Settings, a gauge on Screen Settings,
    /// Notification Settings hidden, and a plugin page from the top Options list. Values are kept with keys.</summary>
    private void AddOptionsTests()
    {
        var game = OptionsMenu.Page(OptionPageKey.GameOptions);
        game.Add(new OptionSelectionOptions
        {
            Label = "API Test selection",
            Description = "A plugin row with a value picked with left and right.",
            Values = ["Off", "Simple", "Full"],
            Value = Plugin.GetKey("options-selection", 0),
            DefaultValue = 0,
            OnChanged = value =>
            {
                Plugin.SetKey("options-selection", value);
                Log.Info($"Options: selection changed to {value}.");
            },
        });
        game.Add(new OptionSelectionOptions
        {
            Label = "API Test wrapping selection",
            Description = "A plugin row whose value goes round from the last to the first.",
            Values = ["One", "Two", "Three"],
            Value = Plugin.GetKey("options-wrap", 0),
            Wrap = true,
            OnChanged = value => Plugin.SetKey("options-wrap", value),
        });
        // A list built each time it opens: one more entry every opening (15 to 20), so a long list scrolls and the current
        // entry is found again by name.
        var listOpenings = 0;
        game.Add(new OptionListOptions
        {
            Label = "API Test list",
            Description = "A plugin row whose value is picked from a list, like Resolution.",
            GetValues = () =>
            {
                var entries = Enumerable.Range(1, 15 + Math.Min(listOpenings++, 5)).Select(static n => $"Entry {n}").ToList();
                var current = entries.IndexOf(Plugin.GetKey("options-list", "Entry 1"));
                return new OptionListValues
                {
                    Values = [.. entries.Select(static e => (HemisphereText)e)],
                    Selected = current < 0 ? null : current,
                };
            },
            OnChanged = index =>
            {
                Plugin.SetKey("options-list", $"Entry {index + 1}");
                Log.Info($"Options: list picked entry {index + 1}.");
            },
        });
        game.Add(new OptionGaugeOptions
        {
            Label = "API Test gauge",
            Description = "A plugin row with pips, 0 to 10.",
            Steps = 11,
            Value = Plugin.GetKey("options-gauge", 5),
            DefaultValue = 5,
            OnChanged = value =>
            {
                Plugin.SetKey("options-gauge", value);
                Log.Info($"Options: gauge changed to {value}.");
            },
        });
        game.Add(new OptionButtonOptions
        {
            Label = "API Test button",
            Description = "A plugin row that opens a modal.",
            OnTriggeredAsync = async () =>
            {
                Log.Info("Options: button pressed.");
                var answer = await Modal.ShowChoice(new ModalChoiceOptions
                {
                    Text = "Plugin button pressed. The page slides out behind this modal.",
                    Options = ["OK", "Dim instead"],
                    Backdrop = ModalBackdrop.HideMenu,
                });
                Log.Info($"Options: modal closed with {answer}.");
                if (answer == 1)
                {
                    await Modal.ShowChoice(new ModalChoiceOptions { Text = "The page stays behind this one, dimmed.", Options = ["OK"], Backdrop = ModalBackdrop.Dim });
                }
            },
        });
        game.Hide(OptionRowKey.NotificationSettings);

        // A page of the plugin's own, from an entry in the top Options list (before End User License).
        var page = OptionsMenu.AddPage(new OptionPageOptions
        {
            Title = "API Test Settings",
            Description = "A plugin page with one row of each kind.",
        });
        page.Opened += () => Log.Info("Options: plugin page opened.");
        page.Closed += () => Log.Info("Options: plugin page closed.");
        page.Add(new OptionSelectionOptions
        {
            Label = "Page selection",
            Description = "A selection on the plugin's own page.",
            Values = ["Off", "On"],
            Value = Plugin.GetKey("options-page-selection", 0),
            OnChanged = value =>
            {
                Plugin.SetKey("options-page-selection", value);
                Log.Info($"Options: page selection changed to {value}.");
            },
        });
        page.Add(new OptionListOptions
        {
            Label = "Page list",
            Description = "A list on the plugin's own page.",
            GetValues = () => new OptionListValues { Values = ["Small", "Medium", "Large"] },
            Value = Plugin.GetKey("options-page-list", 1),
            DefaultValue = 1,
            OnChanged = index =>
            {
                Plugin.SetKey("options-page-list", index);
                Log.Info($"Options: page list picked {index}.");
            },
        });
        page.Add(new OptionGaugeOptions
        {
            Label = "Page gauge",
            Description = "A gauge on the plugin's own page, 0 to 10.",
            Value = Plugin.GetKey("options-page-gauge", 3),
            OnChanged = value =>
            {
                Plugin.SetKey("options-page-gauge", value);
                Log.Info($"Options: page gauge changed to {value}.");
            },
        });
        page.Add(new OptionButtonOptions
        {
            Label = "Page screen",
            Description = "Opens a plugin screen on the start-up logo screen. Select swaps the logos, back closes it. This page should hide, and come back after it.",
            OnTriggeredAsync = () => ShowTestScreen("plugin page"),
        });
        page.Add(new OptionButtonOptions
        {
            Label = "Page button",
            Description = "Opens a modal over the plugin's own page.",
            OnTriggeredAsync = async () =>
            {
                var answer = await Modal.ShowChoice(new ModalChoiceOptions
                {
                    Text = "Plugin page button pressed.",
                    Options = ["OK"],
                });
                Log.Info($"Options: page modal closed with {answer}.");
            },
        });

        OptionsMenu.Page(OptionPageKey.ScreenSettings).Add(new OptionGaugeOptions
        {
            Label = "API Test gauge (1 to 10)",
            Description = "A plugin row with ten pips, placed before Hide Other Player Names.",
            Steps = 10,
            Value = Plugin.GetKey("options-gauge10", 4),
            DefaultValue = 4,
            InsertBefore = OptionRowKey.HideOtherPlayerNames,
            OnChanged = value =>
            {
                Plugin.SetKey("options-gauge10", value);
                Log.Info($"Options: ten step gauge changed to {value}.");
            },
        });
    }

    private IMainMenuEntry? _screenShortcut;

    private async Task ShowTestScreen(string from, MenuTransition transition = MenuTransition.Wipe)
    {
        Log.Info($"Screen: opening from the {from}.");
        var presses = await Widgets.Show(new TestScreen(Log, Check, transition));
        Log.Info($"Screen: closed with {presses} presses of select; back on the {from}.");
    }

    private async Task ShowTextTestScreen()
    {
        var screen = new TextTestScreen(Log);
        using var prompt = NavBar.AddEntry(new NavBarEntryOptions
        {
            Icon = NavBarIcon.Detail,
            Text = "Random Text",
            ShowWhen = _ => screen.IsOpen,
        });
        var calls = await Widgets.Show(screen);
        Log.Info($"Text screen: closed after {calls} calls of RandomText.");
    }

    private Action Test(string name, Func<Task> test) => () => _ = Run(name, test);

    private Task Run(string name, Func<Task> test) => Framework.Run(async () =>
    {
        Log.Info($"--- {name}: started ---");
        try
        {
            await test();
            Log.Info($"--- {name}: finished ---");
        }
        catch (Exception ex)
        {
            Log.Error($"FAIL: {name} threw.", ex);
        }
    });

    private void Check(string what, bool passed)
    {
        if (passed)
        {
            Log.Info($"PASS: {what}.");
        }
        else
        {
            Log.Error($"FAIL: {what}.");
        }
    }

    public void Dispose()
    {
        Battle.PlayerIntroStarted -= LogIntro;
        Battle.RoundStarted -= LogRound;
        Battle.RoundFightStarted -= LogRoundFight;
        Battle.KnockedOut -= LogKo;
        Battle.PreBattleFrame -= CountFrame;
        Battle.HitLanded -= LogHit;
        Battle.HitGuarded -= LogGuard;
        Battle.WallHit -= LogWallHit;
        Battle.WallBroken -= LogWallBreak;
        Battle.TimeUp -= LogTimeUp;
        Battle.RageChanged -= LogRageChanged;
        Battle.RageArtStarted -= LogRageArtStarted;
        Battle.RageArtEnded -= LogRageArtEnded;
        Battle.HeatStarted -= LogHeatStarted;
        Battle.HeatEnded -= LogHeatEnded;
        Game.ScreenChanged -= LogScreen;
        Game.OnlineStateChanged -= LogOnline;
        Framework.Update -= LogOnlineKind;
        Framework.Update -= LogPauses;
        Framework.Update -= LogMode;
        Audio.BGMStarted -= LogBGM;

        // The other entries are removed by Hemisphere when the plugin unloads.
        _menuEntry?.Dispose();
        _screenShortcut?.Dispose();
        _tab?.Dispose();
    }
}
