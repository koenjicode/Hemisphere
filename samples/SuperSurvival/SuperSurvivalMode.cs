using Hemisphere;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace SuperSurvival;

/// <summary>For now: matches in a row against random CPUs on random stages, until the player loses, which ends
/// the run. The player's health carries over from match to match. Waves come later.</summary>
public sealed class SuperSurvivalMode(IHemispherePluginInterface plugin, IGameData gameData, IUnlocks unlocks, IModalGui modal,
    IPluginLog log)
    : CustomGameMode
{
    private const string HelpSeenKey = "help-seen";

    // Placeholder text.
    private static readonly HelpModal Help = new()
    {
        Header = "Super Survival Mode",
        Pages =
        [
            new HelpModalPage
            {
                Description = "Super Survival Mode will put your perseverance to the test. In this game mode you'll fight against and endless wave of enemies until your health runs out."
            },
            new HelpModalPage
            {
                Header = "Special Enemies",
                Description = "Along the way, you may encounter special enemies, from ghosts to bosses, providing you a difficult challenge during your run."
            },
            new HelpModalPage
            {
                Header = "Notes on Super Survival Mode",
                Description = "In Super Survival Mode, use the character that you're most comfortable with and aim to defeat as many enemies as you can." +
                              " Winning matches will recover a small portion of your health, whilst defeating bosses and ghosts will recover larger amounts. " +
                              "Losing will restart you back to the beginning."
            },
        ],
    };

    public override string Id => "super-survival";

    public override GameMode Base => GameMode.Versus;

    public override async Task RunAsync(ModeContext ctx)
    {
        if (!plugin.GetKey(HelpSeenKey, false))
        {
            await modal.ShowHelp(Help).WaitAsync(ctx.Ended);
            plugin.SetKey(HelpSeenKey, true);
        }
        
        while (await ctx.DifficultySelect() is not null)
        {
            while (await ctx.CharacterSelect() is { } pick)
            {
                var stage = 1; var health = 100f; var inBattle = true;
                while (inBattle)
                {
                    var ui = new BattleUi
                    {
                        Menus = BattleMenus.Arcade, 
                        StageText = $"Fight {stage}"
                    };
                    switch (await ctx.Battle(NextMatch(pick, health, StartingCpuLevel(ctx.Difficulty)), ui))
                    {
                        case AfterBattleChoice.CharacterSelect: inBattle = false; break;
                        case AfterBattleChoice.Continue: stage++; health = ctx.LastBattle?.Player1Health ?? health; break;
                        default: return;
                    }
                }
            }
        }
    }

    /// <summary>A win shows the original win window and goes on; a loss ends the run with a menu of our own.</summary>
    public Task OnMatchFinished(FinishedMatch match)
    {
        if (match.PlayerWon)
        {
            return Task.CompletedTask;
        }

        match.PostMenu =
        [
            new SelectableOption("Character select", match.CharacterSelect),
            new SelectableOption("Main menu", async () =>
            {
                var answer = await modal.ShowChoice(new ModalChoiceOptions
                {
                    Text = "Return to the main menu?",
                    Options = ["Yes", "No"],
                    DefaultOption = 1,
                });
                if (answer == 0)
                {
                    match.MainMenu();
                }
            }),
        ];
        return Task.CompletedTask;
    }

    /// <summary>CPU levels go from 0 to 4.</summary>
    private static int StartingCpuLevel(ModeDifficulty difficulty) => difficulty switch
    {
        ModeDifficulty.Easy => 0,
        ModeDifficulty.Hard => 4,
        _ => 2,
    };

    private BattleOptions NextMatch(CharacterPick pick, float health, int cpuLevel)
    {
        // Paul and Arena are always there, should the game not have its unlocks ready.
        var opponent = PickRandom(unlocks.GetFighters(), gameData.Fighters["GRF"]);
        var stage = PickRandom(unlocks.GetStages(), gameData.Stages["Arena"]);
        log.Info($"Next match: {pick.Fighter.Name} ({pick.Side}, {health:0}% health) vs {opponent.Name}, CPU level {cpuLevel}, on {stage.Name}.");

        return new BattleOptions
        {
            Player1 = pick.ToFighter() with { StartHealth = health },
            Player1Side = pick.Side,
            Player2 = new BattleFighter
            {
                Fighter = opponent,
                // The same fighter in the same costume would be hard to tell apart.
                CostumeType = opponent == pick.Fighter && pick.CostumeType == 0 ? 1 : 0,
                CpuLevel = cpuLevel,
            },
            RoundCount = 1,
            Stage = stage,
        };
    }

    private static T PickRandom<T>(IReadOnlyList<T> options, T fallback) =>
        options.Count == 0 ? fallback : options[Random.Shared.Next(options.Count)];
}
