using Hemisphere.Data;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IUnlocks"/>, over the game's own checks (see tekken8_unlock_check_report.md).</summary>
[ScopedService(typeof(IUnlocks))]
internal sealed unsafe class Unlocks : IUnlocks
{
    private readonly Framework _framework;
    private readonly GameData _gameData;
    private readonly IPluginLog _log;

    [ServiceConstructor]
    public Unlocks(Framework framework, GameData gameData, IPluginLog log)
    {
        _framework = framework;
        _gameData = gameData;
        _log = log;
    }

    public IReadOnlyList<Fighter> GetFighters()
    {
        RequireGameThread();
        if (FighterRoster.Addresses.Instance.Value == 0 || FighterRoster.Addresses.IsAvailable.Value == 0)
        {
            _log.Warning("The unlocked fighters are not available on this game version.");
            return [];
        }

        var roster = FighterRoster.Instance();
        if (roster == null)
        {
            return [];
        }

        // Character select checks the DLC licence again when a pick is confirmed, and falls back to Paul.
        var context = GameContext.Instance();
        var licences = context == null ? null : context->FighterLicences;
        var checkLicence = licences != null && licences->Manager != null && FighterLicences.Addresses.Check.Value != 0;

        var fighters = new List<Fighter>();
        foreach (var fighter in _gameData.Fighters)
        {
            if (roster->IsAvailable(fighter.Id) && (!checkLicence || licences->Check(fighter.Id) == fighter.Id))
            {
                fighters.Add(fighter);
            }
        }

        return fighters;
    }

    public IReadOnlyList<Stage> GetStages()
    {
        RequireGameThread();
        if (StageManager.Addresses.Instance.Value == 0 || StageManager.Addresses.GetStageId.Value == 0
            || StageManager.Addresses.GetUnlockId.Value == 0 || StageManager.Addresses.IsSelectable.Value == 0
            || SaveData.Addresses.Instance.Value == 0 || UnlockBits.Addresses.GetState.Value == 0)
        {
            _log.Warning("The unlocked stages are not available on this game version.");
            return [];
        }

        var manager = StageManager.Instance();
        var save = SaveData.Instance();
        if (manager == null || save == null)
        {
            return [];
        }

        var stages = new List<Stage>();
        var onlyFiltered = false;
        for (var row = 0; row < manager->RowCount; row++)
        {
            if (!manager->IsSelectable(row, &onlyFiltered, true)
                || save->Unlocks.GetState(manager->GetUnlockId(row)) == UnlockBits.Locked)
            {
                continue;
            }

            if (_gameData.Stages.TryGetById(manager->GetStageId(row), out var stage))
            {
                stages.Add(stage);
            }
        }

        return stages;
    }

    private void RequireGameThread()
    {
        if (!_framework.IsGameThread)
        {
            throw new InvalidOperationException("The unlock lists can only be read on the game thread.");
        }
    }
}
