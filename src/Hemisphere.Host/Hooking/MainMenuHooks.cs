using System.Runtime.InteropServices;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Host-wide hooks behind <see cref="IMainMenu"/>.
/// <list type="bullet">
/// <item>After the game builds the main menu tree (every time the main menu opens), every registered entry is added
/// as a real item: a node in the controller's item map plus its id in the target menu's item list. The game then
/// draws it, moves the cursor over it and decides it like any of its own items.</item>
/// <item>When an item is decided, the game runs its action. For Hemisphere's items that raises the entry's
/// <see cref="IMainMenuItem.OnTriggered"/> and reports success without a mode change, so the menu stays put.</item>
/// <item>After every cursor move the game updates the description line. That call tells which item the cursor is on;
/// when it arrives on one of Hemisphere's, the next engine tick raises <see cref="IMainMenuItem.OnHovered"/>.</item>
/// <item>Plugin tabs (<see cref="IMainMenu.AddTab(string)"/>) are added the same way, as a menu node plus their id at the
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
    private const int ItemAssistSetting = 0x1D; // bool: shows the Assist Setting prompt before leaving (until it was seen)
    private const int ItemExtraHelp = 0x1E;    // bool: shows a first-time help before leaving (one item uses it)
    private const int ItemLocked = 0x21;       // bool: drawn greyed out; the cursor still reaches it and ItemEnabled decides what choosing does
    private const int ItemChildMenu = 0x24;    // int: 0 = leaf
    private const int ItemActionImpl = 0x60;   // std::function implementation pointer (null = no action)

    [Function(CallingConventions.Microsoft)]
    public delegate void BuildMenuTreeFn(nint controller);

    // bool return and bool* argument kept as byte / nint so the delegate stays blittable.
    [Function(CallingConventions.Microsoft)]
    public delegate byte RunItemActionFn(nint context, nint item, nint running);

    [Function(CallingConventions.Microsoft)]
    public delegate void UpdateDescriptionFn(nint controller);

    [Function(CallingConventions.Microsoft)]
    public delegate void ApplyOnlineLockFn(nint controller);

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

    private int _nextItemId = FirstItemId;

    // The controller that built its menus last: the live one while the main menu scene runs.
    private nint _controller;
    private bool _menusLogged;

    // The entries' items in the live controller's item map, with what their state was when the menu was built.
    private BuiltItem[] _builtItems = [];
    private bool _builtOnline;

    private uint** _onlineStatus;

    // Title text id -> menu id of the game's tabs whose title was not logged yet; null when there are none.
    private Dictionary<string, int>? _untitledTabs;

    private int _hoveredItem;  // item id under the cursor, 0 when it is on none
    private int _pendingHover; // plugin item id the cursor just moved onto, until the next engine tick raises it

    private Hook<BuildMenuTreeFn>? _buildMenuTree;
    private Hook<RunItemActionFn>? _runItemAction;
    private Hook<UpdateDescriptionFn>? _updateDescription;
    private Hook<ApplyOnlineLockFn>? _applyOnlineLock;
    private Hook<TextLookupFn>? _textLookup;
    private delegate* unmanaged<nuint, nint> _alloc;
    private delegate* unmanaged<nint, nint, nint, nint> _insertNode;
    private delegate* unmanaged<nint, int*, int*, int*> _emplaceReallocate;
    private delegate* unmanaged<nint, FString*, nint> _textFromString;

    /// <summary>True when entries can be added to the main menu on this game version.</summary>
    public bool IsInstalled { get; private set; }

    public void Install(GameAddresses addresses, Framework.Framework framework)
    {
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
            || !addresses.TryGet(GameAddress.MainMenuRunItemAction, out var runItemAction)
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

        _buildMenuTree = new Hook<BuildMenuTreeFn>(buildMenuTree, OnBuildMenuTree);
        _runItemAction = new Hook<RunItemActionFn>(runItemAction, OnRunItemAction);
        _buildMenuTree.Enable();
        _runItemAction.Enable();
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

        if (addresses.TryGet(GameAddress.OnlineStatus, out var onlineStatus))
        {
            _onlineStatus = (uint**)onlineStatus;
        }
        else
        {
            Logger.Warning("No online status: main menu entries that require internet access will stay disabled.");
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
    }

    /// <summary>Runs inside the menu's fiber, where managed code must not throw, so it only notes the item.
    /// <see cref="RaisePendingHover"/> runs the plugins' handlers.</summary>
    private void OnUpdateDescription(nint controller)
    {
        _updateDescription!.Original(controller);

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

    /// <summary>Runs inside the menu's fiber too, so it only writes fields.</summary>
    private void OnApplyOnlineLock(nint controller)
    {
        _applyOnlineLock!.Original(controller);
        ApplyStates(controller);
    }

    /// <summary>Puts the entries' own state on their items: enabled, unless turned off or in need of a connection that
    /// is not there.</summary>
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
            WriteState(built.Item, built.Enabled && (online || !built.NeedsInternet));
        }
    }

    /// <summary>As the game does for its own items that can't be used without a connection, such as News: enabled off
    /// and locked on.</summary>
    private static void WriteState(nint item, bool available)
    {
        *(byte*)(item + ItemEnabled) = available ? (byte)1 : (byte)0;
        *(byte*)(item + ItemLocked) = available ? (byte)0 : (byte)1;
    }

    /// <summary>The check the main menu itself makes. False when the status could not be found.</summary>
    private bool IsOnline()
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

    private byte OnRunItemAction(nint context, nint item, nint running)
    {
        var itemId = item == 0 ? 0 : *(int*)(item - NodeValue + NodeKey);
        if (itemId < FirstItemId)
        {
            return _runItemAction!.Original(context, item, running);
        }

        // Same result as an item without an action: success, and with no next mode the menu stays where it is.
        *(byte*)running = 0;
        if (Find(itemId) is { } entry)
        {
            if (IsOnline() || !NeedsInternet(entry))
            {
                entry.RaiseTriggered();
            }
            else
            {
                WriteState(item, false); // the connection was lost after the menu opened
                entry.Log.Info($"Main menu entry '{entry.Label}' requires internet access, and the game is not connected.");
            }
        }

        return 1;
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

        var titledTab = !ours && Volatile.Read(ref _untitledTabs) is not null && textId != 0
            ? TakeUntitledTab(*(FString*)textId)
            : 0;

        var result = _textLookup!.Original(manager, hash, textId, text);
        if (titledTab != 0)
        {
            Logger.Info($"Main menu tab {titledTab} is titled '{ReadText(text)}'.");
        }

        if (!ours)
        {
            return result;
        }

        try
        {
            string value;
            if (source is not null)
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

                value = tab?.Title ?? "";
            }
            else
            {
                var entry = Find(itemId);
                value = entry is null ? "" : isDescription ? entry.Description ?? "" : entry.Label;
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
            .. entries.Select(e => new BuiltItem(FindValue(items, e.ItemId), e.Enabled, NeedsInternet(e)))
                .Where(static b => b.Item != 0),
        ];
        ApplyStates(controller);
    }

    /// <summary>Adds an ItemDef node to the item map, laid out like the game's own (empty action, no next mode).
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
        *(int*)(item + ItemChildMenu) = childMenu; // non-zero: deciding the item opens that menu
        *(nint*)(item + ItemActionImpl) = 0;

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
    private nint NewNode(nint map, int size, int key)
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
    private void LinkNode(nint map, nint node)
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
    private readonly record struct BuiltItem(nint Item, bool Enabled, bool NeedsInternet);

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
