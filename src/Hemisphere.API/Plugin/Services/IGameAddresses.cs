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

    /// <summary><c>bool MainMenu_RunOnlineAction(context, item)</c>: the action of the main menu's online items. Without a
    /// connection it shows the "Online Mode" message and offers to log in. It waits inside the menu's fiber, so do not call
    /// it from managed code.</summary>
    public const string MainMenuRunOnlineAction = "MainMenu.RunOnlineAction";

    /// <summary><c>void MainMenu_UpdateDescription(controller)</c>: shows the description of what the main menu's
    /// cursor is on. Runs after every cursor move and when the menu is redrawn.</summary>
    public const string MainMenuUpdateDescription = "MainMenu.UpdateDescription";

    /// <summary><c>void MainMenu_NotifyDecide(controller)</c>: a main menu controller virtual (slot 0x14) that tells the
    /// menu widget what was chosen (<c>OnDecideMenuButton</c> and the like), before the item's action runs. The widget
    /// passes that on to the main menu stage, which starts its wipe. Runs inside the menu's fiber.</summary>
    public const string MainMenuNotifyDecide = "MainMenu.NotifyDecide";

    /// <summary><c>void MainMenu_ApplyOnlineLock(controller)</c>: greys out the main menu items that need a connection
    /// while there is none. Runs after the menu is built, and again when the game has connected.</summary>
    public const string MainMenuApplyOnlineLock = "MainMenu.ApplyOnlineLock";

    /// <summary>Where the main menu keeps the player's place for the next time it opens; data, not a function.</summary>
    public const string MainMenuSavedPosition = "MainMenu.SavedPosition";

    /// <summary><c>uint** g_onlineStatus</c>: pointer to an object that starts with the online service's status bits.</summary>
    public const string OnlineStatus = "Online.Status";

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

    /// <summary><c>FString* Text_FindString(void* unused, FString* out, const FString* key)</c>: the game's text for
    /// a key in the current language, or <c>[[&gt;&gt;&gt;&gt;&gt; ERROR: key &lt;&lt;&lt;&lt;&lt;]]</c>. Needs
    /// <see cref="TextManager"/> to be set.</summary>
    public const string TextFindString = "Text.FindString";

    /// <summary>The global text manager pointer (<c>void**</c>); null until the game has loaded its text.</summary>
    public const string TextManager = "Text.Manager";

    /// <summary><c>void SaveData_ApplyLanguage(SaveData* save)</c>: switches the game to the text language in the save
    /// data: the Unreal culture, then the text manager's tables and the text widgets on screen.</summary>
    public const string ApplyLanguage = "SaveData.ApplyLanguage";

    /// <summary><c>void FMemory_Free(void* p)</c>: frees memory from the engine's allocator (FString data and so on).</summary>
    public const string MemoryFree = "FMemory.Free";

    /// <summary><c>UObject* FWeakObjectPtr_Get(const FWeakObjectPtr*)</c>: the object, or null when it is gone.</summary>
    public const string WeakObjectPtrGet = "FWeakObjectPtr.Get";

    /// <summary><c>void ButtonHelp_Refresh(manager)</c>: redraws the navigation bar widget from the current entries.</summary>
    public const string ButtonHelpRefresh = "ButtonHelp.Refresh";

    /// <summary><c>void ButtonHelp_SetEntries(manager, const std::vector&lt;Entry&gt;*)</c>: replaces the navigation
    /// bar's entries, sorts them and redraws.</summary>
    public const string ButtonHelpSetEntries = "ButtonHelp.SetEntries";

    /// <summary><c>void ButtonHelp_SetById(manager, uint32 id)</c>: applies a preset from the button help table.</summary>
    public const string ButtonHelpSetById = "ButtonHelp.SetById";

    /// <summary><c>void ButtonHelp_SetByName(manager, const char* name)</c>: applies a preset by name.</summary>
    public const string ButtonHelpSetByName = "ButtonHelp.SetByName";

    /// <summary><c>void ButtonHelp_AddEntry(manager, int icon, const char* textId)</c>.</summary>
    public const string ButtonHelpAddEntry = "ButtonHelp.AddEntry";

    /// <summary><c>ButtonHelpManager* g_buttonHelp</c>: what fills the navigation bar (address of the pointer variable).</summary>
    public const string ButtonHelpManager = "ButtonHelp.Manager";

    /// <summary><c>void ButtonHelp_PushState(manager)</c>: saves the navigation bar's state.</summary>
    public const string ButtonHelpPushState = "ButtonHelp.PushState";

    /// <summary><c>void ButtonHelp_PopState(manager)</c>: restores the last saved state.</summary>
    public const string ButtonHelpPopState = "ButtonHelp.PopState";

    /// <summary><c>void UPolarisUMGButtonHelp::OnAddHelp(const FString&amp; icon, const FString&amp; text)</c>: the
    /// widget event that draws one navigation bar entry.</summary>
    public const string ButtonHelpWidgetOnAddHelp = "ButtonHelpWidget.OnAddHelp";

    /// <summary><c>DialogLauncher* g_dialogLauncher</c>: the game's choice modal launcher (address of the pointer
    /// variable). Behind <see cref="IModalGui"/>.</summary>
    public const string DialogLauncher = "Dialog.Launcher";

    /// <summary>The menu pad singleton's vtable (<c>+0x20</c> pressed, <c>+0x28</c> repeat, <c>+0x30</c> held bits).
    /// Used to keep screens still behind Hemisphere's modals.</summary>
    public const string MenuPadVtable = "MenuPad.Vtable";

    /// <summary><c>HelpDialogLauncher* g_helpDialogLauncher</c>: the game's help modal launcher (address of the
    /// pointer variable). Behind <see cref="IModalGui.ShowHelp(string)"/>.</summary>
    public const string HelpDialogLauncher = "HelpDialog.Launcher";

    /// <summary><c>HelpDialog* HelpDialog_Create()</c>: allocates the game's help modal object. Behind
    /// <see cref="IModalGui.ShowHelp(string)"/>.</summary>
    public const string HelpDialogCreate = "HelpDialog.Create";

    /// <summary><c>void HelpPages_Reserve(std::vector&lt;HelpPage&gt;*, size_t)</c>: reserves the help modal's page
    /// list. Behind <see cref="IModalGui.ShowHelp(HelpModal)"/>.</summary>
    public const string HelpDialogReservePages = "HelpDialog.ReservePages";

    /// <summary><c>void Dialog_OnFinished(int result, uint requestId)</c>: called by the dialog launcher when a modal
    /// closes, with the picked button (negative for cancel).</summary>
    public const string DialogFinished = "Dialog.OnFinished";

    /// <summary><c>void std::string::assign(std::string*, const char*, size_t)</c>, from the game's C++ runtime.</summary>
    public const string StdStringAssign = "Std.String.Assign";

    /// <summary><c>PadManager* g_padManager</c>: the game's pad state (address of the pointer variable). Per pad slot
    /// (0xC4 bytes from <c>+0x3B0</c>) it holds held, pressed and repeat button bits; menus read slot 3. Behind <see cref="IPadState"/>.</summary>
    public const string PadManager = "Pad.Manager";

    /// <summary><c>bool MenuPad_IsDecide(const uint32* bits)</c>: the decide bit of a menu button mask, honouring the
    /// game's decide/cancel swap setting.</summary>
    public const string MenuPadIsDecide = "MenuPad.IsDecide";

    /// <summary><c>bool MenuPad_IsCancel(const uint32* bits)</c>: as <see cref="MenuPadIsDecide"/>, for cancel.</summary>
    public const string MenuPadIsCancel = "MenuPad.IsCancel";

    /// <summary><c>void MainMenu_UpdateButtonHelp(controller)</c>: fills the navigation bar for the main menu.</summary>
    public const string MainMenuUpdateButtonHelp = "MainMenu.UpdateButtonHelp";

    /// <summary><c>void OptionsPage_Build(page_impl*)</c>: fills an Options page window and its widget from the page's row in
    /// the Options table.</summary>
    public const string OptionsPageBuild = "OptionsPage.Build";

    /// <summary><c>void OptionsPage_Destroy(page*, uint flags)</c>: the page window's scalar deleting destructor.</summary>
    public const string OptionsPageDestroy = "OptionsPage.Destroy";

    /// <summary><c>void OptionsPage_Select(page*, int index)</c>: moves the cursor of an Options page to a row.</summary>
    public const string OptionsPageSelect = "OptionsPage.Select";

    /// <summary><c>void OptionsPage_SetInvalid(page*, int index, bool invalid)</c>: greys a row of an Options page out.</summary>
    public const string OptionsPageSetInvalid = "OptionsPage.SetInvalid";

    /// <summary><c>void UPolarisUMGOptionSettings::AddOptionItem(widget, const FOptionItemDesc&amp;, int valueCount)</c>.</summary>
    public const string OptionsWidgetAddItem = "OptionsWidget.AddItem";

    /// <summary><c>void UPolarisUMGOptionSettings::SetValue(widget, int index, const FOptionItemDesc&amp;)</c>.</summary>
    public const string OptionsWidgetSetValue = "OptionsWidget.SetValue";

    /// <summary><c>void UPolarisUMGOptionSettings::Select(widget, int index)</c>.</summary>
    public const string OptionsWidgetSelect = "OptionsWidget.Select";

    /// <summary><c>void UPolarisUMGOptionSettings::SetInvalidFlag(widget, int index, bool invalid)</c>.</summary>
    public const string OptionsWidgetSetInvalid = "OptionsWidget.SetInvalid";

    /// <summary>The page's decide handler as the widget calls it: <c>void (closure*, const int* index)</c>.</summary>
    public const string OptionsPageDecideForward = "OptionsPage.DecideForward";

    /// <summary>The page's cursor handler as the widget calls it: <c>void (closure*, const int* index)</c>.</summary>
    public const string OptionsPageSelectForward = "OptionsPage.SelectForward";

    /// <summary>The page's value change check as the widget calls it: <c>bool (closure*, const int* index, const int* step)</c>.</summary>
    public const string OptionsPageAllowForward = "OptionsPage.AllowForward";

    /// <summary>The widget's callback for a pick in a row's popup list, forwarding to the page's std::function at +0x110.</summary>
    public const string OptionsPageSubDecideForward = "OptionsPage.SubDecideForward";

    /// <summary>The same for the cursor in a row's popup list, std::function at +0x150.</summary>
    public const string OptionsPageSubSelectForward = "OptionsPage.SubSelectForward";

    /// <summary>The pointer variable of the description bar at the bottom of the Options pages.</summary>
    public const string OptionsDescriptionBar = "Options.DescriptionBar";

    /// <summary><c>void SoundScreen_Update(screen*, void*, bool* moved, bool* changed, bool* decided, bool* closed)</c>: the
    /// per-frame input step of the Sound Settings screens. It reads the menu buttons straight from <see cref="PadManager"/>
    /// (menu slot pressed bits, +0x604) rather than through the menu pad, and moves its own cursor (+0x40, 0 to 6).</summary>
    public const string OptionsSoundScreenUpdate = "OptionsMenu.SoundScreenUpdate";

    /// <summary><c>void OptionsTopList_Build(list*)</c>: fills the top Options list from table 0x42's top rows (a copy in the
    /// list, +0x38, rows of 0x58) and adds each one to the widget.</summary>
    public const string OptionsTopListBuild = "OptionsTopList.Build";

    /// <summary>In the Options scene's loop, the branch that sends a picked top list entry the scene does not know to Game Option
    /// Settings: <c>mov dword [rbx+2Ch], 30h; jmp</c> (9 bytes), with the scene in rbx, its fiber in rsi and the entry's id in
    /// edi. The scene's check of its result (<c>cmp [rbx+2Ch], ebp</c>, 0 = show the list again) is 0x19 bytes on.</summary>
    public const string OptionsSceneUnknownEntry = "OptionsScene.UnknownEntry";

    /// <summary><c>OptionsPage* OptionsPage_Construct(void* memory)</c>: the constructor of the page window every settings
    /// screen uses (0x1C0 bytes, from <see cref="GameAlloc"/>). Vtable: +0x00 scalar deleting destructor, +0x10 open(fiber),
    /// +0x20 set page(id, 0), +0x30 frame in(fiber, bool with the title), +0x38 frame out(fiber, bool with the title).</summary>
    public const string OptionsPageConstruct = "OptionsPage.Construct";

    /// <summary><c>void Fiber_Wait(fiber*, int frames)</c>: what the game's screens call to wait inside their fiber.</summary>
    public const string FiberWait = "Fiber.Wait";

    /// <summary><c>int* OnlineMatchState()</c>: the online matching state (a lazily built static). Its first int is the
    /// match type (1 Ranked, 2 Quick, 3 Player), the second how matching started (3 for group matching).</summary>
    public const string OnlineMatchState = "Online.MatchState";

    /// <summary>Address of the game's screen fader pointer: the object that fades the screen to and from black.</summary>
    public const string ScreenFader = "Screen.Fader";
}
