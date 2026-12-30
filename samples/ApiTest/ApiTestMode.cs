using PolarisStructs.Tekken.Battle;

namespace ApiTest;

/// <summary>A small custom game mode: one-round matches against Kazuya, each on another stage, with a post menu that has an
/// option for each way to end a match, and for a few versions of the game's own end menu. The pause menu has an option for each
/// thing a bind can do with the match. Every second match has Arcade's menus, with the pause menu edited instead of
/// replaced. Both menus can change how the next match handles pausing, the win streak and skipping intros. The first time, a video
/// plays before all that.</summary>
public sealed class ApiTestMode(IGameData gameData, IModalGui modal, IBattle battle, IAudio audio, IPluginLog log,
    IHemispherePluginInterface plugin)
    : CustomGameMode
{
    public const string SeenIntroKey = "seen-intro";

    // The game's opening movie. Its file has no sound: the game plays this BGM with it.
    private const string OpeningMovie = @"..\..\Content\Movies\usm\StartUp\Mov_UI_SU_OPmovie.usm";
    private const string OpeningBGM = "OP";

    // What "Rules of the next match" chose. PauseMenu, StageText and the rest are added for each match.
    private BattleSetup _rules = new();

    public override string Id => "api-test";

    public override async Task RunAsync(ModeContext ctx)
    {
        try
        {
            await PlayIntro(ctx);
            await Play(ctx);
        }
        finally
        {
            // Also runs when the player leaves from a match, which cancels the Battle call.
            log.Info($"Mode: over. Left from a match: {ctx.Ended.IsCancellationRequested}.");
        }
    }

    // Check: intro.usm in the plugin's folder, if there is one, plays with its own sound and without music. Then the opening movie
    // plays with its BGM, which pauses and starts over with it.
    private async Task PlayIntro(ModeContext ctx)
    {
        if (plugin.HasKey(SeenIntroKey))
        {
            log.Info("Mode: the video was already seen.");
            return;
        }

        var gameFolder = Path.GetDirectoryName(Environment.ProcessPath)!; // Polaris\Binaries\Win64
        var menu = PauseMenu.CreateVideoDefault();
        menu.InsertAfter(PauseMenuItem.SkipMovie, new PauseMenuOption("Play from the start", video => video.Restart()));
        if (File.Exists(Path.Combine(plugin.GetPluginDirectory, "intro.usm")))
        {
            await ctx.PlayVideo("intro.usm", new VideoSetup { PauseMenu = menu });
        }

        await ctx.PlayVideo(Path.Combine(gameFolder, OpeningMovie), new VideoSetup { PauseMenu = menu, BGM = audio.BGMs[OpeningBGM] });
        log.Info("Mode: PlayVideo returned.");
        plugin.SetKey(SeenIntroKey, true);
    }

    private async Task Play(ModeContext ctx)
    {
        while (await ctx.CharacterSelect() is { } pick)
        {
            log.Info($"Mode: picked {pick.Fighter.Name} on side {pick.Side}.");

            var number = 1; var pickAgain = false;
            while (!pickAgain)
            {
                var stage = NextStage(number);
                log.Info($"Mode: match {number} on {stage.Name}.");
                await ctx.Battle(
                    new BattleOptions
                    {
                        Player1 = pick.ToFighter(),
                        Player1Side = pick.Side,
                        Player2 = new BattleFighter { Fighter = gameData.Fighters["GRL"], CpuLevel = 0, MaxHealth = 60 },
                        Stage = stage,
                        RoundCount = 1,
                    },
                    _rules with
                    {
                        Menus = number % 2 == 0 ? BattleMenus.Arcade : BattleMenus.Versus,
                        StageText = $"API Test {number}",
                        PauseMenu = CreatePauseMenu(ctx, number % 2 == 0, () => pickAgain = true),
                        OnCompleted = match =>
                        {
                            LogResult(match);
                            match.PostMenu =
                            [
                                new SelectableOption("Rematch", match.Rematch),
                                new SelectableOption("Next stage", match.End),
                                new SelectableOption("Show a modal", ShowModal),
                                new SelectableOption("Rules of the next match", ChooseRules),
                                new SelectableOption("End menu: original", () => match.PostMenu = null),
                                new SelectableOption("End menu: edited", () =>
                                {
                                    match.PostMenu = null;
                                    EditEndMenu(match, () => { pickAgain = true; match.End(); });
                                }),
                                new SelectableOption("End menu: replaced", () =>
                                {
                                    match.PostMenu = null;
                                    match.EndMenu =
                                    [
                                        new SelectableOption("Next stage", match.End),
                                        EndMenuItem.RematchRandomStage,
                                        new EndMenuOption(EndMenuItem.Rematch, match.Rematch),
                                        EndMenuItem.MainMenu,
                                    ];
                                }),
                                new SelectableOption("End menu: choose how many", () => ChooseEndMenuSize(match)),
                                new SelectableOption("Character select", () => { pickAgain = true; match.End(); }),
                                new SelectableOption("Main menu", match.MainMenu),
                            ];
                        },
                    });
                log.Info("Mode: Battle returned.");
                number++;
            }
        }

        log.Info("Mode: backed out of side select.");
    }

    private PauseMenu CreatePauseMenu(ModeContext ctx, bool edited, Action pickAgain)
    {
        if (edited)
        {
            var menu = PauseMenu.CreateDefault(BattleMenus.Arcade);
            menu.Remove(PauseMenuItem.SoundOptions);
            menu.InsertAfter(PauseMenuItem.MoveList, new PauseMenuOption("Next stage", match => match.End()));
            menu.Bind(PauseMenuItem.CharacterSelect, match =>
            {
                pickAgain();
                match.End();
            });
            return menu;
        }

        PauseMenu pauseMenu = [];
        pauseMenu.Add(PauseMenuItem.MoveList);
        pauseMenu.Add(PauseMenuItem.ControllerSetup);
        pauseMenu.Add(PauseMenuItem.PhotoMode);
        pauseMenu.Add(new SelectableOption("Show a modal", ShowModal));
        pauseMenu.Add(new SelectableOption("Rules of the next match", ChooseRules));
        pauseMenu.Add(new PauseMenuOption("Modal, then resume", async match =>
        {
            await ShowModal();
            match.Resume();
        }));
        AddExtraPropertyTests(ctx, pauseMenu);
        pauseMenu.Add(new PauseMenuOption("Throw an exception", _ => throw new InvalidOperationException("On purpose.")));
        pauseMenu.Add(new PauseMenuOption("Choose how many", _ => ChoosePauseMenuSize(pauseMenu)));
        pauseMenu.Add(new PauseMenuOption("Restart match", match => match.Restart()));
        pauseMenu.Add(new PauseMenuOption("Next stage", match => match.End()));
        pauseMenu.Add(new PauseMenuOption(PauseMenuItem.CharacterSelect, match =>
        {
            pickAgain();
            match.End();
        }));
        pauseMenu.Add(new PauseMenuOption("Leave the mode", match => match.MainMenu()));
        pauseMenu.Add(PauseMenuItem.MainMenu);
        return pauseMenu;
    }

    // Each option queues one extra property on the fighter you control (or its opponent) and resumes; it runs on the first battle
    // frame after the unpause. Check by eye: the health bars, grey health, the weakened effect and HUD icon, and
    // Heihachi's Warrior Instinct and stocks (Eddy, Lidia, Heihachi, Clive). The log has the values before and after.
    private void AddExtraPropertyTests(ModeContext ctx, PauseMenu menu)
    {
        Add("Props: heal 30", self: true, ExtraPropertyId.Heal, 30);
        Add("Props: self damage 30", self: true, ExtraPropertyId.SelfDamage, 30);
        Add("Props: damage opponent 30", self: true, ExtraPropertyId.DamageOpponent, 30);
        Add("Props: remove own grey health", self: true, ExtraPropertyId.RemoveRecoverableHealth, 200);
        Add("Props: remove opponent's grey health", self: true, ExtraPropertyId.RemoveOpponentRecoverableHealth, 200);
        Add("Props: weaken opponent", self: false, ExtraPropertyId.Weaken, 1);
        Add("Props: remove opponent's weaken", self: false, ExtraPropertyId.Weaken, 0);
        Add("Props: add a stock", self: true, ExtraPropertyId.AddStocks, 1);
        Add("Props: Warrior Instinct on", self: true, ExtraPropertyId.WarriorInstinct, 1);
        Add("Props: Warrior Instinct off", self: true, ExtraPropertyId.WarriorInstinct, 0);

        void Add(string text, bool self, int id, int value) => menu.Add(new PauseMenuOption(text, match =>
        {
            var you = battle.LocalPlayer ?? battle.Players[0];
            var target = self ? you : you?.Opponent;
            if (target is null)
            {
                log.Warning("Props: no fighter to apply it to.");
                match.Resume();
                return;
            }

            log.Info($"Props: before 0x{id:X} ({value}) on {target}: {Describe(target)}.");
            var applied = ctx.ApplyExtraProperty(target, id, value);
            log.Info($"Props: queued {applied}.");
            match.Resume();
        }));
    }

    // Stocks and Warrior Instinct are not in Hemisphere's API, so they come straight from PolarisStructs.
    private static unsafe string Describe(BattlePlayer player)
    {
        var fighter = (Player*)player.Address;
        return fighter == null
            ? "not in battle"
            : $"health {player.Health:0}/{player.MaxHealth:0}, " +
              $"stocks >= 1 {fighter->CheckRequirement(MovesetRequirement.SelfStockLevelAtLeast, 1)}, " +
              $"Warrior Instinct {fighter->CheckRequirement(MovesetRequirement.SelfWarriorInstinct, 1)}";
    }

    // Adds options until the pause menu has as many as the player entered. They show the next time the player pauses.
    private Task ChoosePauseMenuSize(PauseMenu menu) => modal.ShowTextInput(new TextInputOptions
    {
        Title = "How many options?",
        MaxLength = 2,
        OnCommitted = text =>
        {
            if (!int.TryParse(text, out var count))
            {
                log.Warning($"Mode: '{text}' is not a number.");
                return;
            }

            log.Info($"Mode: the pause menu gets {count} options.");
            for (var i = menu.Count + 1; i <= count; i++)
            {
                menu.Add(new PauseMenuOption($"Resume ({i})", match => match.Resume()));
            }
        },
        OnCancelled = () => log.Info("Mode: the text entry was cancelled."),
    });

    private void EditEndMenu(FinishedMatch match, Action selectCharacter)
    {
        var menu = match.EndMenu;
        log.Info($"Mode: the game's end menu is {string.Join(", ", menu)}.");

        menu.Remove(EndMenuItem.StageSelect);
        menu.InsertAfter(EndMenuItem.Rematch, new SelectableOption("Next stage", match.End));
        menu.Bind(EndMenuItem.CharacterSelect, selectCharacter);
        menu.MoveToTop(EndMenuItem.CharacterSelect);
        menu.Add(new SelectableOption("Show a modal", ShowModal));

        log.Info($"Mode: the edited end menu is {string.Join(", ", menu)}.");
    }

    // Asks for a number and fills the end menu with that many options. Cancelling leaves the post menu as it was.
    private Task ChooseEndMenuSize(FinishedMatch match) => modal.ShowTextInput(new TextInputOptions
    {
        Title = $"How many options?",
        MaxLength = 2,
        OnCommitted = text =>
        {
            if (!int.TryParse(text, out var count) || count < 0)
            {
                log.Warning($"Mode: '{text}' is less than zero.");
                return;
            }

            log.Info($"Mode: the end menu gets {count} options.");
            match.PostMenu = null;
            match.EndMenu.Clear();
            for (var i = 1; i <= count; i++)
            {
                match.EndMenu.Add(new SelectableOption($"Option ({i})", match.End));
            }
        },
        OnCancelled = () => log.Info("Mode: the text entry was cancelled."),
    });

    private void LogResult(FinishedMatch match) =>
        log.Info($"Mode: match finished. Player won: {match.PlayerWon}, winner index: {match.WinnerIndex?.ToString() ?? "none"}, " +
                 $"health {match.Player1Health:0}% to {match.Player2Health:0}%.");

    // Doesn't end the match, so the menu it was picked on should take input again afterwards.
    private async Task ShowModal()
    {
        var answer = await modal.ShowChoice(new ModalChoiceOptions
        {
            Text = "The menu should take input again after this.",
            Options = ["OK", "Also OK"],
        });
        log.Info($"Mode: the modal returned {answer}.");
    }

    // Also on the post menu, because a match that cannot be paused has no other way back. A rematch keeps the old rules.
    private async Task ChooseRules()
    {
        (string Name, BattleSetup Rules)[] choices =
        [
            ("Normal", new BattleSetup()),
            ("Hold to pause", new BattleSetup { PauseMenuType = PauseMenuType.Hold }),
            ("No pausing", new BattleSetup { PauseMenuType = PauseMenuType.Disabled }),
            ("No win streak, no skipping", new BattleSetup { HideWinStreak = true, DisableIntroAndOutroSkipping = true }),
            ("Hide button help and version", new BattleSetup { HideButtonHelp = true, HideVersionInfo = true }),
            ("Hide battle status", new BattleSetup { HideBattleStatus = true }),
            ("My Tournament Settings", new BattleSetup { TournamentModeEnabled = true }),
        ];
        var answer = await modal.ShowChoice(new ModalChoiceOptions
        {
            Text = "Rules of the next match",
            Options = [.. choices.Select(choice => choice.Name)],
        });
        if (answer < 0 || answer >= choices.Length)
        {
            return;
        }

        _rules = choices[answer].Rules;
        log.Info($"Mode: the next match has the rules '{choices[answer].Name}'.");
    }

    private Stage NextStage(int match)
    {
        var stages = gameData.Stages.Where(s => s.IsUnlocked).ToList();
        return stages.Count == 0 ? gameData.Stages["Arena"] : stages[(match - 1) % stages.Count];
    }
}
