using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary>
/// <see cref="IGameData"/>, shared by every plugin. The fighters and stages are the rows of the game's
/// <c>character_list.bin</c> and <c>stage_list.bin</c>; their codes come from the exe, which has one function for each.
/// The tables are read on the first engine frames on which the game has them.
/// </summary>
internal sealed unsafe class GameData : IGameData
{
    private readonly Framework _framework;

    private readonly Unlocks _unlocks;

    public GameData(Framework framework)
    {
        _framework = framework;
        _unlocks = new Unlocks(framework);
    }

    public GameDataList<Fighter> Fighters { get; } = new("fighter");

    public GameDataList<Stage> Stages { get; } = new("stage");

    public void Install()
    {
        if (DataTableManager.Addresses.Instance.Value == 0 || DataTableManager.Addresses.GetTable.Value == 0
            || FighterRow.Addresses.GetCode.Value == 0 || StageRow.Addresses.GetKey.Value == 0)
        {
            Logger.Warning("The game's fighter and stage lists can't be read on this game version: IGameData will stay empty.");
            return;
        }

        _framework.Update += OnUpdate;
    }

    private void OnUpdate(FrameworkUpdate update)
    {
        try
        {
            var manager = DataTableManager.Instance();
            if (manager == null)
            {
                return;
            }

            if (!Fighters.IsLoaded)
            {
                LoadFighters(manager->GetTable((int)DataTableId.Fighters));
            }

            if (!Stages.IsLoaded)
            {
                LoadStages(manager->GetTable((int)DataTableId.Stages));
            }

            if (Fighters.IsLoaded && Stages.IsLoaded)
            {
                _framework.Update -= OnUpdate;
            }
        }
        catch (Exception ex)
        {
            _framework.Update -= OnUpdate;
            Logger.Error("Reading the game's fighter and stage lists failed.", ex);
        }
    }

    private void LoadFighters(DataTable* table)
    {
        if (table == null || table->First == table->Last)
        {
            return;
        }

        var entries = new Entries<Fighter>("fighter");
        foreach (ref var row in table->Rows<FighterRow>())
        {
            var code = Marshal.PtrToStringAnsi((nint)FighterRow.GetCode(row.FighterId, true));
            var id = row.FighterId;
            entries.Add(id, code == FighterRow.UnknownCode ? null : code, row.Name.ToString(), row.NameTextId.ToString(),
                (c, dataCode, name) => new Fighter(id, c, dataCode, name, () => _unlocks.IsFighterUnlocked(id)), _framework);
        }

        entries.LoadInto(Fighters);
    }

    private void LoadStages(DataTable* table)
    {
        if (table == null || table->First == table->Last)
        {
            return;
        }

        var entries = new Entries<Stage>("stage");
        foreach (ref var row in table->Rows<StageRow>())
        {
            var code = Marshal.PtrToStringAnsi((nint)StageRow.GetKey(null, row.StageId));
            var id = row.StageId;
            entries.Add(id, code, row.Name.ToString(), row.NameTextId.ToString(),
                (c, dataCode, name) => new Stage(id, c, dataCode, name, () => _unlocks.IsStageUnlocked(id)), _framework);
        }

        entries.LoadInto(Stages);
    }

    /// <summary>Collects a table's rows, leaving out the ones that can't be looked up.</summary>
    private sealed class Entries<T>(string kind) where T : GameDataEntry
    {
        private readonly List<T> _entries = [];
        private readonly HashSet<int> _ids = [];
        private readonly HashSet<string> _codes = new(StringComparer.OrdinalIgnoreCase);

        public void Add(int id, string? code, string dataCode, string nameTextId, Func<string, string, Func<string>, T> create,
            Framework framework)
        {
            // The fighter table has one such row, for "all characters" on the leaderboards.
            if (string.IsNullOrEmpty(code))
            {
                Logger.Info($"Game data: left out {kind} {dataCode} (ID {id}), which has no code.");
                return;
            }

            if (_ids.Contains(id) || _codes.Contains(code))
            {
                Logger.Warning($"Game data: left out {kind} {dataCode} (ID {id}, {code}), a duplicate.");
                return;
            }

            _ids.Add(id);
            _codes.Add(code);
            _entries.Add(create(code, dataCode, new LocalisedName(framework, nameTextId, code).Get));
        }

        public void LoadInto(GameDataList<T> list)
        {
            list.Load(_entries);
            Logger.Info($"Game data: {_entries.Count} {kind}s: {string.Join(", ", _entries.Select(static e => $"{e.Id} {e.Code}"))}.");
        }
    }
}
