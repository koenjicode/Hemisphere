using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Host-wide hooks behind <see cref="IMainMenu"/>.
/// <list type="bullet">
/// <item>After the game builds the main menu tree (every time the main menu opens), every registered entry is added
/// as a real item: a node in the controller's item map plus its id in the target menu's item list. The game then
/// draws it, moves the cursor over it and decides it like any of its own items.</item>
/// <item>When an item is decided, the game runs its action, a <c>std::function</c>. Hemisphere's items have one of its
/// own: it raises the entry's <see cref="IMainMenuItem.OnTriggered"/> and reports success without a mode change, so the
/// menu stays put. When the entry needs a connection that is not there, it goes on to the action of the game's own
/// online items instead, which shows the "Online Mode" message and offers to log in.</item>
/// <item>After every cursor move the game updates the description line. That call tells which item the cursor is on;
/// when it arrives on one of Hemisphere's, the next engine tick raises <see cref="IMainMenuItem.OnHovered"/>.</item>
/// <item>Plugin tabs (<see cref="IMainMenu.AddTab(Hemisphere.Utility.HemisphereText)"/>) are added the same way, as a menu node plus their id at the
/// end of the controller's tab list, in creation order and only while an entry is in them: the game expects every
/// tab to have items.</item>
/// <item>Bottom bar buttons (<see cref="IMainMenu.AddShortcut"/>, the game's "shortcuts") are items too: their id goes
/// into the controller's shortcut list instead of a menu's item list, before Quit unless placed after another
/// button. The game sends unknown shortcut ids to the widget with the News icon.</item>
/// <item>After the menu is built, and again once the game has connected, the game sets which items are available with
/// and without a connection. In the Online tab it does that for every item in the list, so each time it has, the
/// entries get their own state back.</item>
/// <item>Items and tabs only carry text ids (<c>HEMI_MENU_&lt;id&gt;</c>, <c>HEMI_MENU_&lt;id&gt;_DESC</c>,
/// <c>HEMI_TAB_&lt;id&gt;</c>); when the game looks one up, the result is replaced with the entry's label or
/// description, or the tab's title.</item>
/// </list>
/// Layouts below are from static analysis of the game build with PE timestamp 1794591136.
/// </summary>
internal sealed unsafe class MainMenuHooks
{
    /// <summary>First item id handed to plugin entries; the game's own item ids are below 0x30.</summary>
    public const int FirstItemId = 0x4000;

    /// <summary>First menu id handed to plugin tabs; the game's own menu ids are below 10 (sub menus are also sent
    /// to the widget as id + 1000).</summary>
    public const int FirstTabId = 100;

    private const string TextIdPrefix = "HEMI_MENU_";
    private const string TabTextIdPrefix = "HEMI_TAB_";
    private const string DescriptionSuffix = "_DESC";

    // Main menu controller.
    private const int FocusOffset = 0x8C;    // int: what the cursor is in (0 = menu, 1 = bottom bar, 2 and 3 = panels)
    private const int MenuStackOffset = 0xB0; // std::vector<MenuDef*>*: the open tab and its sub menus, last is current
    private const int ShortcutCursorOffset = 0x13C; // int: cursor index in the bottom bar
    private const int TabIdsOffset = 0xD0;   // std::vector<int>: menu ids of the tabs, in order
    private const int ShortcutIdsOffset = 0x148; // std::vector<int>: item ids of the bottom bar, in order
    private const int QuitShortcutId = 0x26;
    private const int FocusMenu = 0;
    private const int FocusShortcuts = 1;
    private const int MenuMapOffset = 0x128; // std::map<int, MenuDef>
    private const int ItemMapOffset = 0x188; // std::map<int, ItemDef>

    // Main menu controller: what was picked. When an item with a next mode is chosen, the controller copies the
    // item's mode, parameter and two flags here and sets Decided; its loop then plays the exit (the Assist Setting
    // prompt the flag asks for, closing the menu), sets Finished, and the main menu scene turns mode + parameter into the next
    // game mode (Versus 6 with 1 / 2 / 3 = the three versus modes).
    private const int ControllerNextMode = 0x30;   // int
    private const int ControllerNextParam = 0x34;  // int
    private const int ControllerFinished = 0x38;   // bool: the menu loop has ended
    private const int ControllerDecided = 0x39;    // bool: an item with a next mode was chosen
    private const int ControllerAssistSetting = 0x51; // bool: copied from ItemAssistSetting
    private const int ControllerExtraHelp = 0x53;  // bool: copied from ItemExtraHelp

    // Where the menu was when it last closed, which the next one goes back to without checking that it still exists.
    private const int SavedTab = 0x00;       // int: index in the tab list
    private const int SavedFocus = 0x04;     // int, as FocusOffset
    private const int SavedCursors = 0x30;   // std::vector<int>: in a menu, the item and then the sub menu's item; else one cursor
    private const int FavoritesMenuId = 1;   // its items are added after the build

    // MSVC std::_Tree: the map holds { head, size }; head is a nil sentinel whose parent is the root.
    private const int NodeLeft = 0x00;
    private const int NodeParent = 0x08;
    private const int NodeRight = 0x10;
    private const int NodeIsNil = 0x19; // +0x18 is the color; 0 (red) for a new node
    private const int NodeKey = 0x20;
    private const int NodeValue = 0x28;
    private const int ItemNodeSize = 0x90; // node header + key + ItemDef, as the game allocates it
    private const int MenuNodeSize = 0x58; // node header + key + MenuDef

    // MenuDef (map value, 0x30 bytes).
    private const int MenuId = 0x00;          // int
    private const int MenuCursor = 0x04;      // int: cursor index in the item list
    private const int MenuTitleTextId = 0x08; // const char*
    private const int MenuItemIds = 0x10;     // std::vector<int>: first, last, end
    private const int MenuFlag = 0x28;        // bool, unknown; sub menus copy the game's own sub menu's value
    private const int GameSubMenuId = 4;      // a game sub menu (opened from an Offline tab item), used as template

    // Status bits the game requires before it treats the player as online.
    private const uint OnlineStatusBits = 0x154F;

    // What an item gets before the game's online action runs for it without a connection. The action picks the place to go
    // to after logging in by these; this pair's is the main menu. When the player agrees to log in, the action changes
    // the parameter to the one for the title sequence, which logs in; otherwise it refuses and the menu stays.
    private const int LogInMode = 4;
    private const int LogInParam = 0xB;

    // FText's data object (ITextData): vtable slot of `const FString& GetDisplayString()`.
    private const int TextDataGetDisplayString = 2;

