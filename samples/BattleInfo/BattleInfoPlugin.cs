using Hemisphere;
using Hemisphere.Data;
using Hemisphere.IoC;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Unreal.Core;
using PolarisStructs.Unreal.CoreUObject;

namespace BattleInfo;

/// <summary>
/// Checks PolarisStructs in game. On load it reads Unreal's name pool and object table; in battle it logs both
/// fighters once a second: fighter ID, side, HP, move frame and the Heat / Rage Art flags.
/// </summary>
public sealed unsafe class BattleInfoPlugin : IHemispherePlugin
{
    [PluginService] private IPluginLog Log { get; set; } = null!;
    [PluginService] private IBattle Battle { get; set; } = null!;

    private int? _lastLoggedFrame;
    private bool _reportedMissingModules;

    public string Name => "Battle Info";

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        LogUnrealState();
        Battle.PostBattleFrame += OnPostBattleFrame;
        Battle.OnPlayerIntroStarted += OnPlayerIntroStarted;
        Battle.OnRoundStarted += OnRoundStarted;
        Battle.OnKo += OnKo;
    }

    private void LogUnrealState()
    {
        var log = Log;
        try
        {
            // Index 0 of the name pool is always "None".
            log.Info($"FName 0 = \"{new FName().ToString()}\" (expect \"None\").");
            log.Info($"FName round trip: \"{FName.FromString("PolarisCharacterActor")}\".");

            var objects = FUObjectArray.Instance();
            log.Info($"UObjects: {objects->Count}.");
            for (var i = 0; i < 3; i++)
            {
                var obj = objects->GetObject(i);
                if (obj != null)
                    log.Info($"  [{i}] {obj->GetFullName()}");
            }

            var library = objects->FindObject("/Script/Polaris.Default__PolarisBlueprintLibrary");
            log.Info(library == null
                ? "PolarisBlueprintLibrary default object not found."
                : $"Found {library->GetFullName()}; GetBattleRound = 0x{(nint)library->FindFunction("GetBattleRound"):X}.");
        }
        catch (Exception ex)
        {
            log.Error($"Reading Unreal state failed: {ex}");
        }
    }

    private void OnPlayerIntroStarted(BattlePlayer player) => Log.Info($"Intro of {player} started.");

    private void OnRoundStarted(int round) => Log.Info($"Round {round} started.");

    private void OnKo(BattlePlayer player) => Log.Info($"{player} was knocked out.");

    private void OnPostBattleFrame(BattleFrameUpdate update)
    {
        var battle = BattleModule.Instance();
        var players = PlayerManager.Instance();
        
        if (battle == null || players == null)
        {
            if (!_reportedMissingModules)
                Log.Warning($"Battle frame without modules: battle {(nint)battle:X}, players {(nint)players:X}.");
            _reportedMissingModules = true;
            return;
        }

        // Log once a second, and straight away when the frame number restarts (new round or match).
        var frame = battle->FrameNumber;
        if (_lastLoggedFrame is { } last && frame >= last && frame - last < 60)
            return;

        _lastLoggedFrame = frame;
        var context = GameContext.Instance();
        var paused = context != null && context->IsBattlePaused;
        Log.Info($"Round {battle->Round}, frame {battle->FrameNumber}, mode {battle->BattleMode}, paused {paused}, players {players->GetCount()}");

        for (var id = 0; id < 2; id++)
        {
            var p = players->GetPlayer(id);
            if (p == null)
                continue;

            Log.Info(
                $"  P{id + 1}: fighter {p->FighterId}, side {p->Side}, HP {p->Health.FixedValue:F0}/{p->MaxHealth.FixedValue:F0}, " +
                $"move frame {p->MoveFrame}, attacking {p->IsAttackActive()}, heat {p->IsHeatActive()}, rage art {p->IsDoingRageArts()}, " +
                $"pos {p->BasePosition}");
        }
    }

    public void Dispose()
    {
        Battle.PostBattleFrame -= OnPostBattleFrame;
        Battle.OnPlayerIntroStarted -= OnPlayerIntroStarted;
        Battle.OnRoundStarted -= OnRoundStarted;
        Battle.OnKo -= OnKo;
    }
}
