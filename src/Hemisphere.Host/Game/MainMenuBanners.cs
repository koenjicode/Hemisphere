using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// The event banners of main menu entries (<see cref="Plugin.Services.IMainMenuEntry.BannerText"/>). The game doesn't send its
/// own banner flag when it creates the rows, only when it updates one, so this calls the row's <c>Set Event Ribbon</c> itself
/// once the rows are there. That makes a <c>WBP_UI_LobbyEL_Icon_Event</c> after the label, whose text is always the Tekken
/// Fight Lounge's: its <c>TB_Event</c> then gets a text id of Hemisphere's.
/// <para>
/// The rows of every tab are made when the menu opens and stay until it closes; showing a tab only changes their visibility.
/// </para>
/// Everything but <see cref="Expect"/> and <see cref="OnMenuDrawn"/> runs on the engine tick: making the widget loads it,
/// which needs the main stack.
/// </summary>
internal sealed class MainMenuBanners
{
    private const string TextIdPrefix = "HEMI_BANNER_";
    private const string MenuWidget = "WBP_UI_MainMenu";
    private const int TriesPerMenu = 10;
    private const int TicksBetweenTries = 15;

    private readonly WidgetStore _widgets;
    private readonly Func<nint> _controller;
    private readonly MainMenuHooks _hooks;
    private readonly Dictionary<int, (WidgetStore.Ref Row, WidgetStore.Ref Text)> _shown = [];

    private int[] _expected = []; // item ids; replaced, never changed
    private int[] _current = [];  // the ones _shown and the counters below are about
    private bool _isDrawn;        // the menu was drawn or its cursor moved since the last tick
    private bool _isReady;        // it was drawn at least once
    private int _triesLeft;
    private int _wait;

    /// <param name="framework">Its tick runs the changes.</param>
    /// <param name="widgets">Finds the rows.</param>
    /// <param name="hooks">Has the entries, and looks up the banners' texts.</param>
    /// <param name="controller">The main menu controller while the main menu is open; 0 otherwise.</param>
    public MainMenuBanners(Framework framework, WidgetStore widgets, MainMenuHooks hooks, Func<nint> controller)
    {
        _widgets = widgets;
        _hooks = hooks;
        _controller = controller;
        hooks.AddTextSource(TextIdPrefix, hooks.ResolveBannerText);
        framework.Update += _ => Update();
    }

    /// <summary>The entries with a banner in the menu the game is opening. May run in the menu's fiber.</summary>
    public void Expect(IEnumerable<int> itemIds)
    {
        Volatile.Write(ref _isDrawn, false);
        Volatile.Write(ref _expected, [.. itemIds]);
    }

    /// <summary>The menu's rows are there, or its cursor moved. Runs in the menu's fiber, so it only notes it.</summary>
    public void OnMenuDrawn() => Volatile.Write(ref _isDrawn, true);

    private void Update()
    {
        var expected = Volatile.Read(ref _expected);
        if (!ReferenceEquals(expected, _current))
        {
            _current = expected;
            _shown.Clear();
            _isReady = false;
            _triesLeft = TriesPerMenu;
            _wait = 0;
        }

        if (expected.Length == 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _isDrawn, false))
        {
            _isReady = true;
            KeepTexts();
        }

        if (!_isReady || _triesLeft == 0 || _shown.Count == expected.Length || _wait-- > 0 || _controller() == 0)
        {
            return;
        }

        _wait = TicksBetweenTries;
        _triesLeft--;
        try
        {
            ShowMissing(expected);
        }
        catch (Exception ex)
        {
            _triesLeft = 0;
            Logger.Error("Main menu: showing the entries' banners failed.", ex);
            return;
        }

        if (_triesLeft == 0 && _shown.Count < expected.Length)
        {
            Logger.Warning($"Main menu: {expected.Length - _shown.Count} of {expected.Length} entries with a banner have no row to show it on.");
        }
    }

    private unsafe void ShowMissing(int[] expected)
    {
        if (_widgets.FindShown(MenuWidget) is not { } menu)
        {
            return;
        }

        foreach (var row in GetRows(menu.Object))
        {
            var itemId = (int)UnrealReflection.Get((UObject*)row, "id", typeof(int))!;
            if (!expected.Contains(itemId) || _shown.ContainsKey(itemId) || string.IsNullOrEmpty(_hooks.ResolveBannerText(itemId)))
            {
                continue;
            }

            UnrealReflection.Call((UObject*)row, "Set Event Ribbon", [true], null);
            var banner = GetObject((UObject*)row, "eventRibbon");
            if (banner == null)
            {
                continue; // not made; tried again
            }

            var text = GetObject(banner, "TB_Event");
            if (text == null)
            {
                throw new InvalidOperationException("The game's event banner has no text.");
            }

            UnrealReflection.Call(text, "SetTextID", [TextIdPrefix + itemId], null);
            _shown[itemId] = (WidgetStore.ToRef((UObject*)row), WidgetStore.ToRef(text));
        }
    }

    /// <summary>The banner sets the game's text whenever it is put on screen, so this puts Hemisphere's back if that happened,
    /// and has banners made again whose row is gone.</summary>
    private unsafe void KeepTexts()
    {
        try
        {
            foreach (var (itemId, (row, text)) in _shown.ToArray())
            {
                if (!_widgets.IsAlive(row) || !_widgets.IsAlive(text))
                {
                    _shown.Remove(itemId);
                    _triesLeft = TriesPerMenu;
                    continue;
                }

                var textId = TextIdPrefix + itemId;
                if ((string?)UnrealReflection.Get(text.Object, "textId", typeof(string)) != textId)
                {
                    UnrealReflection.Call(text.Object, "SetTextID", [textId], null);
                }
            }
        }
        catch (Exception ex)
        {
            _shown.Clear();
            _triesLeft = 0;
            Logger.Error("Main menu: keeping the entries' banner texts failed.", ex);
        }
    }

    /// <summary>The rows of every tab. Sub menus are in the same place, but no entry of one is expected.</summary>
    private unsafe List<nint> GetRows(UObject* menu)
    {
        var rows = new List<nint>();
        var lists = GetObject(menu, "WBP_UI_MainMenu_Menu");
        var box = lists == null ? null : GetObject(lists, "HorizontalBox_71");
        if (box == null)
        {
            throw new InvalidOperationException("The main menu's lists were not found.");
        }

        foreach (var list in _widgets.GetChildren(WidgetStore.ToRef(box)))
        {
            rows.AddRange(UnrealReflection.GetObjects(list.Object, "OrderedItems"));
        }

        return rows;
    }

    private static unsafe UObject* GetObject(UObject* target, string name) =>
        (UObject*)(nint)UnrealReflection.Get(target, name, typeof(nint))!;
}