    // ItemDef (map value, 0x68 bytes).
    private const int ItemNextMode = 0x00;     // int: mode to switch to after the action (0 = none)
    private const int ItemNextParam = 0x04;    // int: sub choice for the mode (versus: 1 PvP, 2 PvCPU, 3 CPUvCPU)
    private const int ItemLabelTextId = 0x08;  // const char*
    private const int ItemDescTextId = 0x10;   // const char*
    private const int ItemEnabled = 0x18;      // bool: false shows the "not available" message
    private const int ItemSelectableA = 0x19;  // bool: selectable (one of two modes, picked by the controller)
    private const int ItemSelectableB = 0x1A;  // bool: selectable (other mode)
    private const int ItemNewIcon = 0x1F;      // bool
    private const int ItemEventIcon = 0x20;    // bool: the clock; fades with the new icon when both are on
    private const int ItemEventBanner = 0x21;  // bool: only sent when the game updates the item, so MainMenuBanners shows it
    private const int ItemAssistSetting = 0x1D; // bool: shows the Assist Setting prompt before leaving (until it was seen)
    private const int ItemExtraHelp = 0x1E;    // bool: shows a first-time help before leaving (one item uses it)
    private const int ItemLocked = 0x22;       // bool: drawn greyed out; the cursor still reaches it and ItemEnabled decides what choosing does
    private const int ItemChildMenu = 0x24;    // int: 0 = leaf
    private const int ItemActionImpl = 0x60;   // std::function implementation pointer (null = no action)

    [Function(CallingConventions.Microsoft)]
    public delegate void BuildMenuTreeFn(nint controller);

    // bool return kept as byte so the delegate stays blittable.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte ItemActionFn(nint item);

    [Function(CallingConventions.Microsoft)]
    public delegate void UpdateDescriptionFn(nint controller);

    [Function(CallingConventions.Microsoft)]
    public delegate void ApplyOnlineLockFn(nint controller);

    [Function(CallingConventions.Microsoft)]
    public delegate void NotifyDecideFn(nint controller);

    [Function(CallingConventions.Microsoft)]
    public delegate byte TextLookupFn(nint manager, ulong hash, nint textId, nint text);

    private readonly Lock _gate = new();
    private readonly SortedDictionary<int, MainMenuEntry> _entries = [];

    // Text id strings given to the game, by item id. The game keeps raw pointers to them in its ItemDefs, which can
    // outlive the entry, so they are never freed. One pair per item id; ids are never reused.
    private readonly Dictionary<int, (nint Label, nint Description)> _textIds = [];
    private readonly SortedDictionary<int, MainMenuTab> _tabs = [];
    private readonly Dictionary<int, nint> _tabTextIds = [];
    private readonly Dictionary<int, int> _subMenuParents = []; // sub menu id -> parent item id
    private int _nextTabId = FirstTabId;

    // Other host services' text ids (prefix + int id), resolved by the same lookup hook.
    private readonly List<(string Prefix, Func<int, string?> Resolve)> _textSources = [];

    // The game's own text ids with another text for now. Never changed in place: the lookup hook reads it without a lock.
    private Dictionary<string, string>? _replacedTexts;

    private int _nextItemId = FirstItemId;

    // The controller that built its menus last: the live one while the main menu scene runs.
    private nint _controller;
    private bool _menusLogged;

    // The entries' items in the live controller's item map, with what their state was when the menu was built.
    private BuiltItem[] _builtItems = [];
    private bool _builtOnline;

    private uint** _onlineStatus;

    private nint _savedPosition;
    private ShownMenu[] _shownTabs = [];   // the tabs of the last menu that was built, in order
    private int[] _shownShortcuts = [];    // the bottom bar's items in that menu

    /// <summary>A tab of a menu that was built. Plugin tabs have a title: a reloaded plugin's tab has a new id.</summary>
    private sealed record ShownMenu(int Id, string? Title, int[] Items);

    // Title text id -> menu id of the game's tabs whose title was not logged yet; null when there are none.
    private Dictionary<string, int>? _untitledTabs;

    private int _hoveredItem;  // item id under the cursor, 0 when it is on none
    private int _pendingHover; // plugin item id the cursor just moved onto, until the next engine tick raises it

    private Hook<BuildMenuTreeFn>? _buildMenuTree;
    private ItemActionFn? _itemActionHandler; // referenced so the GC cannot collect it while native code may call it
    private nint _itemAction; // the std::function implementation every entry's item points at
    private bool _canPromptLogIn;
    private Hook<UpdateDescriptionFn>? _updateDescription;
    private Hook<ApplyOnlineLockFn>? _applyOnlineLock;
    private Hook<NotifyDecideFn>? _notifyDecide;
    private MainMenuEntry? _wipedEntry; // chosen with the wipe; uncovered once its handlers and screens are done
    private Hook<TextLookupFn>? _textLookup;
    private delegate* unmanaged<nuint, nint> _alloc;
    private delegate* unmanaged<nint, nint, nint, nint> _insertNode;
    private delegate* unmanaged<nint, int*, int*, int*> _emplaceReallocate;
    private delegate* unmanaged<nint, FString*, nint> _textFromString;

    /// <summary>True when entries can be added to the main menu on this game version.</summary>
    public bool IsInstalled { get; private set; }

    public void Install(GameAddresses addresses, Framework.Framework framework)
    {
        _framework = framework;
        GameText.Install(addresses);
        GameLanguageSwitch.Install(addresses);

        if (addresses.TryGet(GameAddress.TextLookup, out var textLookup)
            && addresses.TryGet(GameAddress.TextFromString, out var textFromString))
        {
            _textFromString = (delegate* unmanaged<nint, FString*, nint>)textFromString;
            _textLookup = new Hook<TextLookupFn>(textLookup, OnTextLookup);
            _textLookup.Enable();
        }
        else
        {
            Logger.Warning("No text lookup hook: Hemisphere's menu and navigation bar text will show text ids instead.");
        }

        if (!addresses.TryGet(GameAddress.MainMenuBuildMenuTree, out var buildMenuTree)
            || !addresses.TryGet(GameAddress.GameAlloc, out var alloc)
            || !addresses.TryGet(GameAddress.StdMapInsertNode, out var insertNode)
            || !addresses.TryGet(GameAddress.StdVectorIntEmplaceReallocate, out var emplaceReallocate))
        {
            Logger.Warning("No main menu hooks: IMainMenu entries will not appear.");
            return;
        }

        _alloc = (delegate* unmanaged<nuint, nint>)alloc;
        _insertNode = (delegate* unmanaged<nint, nint, nint, nint>)insertNode;
        _emplaceReallocate = (delegate* unmanaged<nint, int*, int*, int*>)emplaceReallocate;

        addresses.TryGet(GameAddress.MainMenuRunOnlineAction, out var runOnlineAction);
        if (!CreateItemAction(buildMenuTree, runOnlineAction))
        {
            Logger.Warning("Could not create the main menu item action: IMainMenu entries will not appear.");
            return;
        }

        _buildMenuTree = new Hook<BuildMenuTreeFn>(buildMenuTree, OnBuildMenuTree);
        _buildMenuTree.Enable();
        IsInstalled = true;

        if (addresses.TryGet(GameAddress.MainMenuUpdateDescription, out var updateDescription))
        {
            _updateDescription = new Hook<UpdateDescriptionFn>(updateDescription, OnUpdateDescription);
            _updateDescription.Enable();
            framework.Update += RaisePendingHover;
        }
        else
        {
            Logger.Warning("No main menu cursor hook: IMainMenuItem.OnHovered will not be raised.");
        }

        if (!addresses.TryGet(GameAddress.MainMenuSavedPosition, out _savedPosition))
        {
            Logger.Warning("No saved main menu position: the menu can open on no tab after a plugin's tab is removed.");
        }

        if (addresses.TryGet(GameAddress.OnlineStatus, out var onlineStatus))
        {
            _onlineStatus = (uint**)onlineStatus;
        }
        else
        {
            Logger.Warning("No online status: main menu entries that require internet access will stay disabled.");
        }

        // Without the status, a connected player would be sent through the log in flow.
        _canPromptLogIn = runOnlineAction != 0 && _onlineStatus != null;
        if (!_canPromptLogIn)
        {
            Logger.Warning("No main menu log in prompt: entries that require internet access act as disabled without it.");
        }

        if (addresses.TryGet(GameAddress.MainMenuNotifyDecide, out var notifyDecide))
        {
            _notifyDecide = new Hook<NotifyDecideFn>(notifyDecide, OnNotifyDecide);
            _notifyDecide.Enable();
        }
        else
        {
            Logger.Warning("No main menu decide hook: MainMenuItemOptions.Transition has no effect.");
        }

        if (addresses.TryGet(GameAddress.MainMenuApplyOnlineLock, out var applyOnlineLock))
        {
            _applyOnlineLock = new Hook<ApplyOnlineLockFn>(applyOnlineLock, OnApplyOnlineLock);
            _applyOnlineLock.Enable();
        }
        else
        {
            Logger.Warning("No main menu online lock hook: the game decides which entries in the Online tab are enabled.");
        }

        Logger.Info("Main menu hooks installed.");
    }

