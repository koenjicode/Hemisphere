using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Plugins;
using Hemisphere.Plugin.Services;
using Hemisphere.UI;
using Hemisphere.Utility;

namespace Hemisphere.Host.Internal;

/// <summary>
/// The Hemisphere Plugins page, on Hemisphere's own widget <c>WBP_UI_PluginInstaller</c> from <c>HemispherePakContent</c>. The
/// widget has an empty row, <c>Tabs</c>, which this fills with the game's friend list tabs, and a scroll box, <c>List</c>, which it
/// fills with a <c>WBP_UI_PluginInstaller_Entry</c> for each plugin.
/// <para>
/// Installed Plugins lists the plugin folders. Up and down (or the mouse) select one, and select opens its options: enable or
/// disable it, and its own settings. Downloadable Plugins has no content yet, so it is disabled.
/// </para>
/// </summary>
internal sealed class PluginInstallerScreen(
    IWidgets widgets, PluginManager plugins, ModalHooks modals, IPluginLog log, Func<bool> isOnline,
    Func<string, Func<Task>?> getSettingsPage) : PluginScreen<bool>, IHostScreen
{
    private const string TabClass = "/Game/UI/Widget/LobbyCommunity/WBP_UI_Lobby_FL_Tab_Button.WBP_UI_Lobby_FL_Tab_Button_C";
    private const string RowClass =
        "/Game/UI/Widget/Hemisphere/Internal/UI/Widget/PluginInstaller/WBP_UI_PluginInstaller_Entry.WBP_UI_PluginInstaller_Entry_C";
    private const float DisabledOpacity = 0.4f; // a tab
    private const float DisabledPluginOpacity = 0.5f;
    private const int InstalledTab = 0;
    private const string SettingsOption = "Plugin Settings";
    private const int StartFrames = 60;    // for a plugin that waits for a game state
    private const int SettingsFrames = 10; // a settings page can open a frame or two after it was added
    private const bool HasDownloads = false; // Downloadable Plugins has nothing to show yet, so its tab stays disabled

    private static readonly byte[] White = MemoryMarshal.AsBytes<float>([1f, 1f, 1f, 1f]).ToArray(); // an FLinearColor

    private readonly List<Tab> _tabs = [];
    private readonly List<Row> _rows = [];
    private IWidget? _list;
    private int _selectedTab;
    private int _selectedRow = -1;
    private int _hoveredRow = -1;
    private bool _isBusy; // a plugin's options or settings are open

    public override string WidgetClass =>
        "/Game/UI/Widget/Hemisphere/Internal/UI/Widget/PluginInstaller/WBP_UI_PluginInstaller.WBP_UI_PluginInstaller_C";

    public override string? OpenAnimation => "FadeIn";

    public override bool ClosesInReverse => true;

    public override async Task OnOpenAsync(ScreenContext<bool> screen)
    {
        screen.Widget.Call("SetRenderOpacity", 0f); // the animation's first frame comes a frame after it starts
        var tabs = screen.Widget.Get<IWidget>("Tabs") ?? throw new InvalidOperationException("The widget's Tabs is empty.");
        AddTab(tabs, "Installed Plugins", needsOnline: false);
        AddTab(tabs, "Downloadable Plugins", needsOnline: true);
        UpdateTabs();
        ShowSelected(_tabs[_selectedTab], true);

        _list = screen.Widget.FindPart("List");
        if (_list is null)
        {
            log.Warning("WBP_UI_PluginInstaller has no List, so the plugins can't be shown. Is HemispherePakContent up to date?");
        }
        else
        {
            FillList(_list);
        }

        var entrance = base.OnOpenAsync(screen);
        await screen.NextFrame();
        if (!screen.Ending.IsCancellationRequested)
        {
            screen.Widget.Call("SetRenderOpacity", 1f);
        }

        await entrance;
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
        foreach (var row in _rows)
        {
            ShowStatus(row); // plugins load, fail and hot reload while the page is open
        }

        if (!_tabs[_selectedTab].IsEnabled)
        {
            SelectTab(InstalledTab); // the connection dropped; the first tab always works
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
            MoveTo(screen, isNewPress ? (next + _rows.Count) % _rows.Count : Math.Clamp(next, 0, _rows.Count - 1));
            return;
        }

        // The mouse selects a row when it moves onto one, so it doesn't pull the selection back from the pad.
        var hovered = _list!.Call<bool>("IsHovered") ? _rows.FindIndex(static row => row.Button.Call<bool>("IsHovered")) : -1;
        if (hovered != _hoveredRow)
        {
            _hoveredRow = hovered;
            if (hovered >= 0)
            {
                MoveTo(screen, hovered);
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
            var toggle = isEnabled ? "Disable" : "Enable";
            string[] options = GetSettings(folder) is not null ? [SettingsOption, toggle] : [toggle];
            var choice = await modals.ShowChoice(new ModalChoiceOptions
            {
                Text = Describe(row.Plugin),
                Options = [.. options.Select(static option => (HemisphereText)option)],
            }, log);
            if (screen.Ending.IsCancellationRequested || choice < 0)
            {
                return;
            }

            if (options[choice] == SettingsOption)
            {
                await OpenSettings(folder);
                return;
            }

            plugins.SetEnabled(folder, !isEnabled);
            if (!isEnabled && await WaitForSettings(screen, folder) && await AskForSettings(row.Plugin)
                && !screen.Ending.IsCancellationRequested)
            {
                await OpenSettings(folder);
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

    private Task OpenSettings(string folder) => GetSettings(folder)?.Invoke() ?? Task.CompletedTask; // may have been unloaded meanwhile

    /// <summary>Waits for a plugin that was just enabled to start.</summary>
    /// <returns>Whether it has settings to open. False when it did not start, as during an online match.</returns>
    private async Task<bool> WaitForSettings(ScreenContext<bool> screen, string folder)
    {
        for (var i = 0; i < 3; i++)
        {
            await screen.NextFrame(); // the change is made on the next frame, unless it has to wait
        }

        if (plugins.GetStatus(folder) == PluginStatus.Pending)
        {
            return false;
        }

        await screen.WaitUntil(() => plugins.GetStatus(folder) != PluginStatus.Waiting, StartFrames);
        return plugins.GetStatus(folder) == PluginStatus.Enabled
            && await screen.WaitUntil(() => GetSettings(folder) is not null, SettingsFrames);
    }

    private async Task<bool> AskForSettings(InstalledPlugin plugin) => await modals.ShowChoice(new ModalChoiceOptions
    {
        Text = $"{plugin.Name} is now enabled.\nWould you like to change its settings?",
        Options = ["Yes", "No"],
    }, log) == 0;

    /// <summary>What Plugin Settings opens: the plugin's settings page where Options pages can open, or else what the plugin
    /// opens itself. Null when it has neither.</summary>
    private Func<Task>? GetSettings(string folder) =>
        plugins.IsEnabled(folder) ? getSettingsPage(folder) ?? plugins.GetSettings(folder) : null;

    private string Describe(InstalledPlugin plugin)
    {
        var (manifest, lines) = (plugin.Manifest, new List<string>());
        lines.Add(string.IsNullOrWhiteSpace(manifest.Version) ? plugin.Name : $"{plugin.Name} {manifest.Version}");
        if (!string.IsNullOrWhiteSpace(manifest.Author))
        {
            lines.Add($"by {manifest.Author}");
        }

        if (FirstText(manifest.Description, manifest.Punchline) is { } summary)
        {
            lines.Add(summary);
        }

        if (plugins.GetStatus(plugin.Folder) == PluginStatus.Failed && plugins.GetProblem(plugin.Folder) is { } problem)
        {
            lines.Add(problem.Reason);
        }

        return string.Join("\n", lines);
    }

    private static string? FirstText(params ReadOnlySpan<string?> texts)
    {
        foreach (var text in texts)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }

        return null;
    }

    private void FillList(IWidget list)
    {
        list.Call("ClearChildren"); // entries placed in the editor, to see the layout
        try
        {
            foreach (var plugin in plugins.GetInstalled())
            {
                var row = new Row(plugin, widgets.Create(RowClass));
                list.Call("AddChild", row.Widget);
                _rows.Add(row);
                SetText(row.Widget.Get<IWidget>("TB_Name"), plugin.Name);
                SetText(row.Widget.Get<IWidget>("TB_Description"), FirstText(plugin.Manifest.Punchline, plugin.Manifest.Description) ?? "");
                Hide(row.Widget.Get<IWidget>("Img_New")); // no updates or download counts yet
                Hide(row.Widget.Get<IWidget>("Img_Download"));
                ShowStatus(row);
                ShowIcon(row);
            }
        }
        catch (InvalidOperationException ex)
        {
            log.Warning($"The plugins can't be shown: {ex.Message} Is HemispherePakContent up to date?");
        }

        if (_rows.Count > 0)
        {
            SelectRow(0);
        }
    }

    /// <summary>Dims the card of a plugin that is disabled or didn't load, and says which in its info text. Does nothing while
    /// that stays the same.</summary>
    private void ShowStatus(Row row)
    {
        var folder = row.Plugin.Folder;
        var offReason = plugins.GetStatus(folder) switch
        {
            PluginStatus.Failed => (plugins.GetProblem(folder) ?? PluginProblem.Failed).Summary,
            _ => plugins.IsEnabled(folder) ? "" : "Disabled",
        };
        if (row.OffReason == offReason)
        {
            return;
        }

        row.OffReason = offReason;
        row.Widget.FindPart("Canvas_Card")?.Call("SetRenderOpacity", offReason.Length == 0 ? 1f : DisabledPluginOpacity);
        SetText(row.Widget.Get<IWidget>("TB_Info"), GetInfo(row.Plugin.Manifest, offReason));
    }

    private static string GetInfo(PluginManifest manifest, string offReason) =>
        string.Join(" | ", new[] { offReason, manifest.Author, manifest.Version }
            .Where(static part => !string.IsNullOrWhiteSpace(part)));

    private void ShowIcon(Row row)
    {
        var image = row.Widget.Get<IWidget>("Img_Icon");
        try
        {
            if (row.Plugin.IconPath is { } path && WidgetHost.LoadImage(path) is var texture and not 0)
            {
                image?.Call("SetBrushFromTexture", texture, false); // false: keeps the entry's size for it
                image?.Call("SetColorAndOpacity", White); // without a picture it is a dark square
                return;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException)
        {
            log.Warning($"The icon of plugins/{row.Plugin.Folder} can't be shown: {ex.Message}");
        }
    }

    private void MoveTo(ScreenContext<bool> screen, int index)
    {
        if (index != _selectedRow)
        {
            screen.PlaySound(MenuSound.Move);
            SelectRow(index);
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
            _rows[_selectedRow].Widget.Call("SetSelected", false);
        }

        _selectedRow = index;
        var row = _rows[index];
        row.Widget.Call("SetSelected", true);
        _list!.Call("ScrollWidgetIntoView", row.Widget, true);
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
        _list?.Call("SetVisibility", (int)(index == InstalledTab ? WidgetVisibility.Visible : WidgetVisibility.Collapsed));
    }

    private static void ShowSelected(Tab tab, bool isSelected)
    {
        tab.Widget.Set("IsActive", isSelected); // keeps the look when the mouse leaves the tab
        tab.Widget.Call(isSelected ? "OnHovered" : "OnUnhovered"); // the first also plays the game's sound for it
    }

    private void UpdateTabs()
    {
        var online = HasDownloads && isOnline();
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

        /// <summary>Why the plugin is not on, as its card shows it. Empty when it is on, null before it was shown.</summary>
        public string? OffReason { get; set; }
    }
}
