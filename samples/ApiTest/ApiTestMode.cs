using Hemisphere;
using Hemisphere.Data;
using Hemisphere.Plugin.Services;

namespace ApiTest;

/// <summary>A small custom game mode: one-round matches against Kazuya, each on another stage, with a post menu that has an
/// option for each way to end a match.</summary>
public sealed class ApiTestMode(IGameData gameData, IUnlocks unlocks, IModalGui modal, IPluginLog log) : CustomGameMode
{
    public override string Id => "api-test";

    public override async Task RunAsync(ModeContext ctx)
    {
        while (await ctx.CharacterSelect() is { } pick)
        {
            log.Info($"Mode: picked {pick.Fighter.Name} on side {pick.Side}.");

            var match = 1;
            var choice = AfterBattleChoice.Continue;
            while (choice is AfterBattleChoice.Continue or AfterBattleChoice.StageSelect)
            {
                var stage = NextStage(match);
                log.Info($"Mode: match {match} on {stage.Name}.");
                choice = await ctx.Battle(
                    new BattleOptions
                    {
                        Player1 = pick.ToFighter(),
                        Player1Side = pick.Side,
                        Player2 = new BattleFighter { Fighter = gameData.Fighters["GRL"], CpuLevel = 0, MaxHealth = 60 },
                        Stage = stage,
                        RoundCount = 1,
                    },
                    new BattleUi { StageText = $"API Test {match}" });
                log.Info($"Mode: Battle returned {choice}; last battle: {ctx.LastBattle?.ToString() ?? "none"}.");
                match++;
            }

            if (choice == AfterBattleChoice.MainMenu)
            {
                return;
            }
        }

        log.Info("Mode: backed out of side select.");
    }

    /// <summary>Raised for this plugin's matches only; sets the post menu.</summary>
    public Task OnMatchFinished(FinishedMatch match)
    {
        log.Info($"Mode: match finished. Player won: {match.PlayerWon}, winner index: {match.WinnerIndex?.ToString() ?? "none"}, " +
                 $"health {match.Player1Health:0}% to {match.Player2Health:0}%.");

        match.PostMenu =
        [
            new SelectableOption("Rematch", match.Rematch),
            new SelectableOption("Next stage", match.Continue),
            new SelectableOption("Show a modal", ShowModal),
            new SelectableOption("Original menu", () => match.PostMenu = null),
            new SelectableOption("Character select", match.CharacterSelect),
            new SelectableOption("Main menu", match.MainMenu),
        ];
        return Task.CompletedTask;
    }

    // Doesn't end the match, so the post menu should open again afterwards.
    private async Task ShowModal()
    {
        var answer = await modal.ShowChoice(new ModalChoiceOptions
        {
            Text = "The post menu should open again after this.",
            Options = ["OK", "Also OK"],
        });
        log.Info($"Mode: the post menu's modal returned {answer}.");
    }

    private Stage NextStage(int match)
    {
        var stages = unlocks.GetStages();
        return stages.Count == 0 ? gameData.Stages["Arena"] : stages[(match - 1) % stages.Count];
    }
}
