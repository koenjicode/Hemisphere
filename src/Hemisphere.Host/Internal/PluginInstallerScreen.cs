using Hemisphere.Host.Framework;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Plugins;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Internal;

/// <summary>
/// The Hemisphere Plugins page, on Hemisphere's own widget <c>WBP_UI_PluginInstaller</c> from <c>HemispherePakContent</c>. The
/// widget has an empty row, <c>Tabs</c>, and an empty scroll box, <c>List</c>, which this fills with the game's friend list tabs
/// and rows. <c>TB_Description</c> and <c>TB_Downloads</c>, for the selected plugin, may be missing.
/// <para>
/// Installed Plugins lists the plugin folders. Up and down (or the mouse) select one, and select opens its options: enable or
/// disable it, and its own settings. Downloadable Plugins has no content yet, and can only be chosen while the game is online.
/// </para>
/// </summary>
internal sealed class PluginInstallerScreen(
    IWidgets widgets, PluginManager plugins, ModalHooks modals, IPluginLog log, Func<bool> isOnline) : PluginScreen<bool>, IHostScreen
{
    private const string TabClass = "/Game/UI/Widget/LobbyCommunity/WBP_UI_Lobby_FL_Tab_Button.WBP_UI_Lobby_FL_Tab_Button_C";
    private const string RowClass = "/Game/UI/Widget/LobbyCommunity/WBP_UI_Lobby_Friend_List_Button.WBP_UI_Lobby_Friend_List_Button_C";
    private const float DisabledOpacity = 0.4f;
    private const int InstalledTab = 0;

    private readonly List<Tab> _tabs = [];
    private readonly List<Row> _rows = [];
    private IWidget? _list;
    private IWidget? _description;
    private int _selectedTab;
    private int _selectedRow = -1;
    private int _hoveredRow = -1;
    private bool _isBusy; // a plugin's options or settings are open

    public override string WidgetClass =>
        "/Game/UI/Widget/Hemisphere/Internal/UI/Widget/PluginInstaller/WBP_UI_PluginInstaller.WBP_UI_PluginInstaller_C";

    public override async Task OnOpenAsync(ScreenContext<bool> screen)
    {
        var tabs = screen.Widget.Get<IWidget>("Tabs") ?? throw new InvalidOperationException("The widget's Tabs is empty.");
        AddTab(tabs, "Installed Plugins", needsOnline: false);
        AddTab(tabs, "Downloadable Plugins", needsOnline: true);
        UpdateTabs();
        ShowSelected(_tabs[_selectedTab], true);

        _description = screen.Widget.FindPart("TB_Description");
        SetText(_description, "");
        SetText(screen.Widget.FindPart("TB_Downloads"), "");
        _list = screen.Widget.FindPart("List");
        if (_list is null)
        {
            log.Warning("WBP_UI_PluginInstaller has no List, so the plugins can't be shown. Is HemispherePakContent up to date?");
        }
        else
        {
            foreach (var plugin in plugins.GetInstalled())
            {
                var widget = widgets.Create(RowClass);
                _list.Call("AddChild", widget);
                _rows.Add(new Row(plugin, widget));
            }

            await FillRows(screen);
        }

        await base.OnOpenAsync(screen);
    }

    public override void OnDecide(ScreenContext<bool> screen)
    {
        if (_selectedTab == InstalledTab && _selectedRow >= 0 && !_isBusy)
        {
            _ = OpenOptions(screen, _rows[_selectedRow]);
        }
    }

    public override void OnUpdate(ScreenContext<bool> screen)
    {
        UpdateTabs();
        if (!_tabs[_selectedTab].IsEnabled)
        {
            SelectTab(InstalledTab); // the connection dropped; the first tab always works
        }

        foreach (var row in _rows)
        {
            ShowStatus(row);
        }

        // Not while a modal is open: the mouse is read from the buttons themselves.
        if (_isBusy || screen.Depth > 0)
        {
            return;
        }

        var clicked = _tabs.FindIndex(static tab => tab.IsEnabled && tab.Button.Call<bool>("IsPressed"));
        if (clicked >= 0)
        {
            SelectTab(clicked);
        }
        else if (screen.IsPressed(PadButtons.LeftBumper))
        {
            StepTab(screen, -1);
        }
        else if (screen.IsPressed(PadButtons.RightBumper))
        {
            StepTab(screen, 1);
        }
        else if (_selectedTab == InstalledTab && _rows.Count > 0)
        {
            UpdateList(screen);
        }
    }

    private void UpdateList(ScreenContext<bool> screen)
    {
        var step = screen.IsRepeated(PadButtons.Down) ? 1 : screen.IsRepeated(PadButtons.Up) ? -1 : 0;
        if (step != 0)
        {
            // Only a new press goes around the ends, so holding the button stops there.
            var next = _selectedRow + step;
            var isNewPress = screen.IsPressed(PadButtons.Down | PadButtons.Up);
            SelectRow(isNewPress ? (next + _rows.Count) % _rows.Count : Math.Clamp(next, 0, _rows.Count - 1));
            return;
        }

        // The mouse selects a row when it moves onto one, so it doesn't pull the selection back from the pad.
        var hovered = _list!.Call<bool>("IsHovered") ? _rows.FindIndex(static row => row.Button.Call<bool>("IsHovered")) : -1;
        if (hovered != _hoveredRow)
        {
            _hoveredRow = hovered;
            if (hovered >= 0)
            {
                SelectRow(hovered);
            }
        }

        if (hovered >= 0 && _rows[hovered].Button.Call<bool>("IsPressed"))
        {
            SelectRow(hovered);
            _ = OpenOptions(screen, _rows[hovered]);
        }
    }

    /// <summary>Asks what to do with a plugin, and does it.</summary>
    private async Task OpenOptions(ScreenContext<bool> screen, Row row)
    {
        _isBusy = true;
        try
        {
            screen.PlaySound(MenuSound.Decide);
            var folder = row.Plugin.Folder;
            var isEnabled = plugins.IsEnabled(folder);
            var hasSettings = plugins.GetSettings(folder) is not null;
            var choice = await modals.ShowChoice(new ModalChoiceOptions
            {
                Text = Describe(row.Plugin),
                Options = hasSettings ? [isEnabled ? "Disable" : "Enable", "Plugin Settings"] : [isEnabled ? "Disable" : "Enable"],
            }, log);
            if (screen.Ending.IsCancellationRequested)
            {
                return;
            }

            if (choice == 0)
            {
                plugins.SetEnabled(folder, !isEnabled);
            }
            else if (choice == 1 && plugins.GetSettings(folder) is { } open) // may have been unloaded meanwhile
            {
                await open();
            }
        }
        catch (OperationCanceledException)
        {
            // The settings ended with the screen or the plugin.
        }
        catch (Exception ex)
        {
            log.Error($"The options of plugins/{row.Plugin.Folder} failed.", ex);
        }
        finally
        {
            _isBusy = false;
        }
    }

    private string Describe(InstalledPlugin plugin)
    {
        var (manifest, lines) = (plugin.Manifest, new List<string>());
        lines.Add(string.IsNullOrWhiteSpace(manifest.Version) ? plugin.Name : $"{plugin.Name} {manifest.Version}");
        if (!string.IsNullOrWhiteSpace(manifest.Author))
        {
            lines.Add($"by {manifest.Author}");
        }

        if (GetSummary(manifest) is { } summary)
        {
            lines.Add(summary);
        }

        if (plugins.GetStatus(plugin.Folder) == PluginStatus.Failed && plugins.GetProblem(plugin.Folder) is { } problem)
        {
            lines.Add(problem);
        }

        return string.Join("\n", lines);
    }

    private static string? GetSummary(PluginManifest manifest) =>
        !string.IsNullOrWhiteSpace(manifest.Description) ? manifest.Description
        : !string.IsNullOrWhiteSpace(manifest.Punchline) ? manifest.Punchline : null;

    private async Task FillRows(ScreenContext<bool> screen)
    {
        if (_rows.Count == 0)
        {
            return;
        }

        // The rows empty themselves when they come up, and fill in the friend's name again when the player's choice of which
        // name to show (DisplayNameMode) is not the one they know. A row that has been drawn knows it, so the others get it
        // from the first one: those out of view would otherwise lose their name when they are scrolled to.
        await screen.NextFrame();
        await screen.NextFrame();
        if (screen.Ending.IsCancellationRequested)
        {
            return;
        }

        var nameMode = _rows[0].Widget.Get<int>("DisplayNameMode");
        foreach (var row in _rows)
        {
            row.Widget.Set("DisplayNameMode", nameMode);
            foreach (var part in (string[])["Rep_T_UI_LB_Icon", "Rep_T_UI_CMN_RNK_S", "Rep_T_UI_CMN_Platform"])
            {
                Hide(row.Widget.Get<IWidget>(part));
            }

            SetText(row.Widget.Get<IWidget>("TB_PlayerName"), row.Plugin.Name);
            SetText(row.Widget.Get<IWidget>("TB_Lounge"), row.Plugin.Manifest.Author ?? "");
            ShowIcon(row);
            ShowStatus(row);
        }

        SelectRow(0);
    }

    private void ShowIcon(Row row)
    {
        var image = row.Widget.Get<IWidget>("Rep_T_UI_CMN_Character_Icon_ListCharacter_Icon_List");
        try
        {
            if (row.Plugin.IconPath is { } path && WidgetHost.LoadImage(path) is var texture and not 0)
            {
                image?.Call("SetBrushFromTexture", texture, false); // false: keeps the row's size for it
                return;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException)
        {
            log.Warning($"The icon of plugins/{row.Plugin.Folder} can't be shown: {ex.Message}");
        }

        Hide(image); // an image without a texture is a white box
    }

    private void ShowStatus(Row row)
    {
        var status = plugins.GetStatus(row.Plugin.Folder);
        if (status == row.Status || row.StatusWidget is not { } widget)
        {
            return;
        }

        row.Status = status;
        var (text, color) = status switch
        {
            PluginStatus.Enabled => ("Enabled", StatusColor.Blue),
            PluginStatus.Disabled => ("Disabled", StatusColor.Grey),
            PluginStatus.Waiting => ("Waiting", StatusColor.Blue),
            PluginStatus.Pending => ("Pending", StatusColor.Grey),
            _ => ("Failed", StatusColor.Red),
        };
        SetText(widget.Get<IWidget>("TB_Status"), text);
        widget.Call("SetStatus", (int)color);
        if (_selectedRow >= 0 && _rows[_selectedRow] == row)
        {
            widget.Call("OnHover"); // SetStatus puts back the look of a row that is not selected
        }
    }

    private void SelectRow(int index)
    {
        if (index == _selectedRow)
        {
            return;
        }

        if (_selectedRow >= 0)
        {
            _rows[_selectedRow].Widget.Call("OnUnhovered");
        }

        _selectedRow = index;
        var row = _rows[index];
        row.Widget.Call("OnHuvered"); // the game's spelling; also plays its sound
        _list!.Call("ScrollWidgetIntoView", row.Widget, true);
        SetText(_description, GetSummary(row.Plugin.Manifest) ?? "");
    }

    private void AddTab(IWidget tabs, string title, bool needsOnline)
    {
        var widget = widgets.Create(TabClass);
        tabs.Call("AddChildToHorizontalBox", widget);
        SetText(widget.Get<IWidget>("TB_Title"), title);
        _tabs.Add(new Tab(widget, widget.Get<IWidget>("Button_Input")!, needsOnline));
    }

    /// <summary>Goes to the next tab that can be used in a direction, around the ends.</summary>
    private void StepTab(ScreenContext<bool> screen, int direction)
    {
        for (var i = 1; i < _tabs.Count; i++)
        {
            var next = (_selectedTab + direction * i + _tabs.Count * i) % _tabs.Count;
            if (_tabs[next].IsEnabled)
            {
                SelectTab(next);
                return;
            }
        }

        screen.PlaySound(MenuSound.NotAvailable);
    }

    private void SelectTab(int index)
    {
        if (index == _selectedTab)
        {
            return;
        }

        ShowSelected(_tabs[_selectedTab], false);
        _selectedTab = index;
        ShowSelected(_tabs[_selectedTab], true);
        _hoveredRow = -1;
        var isInstalled = index == InstalledTab;
        _list?.Call("SetVisibility", (int)(isInstalled ? WidgetVisibility.Visible : WidgetVisibility.Collapsed));
        SetText(_description, isInstalled && _selectedRow >= 0 ? GetSummary(_rows[_selectedRow].Plugin.Manifest) ?? "" : "");
    }

    private static void ShowSelected(Tab tab, bool isSelected)
    {
        tab.Widget.Set("IsActive", isSelected); // keeps the look when the mouse leaves the tab
        tab.Widget.Call(isSelected ? "OnHovered" : "OnUnhovered"); // the first also plays the game's sound for it
    }

    private void UpdateTabs()
    {
        var online = isOnline();
        foreach (var tab in _tabs)
        {
            var isEnabled = online || !tab.NeedsOnline;
            if (tab.IsEnabled != isEnabled)
            {
                tab.IsEnabled = isEnabled;
                tab.Widget.Call("SetIsEnabled", isEnabled); // no mouse
                tab.Widget.Call("SetRenderOpacity", isEnabled ? 1f : DisabledOpacity);
            }
        }
    }

    private static void SetText(IWidget? block, string text) => block?.Call("SetRawText", text, false);

    private static void Hide(IWidget? widget) => widget?.Call("SetVisibility", (int)WidgetVisibility.Collapsed);

    /// <summary>The friend list's statuses, by the color they give.</summary>
    private enum StatusColor
    {
        Grey = 0, // offline
        Blue = 1, // online
        Red = 3,  // in battle
    }

    private sealed class Tab(IWidget widget, IWidget button, bool needsOnline)
    {
        public IWidget Widget { get; } = widget;

        public IWidget Button { get; } = button;

        public bool NeedsOnline { get; } = needsOnline;

        public bool IsEnabled { get; set; } = true;
    }

    private sealed class Row(InstalledPlugin plugin, IWidget widget)
    {
        public InstalledPlugin Plugin { get; } = plugin;

        public IWidget Widget { get; } = widget;

        public IWidget Button { get; } = widget.Get<IWidget>("Button_Input")!;

        public IWidget? StatusWidget { get; } = widget.Get<IWidget>("WBP_UI_Lobby_FL_Status");

        /// <summary>The status it shows; null before the first.</summary>
        public PluginStatus? Status { get; set; }
    }
}
