using Hemisphere;
using Hemisphere.Data;
using Hemisphere.Plugin.Services;

namespace ApiTest;

/// <summary>A small custom game mode: one-round matches against Kazuya, each on another stage, with a post menu that has an
/// option for each way to end a match, and for a few versions of the game's own end menu. Every second match has Arcade's
/// menus.</summary>
public sealed class ApiTestMode(IGameData gameData, IUnlocks unlocks, IModalGui modal, IPluginLog log) : CustomGameMode
{
    public override string Id => "api-test";

    public override async Task RunAsync(ModeContext ctx)
    {
        try
        {
            await Play(ctx);
        }
        finally
        {
            // Also runs when the player leaves from a match, which cancels the Battle call.
            log.Info($"Mode: over. Left from a match: {ctx.Ended.IsCancellationRequested}.");
        }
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
                    new BattleSetup
                    {
                        Menus = number % 2 == 0 ? BattleMenus.Arcade : BattleMenus.Versus,
                        StageText = $"API Test {number}",
                        OnCompleted = match =>
                        {
                            LogResult(match);
                            match.PostMenu =
                            [
                                new SelectableOption("Rematch", match.Rematch),
                                new SelectableOption("Next stage", match.End),
                                new SelectableOption("Show a modal", ShowModal),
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
                                new SelectableOption("End menu: too many", () =>
                                {
                                    match.PostMenu = null;
                                    match.EndMenu.Clear();

                                    // The last two should not show, and the log should have a warning.
                                    for (var i = 1; i <= EndMenu.MaxOptions + 2; i++)
                                    {
                                        match.EndMenu.Add(new SelectableOption($"Next stage ({i})", match.End));
                                    }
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
        Title = $"How many options? (1-{EndMenu.MaxOptions})",
        Text = "5",
        MaxLength = 2,
        OnCommitted = text =>
        {
            if (!int.TryParse(text, out var count) || count < 1 || count > EndMenu.MaxOptions)
            {
                log.Warning($"Mode: '{text}' is not a number from 1 to {EndMenu.MaxOptions}.");
                return;
            }

            log.Info($"Mode: the end menu gets {count} options.");
            match.PostMenu = null;
            match.EndMenu.Clear();
            for (var i = 1; i <= count; i++)
            {
                match.EndMenu.Add(new SelectableOption($"Next stage ({i})", match.End));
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

    private Stage NextStage(int match)
    {
        var stages = unlocks.GetStages();
        return stages.Count == 0 ? gameData.Stages["Arena"] : stages[(match - 1) % stages.Count];
    }
}
