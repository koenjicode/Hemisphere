using Hemisphere.Host.Logging;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary>What the player can pick, from the game's own checks (see tekken8_unlock_check_report.md). Behind
/// <see cref="Data.Fighter.IsUnlocked"/> and <see cref="Data.Stage.IsUnlocked"/>.</summary>
internal sealed unsafe class Unlocks(Framework framework)
{
    private bool _warnedFighters;
    private bool _warnedStages;

    public bool IsFighterUnlocked(int fighterId)
    {
        RequireGameThread();
        if (FighterRoster.Addresses.Instance.Value == 0 || FighterRoster.Addresses.IsAvailable.Value == 0)
        {
            WarnOnce(ref _warnedFighters, "fighters");
            return false;
        }

        var roster = FighterRoster.Instance();
        if (roster == null || !roster->IsAvailable(fighterId))
        {
            return false;
        }

        // Character select checks the DLC licence again when a pick is confirmed, and falls back to Paul.
        var context = GameContext.Instance();
        var licences = context == null ? null : context->FighterLicences;
        var checkLicence = licences != null && licences->Manager != null && FighterLicences.Addresses.Check.Value != 0;
        return !checkLicence || licences->Check(fighterId) == fighterId;
    }

    public bool IsStageUnlocked(int stageId)
    {
        RequireGameThread();
        if (StageManager.Addresses.Instance.Value == 0 || StageManager.Addresses.GetStageId.Value == 0
            || StageManager.Addresses.GetUnlockId.Value == 0 || StageManager.Addresses.IsSelectable.Value == 0
            || SaveData.Addresses.Instance.Value == 0 || UnlockBits.Addresses.GetState.Value == 0)
        {
            WarnOnce(ref _warnedStages, "stages");
            return false;
        }

        var manager = StageManager.Instance();
        var save = SaveData.Instance();
        if (manager == null || save == null)
        {
            return false;
        }

        var onlyFiltered = false;
        for (var row = 0; row < manager->RowCount; row++)
        {
            if (manager->GetStageId(row) == stageId && manager->IsSelectable(row, &onlyFiltered, true)
                && save->Unlocks.GetState(manager->GetUnlockId(row)) != UnlockBits.Locked)
            {
                return true;
            }
        }

        return false;
    }

    private static void WarnOnce(ref bool warned, string what)
    {
        if (!warned)
        {
            warned = true;
            Logger.Warning($"The unlocked {what} are not available on this game version: IsUnlocked is false for all of them.");
        }
    }

    private void RequireGameThread()
    {
        if (!framework.IsGameThread)
        {
            throw new InvalidOperationException("IsUnlocked can only be read on the game thread. Use IFramework.RunOnGameThread.");
        }
    }
}
