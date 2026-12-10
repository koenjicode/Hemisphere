namespace Hemisphere.Plugin.Services;

/// <summary>Named addresses Hemisphere resolves at start-up from signatures. When a game patch moves code, a
/// Hemisphere update fixes the signature here and every plugin using the name keeps working.</summary>
public interface IGameAddresses : IHemisphereService
{
    /// <summary>Names that resolved.</summary>
    IReadOnlyCollection<string> Names { get; }

    /// <summary>Returns the address, or throws <see cref="KeyNotFoundException"/> if the name is unknown or
    /// did not resolve on this game version.</summary>
    nint this[string name] { get; }

    bool TryGet(string name, out nint address);
}

/// <summary>Names of the addresses Hemisphere ships.</summary>
public static class GameAddress
{
    /// <summary><c>void FEngineLoop::Tick(FEngineLoop* this)</c>: one engine frame on the game thread.</summary>
    public const string EngineLoopTick = "FEngineLoop.Tick";

    /// <summary><c>void Battle_UpdateFrame(bool, float)</c>: one simulated battle frame.</summary>
    public const string BattleUpdateFrame = "Battle.UpdateFrame";

    /// <summary><c>void MainMenu_BuildMenuTree(controller)</c>: fills the main menu controller's menu and item maps.
    /// Runs every time the main menu opens.</summary>
    public const string MainMenuBuildMenuTree = "MainMenu.BuildMenuTree";

    /// <summary><c>bool MainMenu_RunItemAction(context, item, bool* running)</c>: runs a main menu item's action
    /// when the player chooses it.</summary>
    public const string MainMenuRunItemAction = "MainMenu.RunItemAction";

    /// <summary><c>void* GameAlloc(size_t size)</c>: the allocator the game's standard containers use.</summary>
    public const string GameAlloc = "Game.Alloc";

    /// <summary><c>node* StdMap_InsertNode(map*, insert_position*, node*)</c>: links a new node into an MSVC
    /// <c>std::map</c> (std::_Tree) and rebalances it; also increments the map's size.</summary>
    public const string StdMapInsertNode = "StdMap.InsertNode";

    /// <summary><c>int* StdVectorInt_EmplaceReallocate(std::vector&lt;int&gt;*, int* where, const int* value)</c>:
    /// grows a full <c>std::vector&lt;int&gt;</c> and inserts one value.</summary>
    public const string StdVectorIntEmplaceReallocate = "StdVectorInt.EmplaceReallocate";

    /// <summary><c>bool Text_Lookup(manager, uint64 hash, FString textId, FText* out)</c>: resolves a game text id
    /// to its localized text; formats <c>err(id) @@@@</c> when the id is unknown. Takes ownership of
    /// <c>textId</c>.</summary>
    public const string TextLookup = "Text.Lookup";

    /// <summary><c>FText* FText_FromString(FText* out, const FString* text)</c>.</summary>
    public const string TextFromString = "FText.FromString";
}