    /// <summary>Lets another host service resolve its own text ids, <paramref name="prefix"/> followed by an int id,
    /// through the text lookup hook. Call before the game can look one up.</summary>
    public void AddTextSource(string prefix, Func<int, string?> resolve)
    {
        lock (_gate)
        {
            _textSources.Add((prefix, resolve));
        }
    }

    /// <summary>Shows <paramref name="value"/> wherever the game looks up one of its own text ids, until this is called again
    /// with null. What is already on screen doesn't change.</summary>
    public void ReplaceText(string textId, string? value)
    {
        lock (_gate)
        {
            var texts = _replacedTexts is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new(_replacedTexts, StringComparer.Ordinal);
            if (value is null)
            {
                texts.Remove(textId);
            }
            else
            {
                texts[textId] = value;
            }

            Volatile.Write(ref _replacedTexts, texts.Count == 0 ? null : texts);
        }
    }

    private string? FindReplacedText(FString textId) =>
        Volatile.Read(ref _replacedTexts) is { } texts && textId.Data != null && textId.Num > 1
            ? texts.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(new ReadOnlySpan<char>(textId.Data, textId.Num - 1), out var value) ? value : null
            : null;

    private bool TryResolveSourceText(FString textId, out Func<int, string?>? resolve, out int id)
    {
        resolve = null;
        id = 0;
        if (textId.Data == null || textId.Num <= 1)
        {
            return false;
        }

        var value = new ReadOnlySpan<char>(textId.Data, textId.Num - 1);
        lock (_gate)
        {
            foreach (var (prefix, source) in _textSources)
            {
                if (value.StartsWith(prefix, StringComparison.Ordinal)
                    && int.TryParse(value[prefix.Length..], out id))
                {
                    resolve = source;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Reserves a new item id and the text ids that go with it.</summary>
    public int AllocateItemId()
    {
        lock (_gate)
        {
            var itemId = _nextItemId++;
            _textIds[itemId] = (
                Marshal.StringToHGlobalAnsi($"{TextIdPrefix}{itemId}"),
                Marshal.StringToHGlobalAnsi($"{TextIdPrefix}{itemId}{DescriptionSuffix}"));
            return itemId;
        }
    }

    /// <summary>Reserves a new tab id and the text id that goes with it.</summary>
    public int AllocateTabId()
    {
        lock (_gate)
        {
            var tabId = _nextTabId++;
            _tabTextIds[tabId] = Marshal.StringToHGlobalAnsi($"{TabTextIdPrefix}{tabId}");
            return tabId;
        }
    }

    /// <summary>Reserves a menu id for the sub menu of a plugin entry. It shares the tab id range; its title is the
    /// parent's label.</summary>
    public int AllocateSubMenuId(int parentItemId)
    {
        lock (_gate)
        {
            var menuId = _nextTabId++;
            _subMenuParents[menuId] = parentItemId;
            return menuId;
        }
    }

    /// <summary>True for the menu ids of sub menus, the game's own and plugin entries'.</summary>
    public bool IsSubMenu(int menuId)
    {
        lock (_gate)
        {
            return menuId is 4 or 5 or 8 || _subMenuParents.ContainsKey(menuId);
        }
    }

    public void Add(MainMenuTab tab)
    {
        lock (_gate)
        {
            _tabs[tab.MenuId] = tab;
        }
    }

    public void Remove(MainMenuTab tab)
    {
        lock (_gate)
        {
            _tabs.Remove(tab.MenuId);
        }
    }

    public void Add(MainMenuEntry entry)
    {
        lock (_gate)
        {
            _entries[entry.ItemId] = entry;
        }
    }

    public void Remove(MainMenuEntry entry)
    {
        lock (_gate)
        {
            _entries.Remove(entry.ItemId);
        }
    }

    private MainMenuEntry? Find(int itemId)
    {
        lock (_gate)
        {
            return _entries.GetValueOrDefault(itemId);
        }
    }

    private void OnBuildMenuTree(nint controller)
    {
        _builtItems = []; // they belong to the menu that is being replaced
        Banners?.Expect([]);
        _wipedEntry = null;
        MenuReplaced?.Invoke();
        _buildMenuTree!.Original(controller);
        Volatile.Write(ref _controller, controller);
        _hoveredItem = 0; // a new menu: the item the cursor starts on counts as hovered again

        try
        {
            AddEntries(controller);
        }
        catch (Exception ex)
        {
            Logger.Error("Adding entries to the main menu failed.", ex);
        }

        try
        {
            CorrectSavedPosition(controller);
        }
        catch (Exception ex)
        {
            Logger.Error("Correcting the main menu's saved position failed.", ex);
        }
    }

    /// <summary>
    /// The game is about to put the player back where the last menu closed, by index: the tab, then the cursors. A plugin that was
    /// turned off or on meanwhile can have changed what is there. This finds the same tab and item again; when the tab is gone
    /// the last one is opened, and when the item is gone the cursor stays within the list.
    /// </summary>
    private void CorrectSavedPosition(nint controller)
    {
        var (oldTabs, oldShortcuts) = (_shownTabs, _shownShortcuts);
        var menus = controller + MenuMapOffset;
        ShownMenu[] tabs;
        lock (_gate)
        {
            tabs = Array.ConvertAll(ReadIds(controller + TabIdsOffset), id => new ShownMenu(
                id,
                _tabs.TryGetValue(id, out var tab) ? tab.Title.Resolve() : null,
                FindValue(menus, id) is var menu and not 0 ? ReadIds(menu + MenuItemIds) : []));
        }

        var shortcuts = ReadIds(controller + ShortcutIdsOffset);
        (_shownTabs, _shownShortcuts) = (tabs, shortcuts);
        if (_savedPosition == 0 || tabs.Length == 0)
        {
            return;
        }

        var saved = *(int*)(_savedPosition + SavedTab);
        if (saved < 0)
        {
            return;
        }

        var old = saved < oldTabs.Length ? oldTabs[saved] : null;
        var index = old is null ? saved : Array.FindIndex(tabs, t => t.Id == old.Id);
        if (index < 0 && old!.Title is { } title)
        {
            index = Array.FindIndex(tabs, t => t.Title == title);
        }

        var isGone = index < 0 || index >= tabs.Length;
        index = isGone ? tabs.Length - 1 : index;
        if (index != saved)
        {
            *(int*)(_savedPosition + SavedTab) = index;
            Logger.Info($"Main menu: tab {saved} {(isGone ? "is gone" : "has moved")}, opening tab {index}.");
        }

        // The cursors: one, or two in a sub menu. There are none before the first menu has closed.
        var cursors = *(int**)(_savedPosition + SavedCursors);
        var last = (int**)(_savedPosition + SavedCursors + sizeof(nint));
        var count = cursors == null ? 0 : (int)(*last - cursors);
        if (count == 0)
        {
            return;
        }

        switch (*(int*)(_savedPosition + SavedFocus))
        {
            case FocusShortcuts:
                cursors[0] = FindCursor(cursors[0], oldShortcuts, shortcuts, out _);
                break;

            case FocusMenu when isGone:
                cursors[0] = 0;
                *last = cursors + 1;
                break;

            case FocusMenu when tabs[index].Id != FavoritesMenuId:
                var items = tabs[index].Items;
                cursors[0] = FindCursor(cursors[0], old?.Items ?? items, items, out var isSame);
                if (count < 2)
                {
                    break;
                }

                // The game opens the item's sub menu again, so it has to be the same item and still have one.
                var item = isSame ? FindValue(controller + ItemMapOffset, items[cursors[0]]) : 0;
                var child = item == 0 ? 0 : *(int*)(item + ItemChildMenu);
                var subMenu = child == 0 ? 0 : FindValue(menus, child);
                var subItems = subMenu == 0 ? 0 : ReadIds(subMenu + MenuItemIds).Length;
                if (subItems == 0)
                {
                    *last = cursors + 1;
                }
                else
                {
                    cursors[1] = Math.Clamp(cursors[1], 0, subItems - 1);
                }

                break;
        }
    }

    /// <summary>Where the item a cursor was on is now; when it is gone, the same place or the end of the list.</summary>
    private static int FindCursor(int cursor, int[] oldItems, int[] items, out bool isSame)
    {
        var index = cursor >= 0 && cursor < oldItems.Length ? Array.IndexOf(items, oldItems[cursor]) : -1;
        isSame = index >= 0;
        return isSame ? index : Math.Clamp(cursor, 0, Math.Max(0, items.Length - 1));
    }

    private static int[] ReadIds(nint vector)
    {
        var first = *(int**)vector;
        return first == null ? [] : new ReadOnlySpan<int>(first, (int)(*(int**)(vector + sizeof(nint)) - first)).ToArray();
    }

    /// <summary>Runs inside the menu's fiber, where managed code must not throw, so it only notes the item.
    /// <see cref="RaisePendingHover"/> runs the plugins' handlers.</summary>
    private void OnUpdateDescription(nint controller)
    {
        _updateDescription!.Original(controller);
        Banners?.OnMenuDrawn();

        // Also called for redraws without a cursor move, such as after a modal.
        var itemId = ItemUnderCursor(controller);
        if (itemId != _hoveredItem)
        {
            _hoveredItem = itemId;
            Volatile.Write(ref _pendingHover, itemId >= FirstItemId ? itemId : 0);
        }

        // The game does not look again when the connection is lost while the menu is open.
        if (IsOnline() != _builtOnline)
        {
            ApplyStates(controller);
        }
    }

    /// <summary>The controller of the last main menu that was built. Only alive while the main menu is on screen.</summary>
    public nint Controller => Volatile.Read(ref _controller);

    /// <summary>Called when the game is about to build a new main menu.</summary>
    public Action? MenuReplaced { get; set; }

    /// <summary>Set after the hooks are installed: the entries' banners.</summary>
    public MainMenuBanners? Banners { get; set; }

    /// <summary>The text of an entry's banner; null when it has none.</summary>
    public string? ResolveBannerText(int itemId) => Find(itemId)?.BannerText.Resolve();

    /// <summary>Set after the hooks are installed: the main menu's wipe.</summary>
    public MainMenuWipe? Wipe { get; set; }

    /// <summary>Calls a function of the controller's vtable that takes nothing else.</summary>
    public static void CallSlot(nint controller, int slot) => Call(*(nint*)(*(nint*)controller + slot), controller);

    /// <summary>Calls a function of the controller that takes nothing else, when this game version has it.</summary>
    public static void Call(nint function, nint controller)
    {
        if (function != 0)
        {
            ((delegate* unmanaged<nint, void>)function)(controller);
        }
    }

    /// <summary>
    /// The menu widget hears what was chosen, and the stage starts its wipe (every tab item but music, and only Tekken Shop
    /// on the bottom bar). For a plugin entry, this is where its <see cref="MainMenuEntry.Transition"/> changes that: the
    /// wipe is stopped before it shows, or started for a bottom bar button. Runs inside the menu's fiber, where managed code
    /// must not throw.
    /// </summary>
    private void OnNotifyDecide(nint controller)
    {
        _notifyDecide!.Original(controller);
        try
        {
            if (Wipe is not { } wipe || Find(ItemUnderCursor(controller)) is not { } entry)
            {
                return;
            }

            var focus = *(int*)(controller + FocusOffset);
            var gameWipes = focus == FocusMenu;
            var wipes = (entry.Transition ?? (gameWipes ? MenuTransition.Wipe : MenuTransition.None)) == MenuTransition.Wipe;
            if (wipes && !gameWipes)
            {
                wipes = wipe.Cover(entry);
            }
            else if (!wipes && gameWipes)
            {
                wipe.Cancel();
            }
            else if (wipes)
            {
                wipe.MarkCovered(entry);
            }

            _wipedEntry = wipes ? entry : null;
        }
        catch (Exception ex)
        {
            Logger.Error("Main menu: applying an entry's transition failed.", ex);
        }
    }

    /// <summary>Raises the entry's handlers. Modals they ask for (also after an await) still hold the menu's fiber, as
    /// from a menu action.</summary>
    private void RaiseTriggered(MainMenuEntry entry, nint menuFiber)
    {
        if (Modals is { } modals && menuFiber != 0 && menuFiber != modals.MainFiber)
        {
            modals.CallingScreenFiber = menuFiber;
            try
            {
                entry.RaiseTriggered();
            }
            finally
            {
                modals.CallingScreenFiber = 0;
            }
        }
        else
        {
            entry.RaiseTriggered();
        }
    }

    /// <summary>Set after the overlay is made: what plugin modals and screens show on.</summary>
    public GameOverlay? Overlay { get; set; }

    /// <summary>Runs inside the menu's fiber too, so it only writes fields.</summary>
    private void OnApplyOnlineLock(nint controller)
    {
        _applyOnlineLock!.Original(controller);
        ApplyStates(controller);
    }

    /// <summary>Puts the entries' own state on their items: enabled, unless turned off; greyed out while in need of a
    /// connection that is not there.</summary>
    private void ApplyStates(nint controller)
    {
        if (controller != _controller)
        {
            return;
        }

        var online = IsOnline();
        _builtOnline = online;
        foreach (var built in _builtItems)
        {
            var isOffline = built.NeedsInternet && !online;

            // As the game does for its own online items: greyed out but still enabled, so choosing one runs its action,
            // which shows the log in prompt. An item that opens a sub menu has no action, so it must not open one.
            var prompts = isOffline && _canPromptLogIn;
            *(byte*)(built.Item + ItemEnabled) = built.Enabled && (!isOffline || prompts) ? (byte)1 : (byte)0;
            *(byte*)(built.Item + ItemLocked) = built.Enabled && !isOffline ? (byte)0 : (byte)1;
            *(int*)(built.Item + ItemChildMenu) = built.Enabled && prompts ? 0 : built.ChildMenu;
        }
    }

    /// <summary>The check the main menu itself makes. False when the status could not be found.</summary>
    public bool IsOnline()
    {
        var status = _onlineStatus == null ? null : *_onlineStatus;
        return status != null && (*status & OnlineStatusBits) == OnlineStatusBits;
    }

    /// <summary>True when the entry, the plugin tab it is in, or an entry it is under requires internet access.</summary>
    private bool NeedsInternet(MainMenuEntry entry)
    {
        lock (_gate)
        {
            for (MainMenuEntry? current = entry; current is not null;)
            {
                if (current.RequiresInternetAccess
                    || (_tabs.TryGetValue(current.MenuId, out var tab) && tab.RequiresInternetAccess))
                {
                    return true;
                }

                current = _subMenuParents.TryGetValue(current.MenuId, out var parentId)
                    ? _entries.GetValueOrDefault(parentId)
                    : null;
            }

            return false;
        }
    }

    private void RaisePendingHover(FrameworkUpdate update)
    {
        var itemId = Interlocked.Exchange(ref _pendingHover, 0);
        if (itemId != 0)
        {
            Find(itemId)?.RaiseHovered();
        }
    }

    /// <summary>Id of the item the cursor is on, in the open menu or the bottom bar; 0 when it is elsewhere.</summary>
    private static int ItemUnderCursor(nint controller)
    {
        nint ids;
        int index;
        switch (*(int*)(controller + FocusOffset))
        {
            case FocusMenu:
                var stack = *(nint*)(controller + MenuStackOffset);
                if (stack == 0 || *(nint*)stack == *(nint*)(stack + 8))
                {
                    return 0;
                }

                var menu = *(nint*)(*(nint*)(stack + 8) - sizeof(nint));
                if (menu == 0)
                {
                    return 0;
                }

                ids = menu + MenuItemIds;
                index = *(int*)(menu + MenuCursor);
                break;

            case FocusShortcuts:
                ids = controller + ShortcutIdsOffset;
                index = *(int*)(controller + ShortcutCursorOffset);
                break;

            default:
                return 0;
        }

        var first = *(int**)ids;
        var count = *(int**)(ids + 8) - first;
        return index >= 0 && index < count ? first[index] : 0;
    }

    /// <summary>True once the menu has made its choice or ended, as when a custom mode started.</summary>
    public static bool IsLeaving(nint controller) =>
        controller == 0 || *(byte*)(controller + ControllerFinished) != 0 || *(byte*)(controller + ControllerDecided) != 0;

    /// <summary>
    /// Makes the main menu leave with this next mode and parameter, the same writes the controller makes after the
    /// player chooses an item: its loop then plays the exit (with the Assist Setting prompt when
    /// <paramref name="assistSetting"/> is true, the game's own item value when null) and closes the menu, and the main
    /// menu scene turns mode + parameter into the next game mode. Call on the game thread, and only while the main
    /// menu scene runs (the controller is only alive then). False when the menu has already made its choice.
    /// </summary>
    public bool TryDecide(int mode, int param, bool? assistSetting)
    {
        var controller = Volatile.Read(ref _controller);
        if (controller == 0 || *(byte*)(controller + ControllerFinished) != 0
            || *(byte*)(controller + ControllerDecided) != 0)
        {
            return false;
        }

        if (assistSetting is null)
        {
            // Default to what the game's own item for this choice does.
            nint item = 0;
            Walk(*(nint*)(*(nint*)(controller + ItemMapOffset) + NodeParent), node =>
            {
                var value = node + NodeValue;
                if (item == 0 && *(int*)(value + ItemNextMode) == mode && *(int*)(value + ItemNextParam) == param)
                {
                    item = value;
                }
            });
            assistSetting = item != 0 && *(byte*)(item + ItemAssistSetting) != 0;
        }

        *(int*)(controller + ControllerNextMode) = mode;
        *(int*)(controller + ControllerNextParam) = param;
        *(byte*)(controller + ControllerAssistSetting) = assistSetting.Value ? (byte)1 : (byte)0;
        *(byte*)(controller + ControllerExtraHelp) = 0;
        *(byte*)(controller + ControllerDecided) = 1;
        return true;
    }

    /// <summary>
    /// Creates <see cref="_itemAction"/>: a <c>std::function</c> implementation whose call operator runs
    /// <see cref="OnItemAction"/> and, when that returns 0, jumps to the game's online action. The prompts wait inside the
    /// menu's fiber, so no managed code may be on the stack by then.
    /// </summary>
    private bool CreateItemAction(nint near, nint runOnlineAction)
    {
        const int size = 0xA8;
        const int functionTable = 0x48;
        const int unwindInfo = 0x54;
        const int call = 0x60;
        const int copy = 0xA0;
        const int delete = 0xA4;

        // Offsets are from the start of the memory. bool (impl, context* , item**)
        ReadOnlySpan<byte> code =
        [
            0x48, 0x83, 0xEC, 0x38,             // 60 sub rsp, 38h
            0x48, 0x8B, 0x02,                   // 64 mov rax, [rdx]
            0x49, 0x8B, 0x08,                   // 67 mov rcx, [r8]
            0x48, 0x89, 0x44, 0x24, 0x20,       // 6A mov [rsp+20h], rax
            0x48, 0x89, 0x4C, 0x24, 0x28,       // 6F mov [rsp+28h], rcx
            0xFF, 0x15, 0x8E, 0xFF, 0xFF, 0xFF, // 74 call [08] (OnItemAction)
            0x84, 0xC0,                         // 7A test al, al
            0x74, 0x05,                         // 7C jz online
            0x48, 0x83, 0xC4, 0x38,             // 7E add rsp, 38h
            0xC3,                               // 82 ret
            0x48, 0x8B, 0x4C, 0x24, 0x20,       // 83 online: mov rcx, [rsp+20h]
            0x48, 0x8B, 0x54, 0x24, 0x28,       // 88 mov rdx, [rsp+28h]
            0x48, 0x83, 0xC4, 0x38,             // 8D add rsp, 38h
            0xFF, 0x25, 0x79, 0xFF, 0xFF, 0xFF, // 91 jmp [10] (the game's online action)
        ];
        ReadOnlySpan<byte> unwind =
        [
            0x01, 0x04, 0x01, 0x00, // version 1, 4 bytes of prolog, 1 code
            0x04, 0x62, 0x00, 0x00, // sub rsp, 38h
        ];
        ReadOnlySpan<byte> helpers =
        [
            0x48, 0x8B, 0xC1, 0xC3, // A0 mov rax, rcx; ret
            0xC3,                   // A4 ret
        ];

        var memory = GameFlowHooks.AllocateNear(near, size);
        if (memory == 0)
        {
            return false;
        }

        code.CopyTo(new Span<byte>((void*)(memory + call), code.Length));
        unwind.CopyTo(new Span<byte>((void*)(memory + unwindInfo), unwind.Length));
        helpers.CopyTo(new Span<byte>((void*)(memory + copy), helpers.Length));
        var function = (uint*)(memory + functionTable);
        function[0] = call;
        function[1] = (uint)(call + code.Length);
        function[2] = unwindInfo;
        if (!GameFlowHooks.RtlAddFunctionTable((nint)function, 1, (ulong)memory))
        {
            return false;
        }

        _itemActionHandler = OnItemAction;
        var slots = (nint*)memory;
        slots[0] = memory + 0x18; // the object: its vtable, then the two functions above
        slots[1] = Marshal.GetFunctionPointerForDelegate(_itemActionHandler);
        slots[2] = runOnlineAction;

        // The vtable of MSVC's std::_Func_base. Every item shares the one object, so copies are itself and deleting it does
        // nothing (the game does that when it frees the menu).
        slots[3] = memory + copy;   // _Copy
        slots[4] = memory + copy;   // _Move
        slots[5] = memory + call;   // _Do_call
        slots[6] = memory + copy;   // _Target_type, not used by the game
        slots[7] = memory + delete; // _Delete_this
        slots[8] = memory + copy;   // _Get, not used by the game
        _itemAction = memory;
        return true;
    }

    private Framework.Framework? _framework;

    /// <summary>Set after the modal hooks are installed, so a modal from an entry's handler holds the menu still.</summary>
    public ModalHooks? Modals { get; set; }

    /// <summary>Runs when an entry's item is chosen. 1 when that is all; 0 to go on to the game's online action.</summary>
    private byte OnItemAction(nint item)
    {
        try
        {
            *(int*)(item + ItemNextMode) = 0; // set below when the log in prompt was shown before
            *(int*)(item + ItemNextParam) = 0;
            if (Find(*(int*)(item - NodeValue + NodeKey)) is not { } entry)
            {
                return 1;
            }

            var wiped = _wipedEntry == entry ? entry : null;
            _wipedEntry = null;
            if (IsOnline() || !NeedsInternet(entry))
            {
                // This runs in the menu's fiber, where plugin code isn't safe: the handlers run on the next frame. Modals they
                // ask for (also after an await) still hold this menu's fiber, as from a menu action.
                var menuFiber = Modals?.CurrentFiber ?? 0;
                _framework!.RunOnGameThread(() =>
                {
                    try
                    {
                        RaiseTriggered(entry, menuFiber);
                    }
                    finally
                    {
                        if (wiped is not null && Overlay is { } overlay)
                        {
                            Wipe?.UncoverAfter(wiped, overlay, () => IsLeaving(Controller));
                        }
                    }
                });
                return 1;
            }

            if (wiped is not null)
            {
                Wipe?.Forget(); // the game's log in prompt or message takes it from here
            }

            *(byte*)(item + ItemLocked) = 1; // the connection may have been lost after the menu opened
            entry.Log.Info($"Main menu entry '{entry.Label}' requires internet access, and the game is not connected.");
            if (!_canPromptLogIn)
            {
                *(byte*)(item + ItemEnabled) = 0;
                return 1;
            }

            *(int*)(item + ItemNextMode) = LogInMode;
            *(int*)(item + ItemNextParam) = LogInParam;
            return 0;
        }
        catch (Exception ex)
        {
            Logger.Error("Running a main menu entry failed.", ex);
            return 1;
        }
    }

    private byte OnTextLookup(nint manager, ulong hash, nint textId, nint text)
    {
        // The game frees the id string, so read it before calling the original.
        var itemId = 0;
        var isDescription = false;
        var tabId = 0;
        Func<int, string?>? source = null;
        var sourceId = 0;
        var ours = textId != 0
            && (TryParseTextId(*(FString*)textId, out itemId, out isDescription)
                || TryParseTabTextId(*(FString*)textId, out tabId)
                || TryResolveSourceText(*(FString*)textId, out source, out sourceId));

        var replaced = !ours && textId != 0 ? FindReplacedText(*(FString*)textId) : null;
        var titledTab = !ours && Volatile.Read(ref _untitledTabs) is not null && textId != 0
            ? TakeUntitledTab(*(FString*)textId)
            : 0;

        var result = _textLookup!.Original(manager, hash, textId, text);
        if (titledTab != 0)
        {
            Logger.Info($"Main menu tab {titledTab} is titled '{ReadText(text)}'.");
        }

        if (!ours && replaced is null)
        {
            return result;
        }

        try
        {
            string value;
            if (replaced is not null)
            {
                value = replaced;
            }
            else if (source is not null)
            {
                value = source(sourceId) ?? "";
            }
            else if (tabId != 0)
            {
                MainMenuTab? tab;
                lock (_gate)
                {
                    tab = _tabs.GetValueOrDefault(tabId);
                }

                value = tab?.Title.Resolve() ?? "";
            }
            else
            {
                var entry = Find(itemId);
                value = entry is null ? "" : isDescription ? entry.Description.Resolve() ?? "" : entry.Label.Resolve();
            }

            SetText(text, value);
            return 1;
        }
        catch (Exception ex)
        {
            Logger.Error("Setting a main menu entry's text failed.", ex);
            return result;
        }
    }

    /// <summary>Menu id of the game's tab with this title text id, the first time it is looked up; else 0.</summary>
    private int TakeUntitledTab(FString textId)
    {
        if (textId.Data == null || textId.Num <= 1)
        {
            return 0;
        }

        var value = new ReadOnlySpan<char>(textId.Data, textId.Num - 1);
        lock (_gate)
        {
            if (_untitledTabs is null
                || !_untitledTabs.GetAlternateLookup<ReadOnlySpan<char>>().Remove(value, out _, out var menuId))
            {
                return 0;
            }

            if (_untitledTabs.Count == 0)
            {
                Volatile.Write(ref _untitledTabs, null);
            }

            return menuId;
        }
    }

    /// <summary>The text an FText shows.</summary>
    private static string ReadText(nint text)
    {
        var data = text == 0 ? 0 : ((FText*)text)->Data;
        if (data == 0)
        {
            return "";
        }

        var value = ((delegate* unmanaged<nint, FString*>)(*(nint**)data)[TextDataGetDisplayString])(data);
        return value == null || value->Data == null || value->Num <= 1 ? "" : new string(value->Data, 0, value->Num - 1);
    }

    private static bool TryParseTextId(FString textId, out int itemId, out bool isDescription)
    {
        itemId = 0;
        isDescription = false;
        if (textId.Data == null || textId.Num <= TextIdPrefix.Length + 1)
        {
            return false;
        }

        var value = new ReadOnlySpan<char>(textId.Data, textId.Num - 1); // Num counts the terminator
        if (!value.StartsWith(TextIdPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        value = value[TextIdPrefix.Length..];
        if (value.EndsWith(DescriptionSuffix, StringComparison.Ordinal))
        {
            isDescription = true;
            value = value[..^DescriptionSuffix.Length];
        }

        return int.TryParse(value, out itemId);
    }

    private static bool TryParseTabTextId(FString textId, out int tabId)
    {
        tabId = 0;
        if (textId.Data == null || textId.Num <= TabTextIdPrefix.Length + 1)
        {
            return false;
        }

        var value = new ReadOnlySpan<char>(textId.Data, textId.Num - 1);
        return value.StartsWith(TabTextIdPrefix, StringComparison.Ordinal)
            && int.TryParse(value[TabTextIdPrefix.Length..], out tabId)
            && tabId != 0;
    }

    /// <summary>Replaces the FText at <paramref name="text"/> with one made from <paramref name="value"/>, the way
    /// the game does: build a new FText, swap it in, release the old one.</summary>
    private void SetText(nint text, string value)
    {
        var buffer = (char*)NativeMemory.Alloc((nuint)(value.Length + 1), sizeof(char));
        try
        {
            value.AsSpan().CopyTo(new Span<char>(buffer, value.Length));
            buffer[value.Length] = '\0';
            var source = new FString { Data = buffer, Num = value.Length + 1, Max = value.Length + 1 };

            // The game copies the characters into the new text.
            FText created;
            _textFromString((nint)(&created), &source);

            var old = *(FText*)text;
            *(FText*)text = created;
            Release(old.Controller);
        }
        finally
        {
            NativeMemory.Free(buffer);
        }
    }

    /// <summary>Drops one strong reference of a thread-safe TSharedRef controller.</summary>
    private static void Release(nint controller)
    {
        if (controller == 0)
        {
            return;
        }

        var vtable = *(nint**)controller;
        if (Interlocked.Decrement(ref *(int*)(controller + 8)) == 0)
        {
            ((delegate* unmanaged<nint, void>)vtable[0])(controller); // destroy the object
            if (Interlocked.Decrement(ref *(int*)(controller + 12)) == 0)
            {
                ((delegate* unmanaged<nint, int, void>)vtable[1])(controller, 1); // delete the controller
            }
        }
    }

    private void AddEntries(nint controller)
    {
        MainMenuEntry[] entries;
        int[] tabs;
        bool logMenus;
        lock (_gate)
        {
            entries = [.. _entries.Values.Where(static e => e.Visible)]; // a hidden entry's sub menu is not made either
            tabs = [.. _tabs.Keys];
            logMenus = !_menusLogged;
            _menusLogged = true;
        }

        var menus = controller + MenuMapOffset;
        var items = controller + ItemMapOffset;
        if (logMenus)
        {
            LogMenus(menus, items);
            ExpectTabTitles(controller + TabIdsOffset, menus);
            LogShortcuts(controller + ShortcutIdsOffset, items);
        }

        // Tabs in creation order (ascending id), each only if an entry is in it.
        foreach (var tabId in tabs)
        {
            if (entries.Any(e => e.MenuId == tabId) && FindValue(menus, tabId) == 0)
            {
                InsertTab(controller, tabId);
            }
        }

        // Sub menus of entries that have sub entries, before the sub entries go into them.
        var withChildren = entries.Where(e => e.SubMenuId != 0 && entries.Any(c => c.MenuId == e.SubMenuId))
            .Select(e => e.SubMenuId)
            .ToHashSet();
        var template = FindValue(menus, GameSubMenuId);
        var flag = template == 0 ? (byte)0 : *(byte*)(template + MenuFlag);
        foreach (var entry in entries)
        {
            if (withChildren.Contains(entry.SubMenuId) && FindValue(menus, entry.SubMenuId) == 0)
            {
                InsertSubMenu(menus, entry.SubMenuId, _textIds[entry.ItemId].Label, flag);
            }
        }

        foreach (var entry in entries)
        {
            var childMenu = withChildren.Contains(entry.SubMenuId) ? entry.SubMenuId : 0;
            if (entry.MenuId == MainMenuTabId.Shortcuts)
            {
                if (FindValue(items, entry.ItemId) == 0)
                {
                    InsertItem(items, entry, 0);
                    InsertItemId(controller + ShortcutIdsOffset, entry.ItemId, entry.AfterItemId, QuitShortcutId);
                }

                continue;
            }

            var menu = FindValue(menus, entry.MenuId);
            if (menu == 0)
            {
                if (entry.MenuId >= FirstTabId)
                {
                    continue; // its tab was removed, or the entry it is under is hidden
                }

                entry.Log.Warning($"Main menu {entry.MenuId} does not exist; entry '{entry.Label}' was not added.");
                continue;
            }

            if (FindValue(items, entry.ItemId) != 0)
            {
                continue;
            }

            InsertItem(items, entry, childMenu);
            InsertItemId(menu + MenuItemIds, entry.ItemId, entry.AfterItemId);
        }

        _builtItems =
        [
            .. entries.Select(e => (Entry: e, Item: FindValue(items, e.ItemId)))
                .Where(static e => e.Item != 0)
                .Select(e => new BuiltItem(
                    e.Item, e.Entry.Enabled, NeedsInternet(e.Entry), *(int*)(e.Item + ItemChildMenu))),
        ];
        ApplyStates(controller);

        // Sub menu and bottom bar rows have no place for a banner.
        Banners?.Expect(entries.Where(e => e.BannerText is not null && e.MenuId != MainMenuTabId.Shortcuts
            && !IsSubMenu(e.MenuId) && FindValue(items, e.ItemId) != 0).Select(static e => e.ItemId));
    }

    /// <summary>Adds an ItemDef node to the item map, laid out like the game's own, with no next mode.
    /// <see cref="ApplyStates"/> sets whether it is enabled.</summary>
    private void InsertItem(nint map, MainMenuEntry entry, int childMenu)
    {
        var node = NewNode(map, ItemNodeSize, entry.ItemId);

        var textIds = _textIds[entry.ItemId];
        var item = node + NodeValue;
        *(int*)(item + ItemNextMode) = 0;
        *(nint*)(item + ItemLabelTextId) = textIds.Label;
        *(nint*)(item + ItemDescTextId) = textIds.Description;
        *(byte*)(item + ItemSelectableA) = 1;
        *(byte*)(item + ItemSelectableB) = 1;
        *(byte*)(item + ItemNewIcon) = entry.ShowNewIcon ? (byte)1 : (byte)0;
        *(byte*)(item + ItemEventIcon) = entry.ShowEventIcon ? (byte)1 : (byte)0;
        *(byte*)(item + ItemEventBanner) = entry.BannerText is not null ? (byte)1 : (byte)0;
        *(int*)(item + ItemChildMenu) = childMenu; // non-zero: deciding the item opens that menu
        *(nint*)(item + ItemActionImpl) = _itemAction;

        LinkNode(map, node);
    }

    /// <summary>Adds a tab: an empty MenuDef node in the menu map, and its id at the end of the tab list.</summary>
    private void InsertTab(nint controller, int tabId)
    {
        var map = controller + MenuMapOffset;
        var node = NewNode(map, MenuNodeSize, tabId);
        var menu = node + NodeValue;
        *(int*)(menu + MenuId) = tabId;
        *(nint*)(menu + MenuTitleTextId) = _tabTextIds[tabId];
        // The item list starts empty (null first/last/end) and the flag at +0x28 stays false.
        LinkNode(map, node);
        InsertItemId(controller + TabIdsOffset, tabId, null);
    }

    /// <summary>Adds a sub menu: a MenuDef node in the menu map, not in the tab list. The game opens it from the item
    /// whose child menu id points at it, and lists it to the widget as a sub menu.</summary>
    private void InsertSubMenu(nint map, int menuId, nint titleTextId, byte flag)
    {
        var node = NewNode(map, MenuNodeSize, menuId);
        var menu = node + NodeValue;
        *(int*)(menu + MenuId) = menuId;
        *(nint*)(menu + MenuTitleTextId) = titleTextId;
        *(byte*)(menu + MenuFlag) = flag;
        LinkNode(map, node);
    }

    /// <summary>Allocates a zeroed tree node with the game's allocator, its links pointing at the map's head.</summary>
    internal nint NewNode(nint map, int size, int key)
    {
        var head = *(nint*)map;
        var node = _alloc((nuint)size);
        if (node == 0)
        {
            throw new OutOfMemoryException("The game's allocator returned null.");
        }

        NativeMemory.Clear((void*)node, (nuint)size);
        *(nint*)(node + NodeLeft) = head;
        *(nint*)(node + NodeParent) = head;
        *(nint*)(node + NodeRight) = head;
        *(int*)(node + NodeKey) = key;
        return node;
    }

    /// <summary>Finds where the node's key goes, then lets the game link and rebalance (which also increments the
    /// map size).</summary>
    internal void LinkNode(nint map, nint node)
    {
        var head = *(nint*)map;
        var key = *(int*)(node + NodeKey);
        var parent = head;
        var isLeft = true;
        var current = *(nint*)(head + NodeParent);
        while (*(byte*)(current + NodeIsNil) == 0)
        {
            parent = current;
            isLeft = key < *(int*)(current + NodeKey);
            current = *(nint*)(current + (isLeft ? NodeLeft : NodeRight));
        }

        var position = stackalloc nint[2];
        position[0] = parent;
        position[1] = isLeft ? 1 : 0;
        _insertNode(map, (nint)position, node);
    }

    /// <summary>Inserts the item id into a <c>std::vector&lt;int&gt;</c> of ids: after <paramref name="afterItemId"/>
    /// when the list has it, else before <paramref name="beforeItemId"/> when the list has that, else at the end.</summary>
    private void InsertItemId(nint vector, int itemId, int? afterItemId, int? beforeItemId = null)
    {
        var first = *(int**)vector;
        var last = *(int**)(vector + 8);
        var end = *(int**)(vector + 16);

        var where = last;
        var after = FindId(first, last, afterItemId);
        var before = FindId(first, last, beforeItemId);
        if (after != null)
        {
            where = after + 1;
        }
        else if (before != null)
        {
            where = before;
        }

        if (last == end)
        {
            // Full: the game's own grow keeps the buffer in its allocator, so the game can free it.
            _emplaceReallocate(vector, where, &itemId);
            return;
        }

        var tail = (int)(last - where);
        new Span<int>(where, tail).CopyTo(new Span<int>(where + 1, tail));
        *where = itemId;
        *(int**)(vector + 8) = last + 1;
    }

    /// <summary>Pointer to the first <paramref name="id"/> in [first, last), or null.</summary>
    private static int* FindId(int* first, int* last, int? id)
    {
        if (id is { } value)
        {
            for (var p = first; p < last; p++)
            {
                if (*p == value)
                {
                    return p;
                }
            }
        }

        return null;
    }

    private static nint FindValue(nint map, int key)
    {
        var head = *(nint*)map;
        var node = *(nint*)(head + NodeParent);
        while (*(byte*)(node + NodeIsNil) == 0)
        {
            var nodeKey = *(int*)(node + NodeKey);
            if (key == nodeKey)
            {
                return node + NodeValue;
            }

            node = *(nint*)(node + (key < nodeKey ? NodeLeft : NodeRight));
        }

        return 0;
    }

    /// <summary>Logs every menu id with its title and items once, so plugin authors can pick a menu id.</summary>
    private static void LogMenus(nint menus, nint items)
    {
        Logger.Info("Main menus (menu id: title text id: item id = label text id):");
        Walk(*(nint*)(*(nint*)menus + NodeParent), node =>
        {
            var menu = node + NodeValue;
            var title = Marshal.PtrToStringAnsi(*(nint*)(menu + MenuTitleTextId)) ?? "";
            var first = *(int**)(menu + MenuItemIds);
            var last = *(int**)(menu + MenuItemIds + 8);
            var list = new List<string>();
            for (var p = first; p < last; p++)
            {
                var item = FindValue(items, *p);
                var label = item == 0 ? "?" : Marshal.PtrToStringAnsi(*(nint*)(item + ItemLabelTextId)) ?? "";
                list.Add($"{*p} = {label}");
            }

            Logger.Info($"  {*(int*)(node + NodeKey)}: {title}: {string.Join(", ", list)}");
        });
    }

    /// <summary>Has the text lookup hook log the title of each tab, in the player's language, when the game first looks
    /// it up to draw it.</summary>
    private void ExpectTabTitles(nint tabIds, nint menus)
    {
        var titles = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var p = *(int**)tabIds; p < *(int**)(tabIds + 8); p++)
        {
            var menu = FindValue(menus, *p);
            if (menu != 0 && Marshal.PtrToStringAnsi(*(nint*)(menu + MenuTitleTextId)) is { Length: > 0 } title)
            {
                titles[title] = *p;
            }
        }

        lock (_gate)
        {
            Volatile.Write(ref _untitledTabs, titles.Count == 0 ? null : titles);
        }
    }

    /// <summary>Logs the bottom bar's item ids once, next to the menus.</summary>
    private static void LogShortcuts(nint vector, nint items)
    {
        var list = new List<string>();
        for (var p = *(int**)vector; p < *(int**)(vector + 8); p++)
        {
            var item = FindValue(items, *p);
            var label = item == 0 ? "?" : Marshal.PtrToStringAnsi(*(nint*)(item + ItemLabelTextId)) ?? "";
            list.Add($"{*p} = {label}");
        }

        Logger.Info($"Main menu bottom bar (item id = label text id): {string.Join(", ", list)}");
    }

    /// <summary>In-order walk of an MSVC tree from <paramref name="node"/>.</summary>
    private static void Walk(nint node, Action<nint> visit)
    {
        if (*(byte*)(node + NodeIsNil) != 0)
        {
            return;
        }

        Walk(*(nint*)(node + NodeLeft), visit);
        visit(node);
        Walk(*(nint*)(node + NodeRight), visit);
    }

    /// <summary>An entry's item in the game's menu, and the entry's state when the menu was built.</summary>
    private readonly record struct BuiltItem(nint Item, bool Enabled, bool NeedsInternet, int ChildMenu);

    /// <summary>UE's FText: a thread-safe shared reference to its text data, plus flags.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FText
    {
        public nint Data;
        public nint Controller;
        public uint Flags;
    }

    /// <summary>UE's FString: a TArray of UTF-16 characters, Num counting the terminator.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FString
    {
        public char* Data;
        public int Num;
        public int Max;
    }
}
