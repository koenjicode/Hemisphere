using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IUnlocks"/>, over the game's own checks (see tekken8_unlock_check_report.md).</summary>
[ScopedService(typeof(IUnlocks))]
internal sealed unsafe class Unlocks : IUnlocks
{
    // Fighter IDs are small (the DLC ones go up to 46, the story ones to 123).
    private const int FighterIdEnd = 128;

    private readonly Framework _framework;
    private readonly IPluginLog _log;

    [ServiceConstructor]
    public Unlocks(Framework framework, IPluginLog log)
    {
        _framework = framework;
        _log = log;
    }

    public IReadOnlyList<FighterId> GetFighters()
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

        var fighters = new List<FighterId>();
        for (var id = 0; id < FighterIdEnd; id++)
        {
            if (roster->IsAvailable(id) && (!checkLicence || licences->Check(id) == id))
            {
                fighters.Add((FighterId)id);
            }
        }

        return fighters;
    }

    public IReadOnlyList<StageId> GetStages()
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

        var stages = new List<StageId>();
        var onlyFiltered = false;
        for (var row = 0; row < manager->RowCount; row++)
        {
            if (!manager->IsSelectable(row, &onlyFiltered, true)
                || save->Unlocks.GetState(manager->GetUnlockId(row)) == UnlockBits.Locked)
            {
                continue;
            }

            var stage = manager->GetStageId(row);
            if (stage != 0xFF)
            {
                stages.Add((StageId)stage);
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
