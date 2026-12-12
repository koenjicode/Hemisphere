using Hemisphere;
using Hemisphere.Plugin.Services;

namespace SuperSurvival;

/// <summary>For now: one match at a time against a random CPU on a random stage. Waves and health carried between
/// matches come later.</summary>
public sealed class SuperSurvivalMode(IUnlocks unlocks, IPluginLog log) : CustomGameMode
{
    // Placeholder text.
    private static readonly HelpModal Help = new("Super Survival Mode",
    [
        new HelpModalPage("Placeholder: what Super Survival is."),
        new HelpModalPage("Placeholder: how a run works.")
        {
            Header = "How to Play",
        },
    ]);

    public override string Id => "super-survival";

    public override GameMode Base => 

    public override async Task RunAsync(ModeContext ctx)
    {
        await ctx.ShowHelpOnce(Help);

        // Backing out of side select leads here again; backing out of the difficulty leaves the mode.
        while (await ctx.DifficultySelect() is { } difficulty)
        {
            var pick = await ctx.CharacterSelect();
            while (pick is not null)
            {
                switch (await ctx.Battle(NextMatch(pick, StartingCpuLevel(difficulty))))
                {
                    case AfterBattleChoice.CharacterSelect:
                        pick = await ctx.CharacterSelect(showSideSelect: false);
                        break;

                    case AfterBattleChoice.StageSelect:
                        // The stage is random here, so this is the next match with the same fighter.
                        break;

                    default:
                        return;
                }
            }
        }
    }

    /// <summary>CPU levels go from 0 to 4.</summary>
    private static int StartingCpuLevel(ModeDifficulty difficulty) => difficulty switch
    {
        ModeDifficulty.Easy => 0,
        ModeDifficulty.Hard => 4,
        _ => 2,
    };

    private BattleOptions NextMatch(CharacterPick pick, int cpuLevel)
    {
        var opponent = PickRandom(unlocks.GetFighters(), FighterId.Kazuya);
        var stage = PickRandom(unlocks.GetStages(), StageId.Arena);
        log.Info($"Next match: {pick.FighterId} ({pick.Side}) vs {opponent}, CPU level {cpuLevel}, on {stage}.");

        return new BattleOptions
        {
            Player1 = pick.ToFighter(),
            Player1Side = pick.Side,
            Player2 = new BattleFighter
            {
                FighterId = opponent,
                // The same fighter in the same costume would be hard to tell apart.
                CostumeType = opponent == pick.FighterId && pick.CostumeType == 0 ? 1 : 0,
                CpuLevel = cpuLevel,
            },
            StageId = stage,
        };
    }

    private static T PickRandom<T>(IReadOnlyList<T> options, T fallback) =>
        options.Count == 0 ? fallback : options[Random.Shared.Next(options.Count)];
}
