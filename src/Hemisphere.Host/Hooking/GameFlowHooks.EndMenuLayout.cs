using System.Diagnostics;
using System.Numerics;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Flow;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Makes an edited end menu with many options look right. Both things are in the menu's Blueprint, <c>WBP_UI_Result_S3</c>:
/// <list type="bullet">
/// <item>The list is centred on a fixed point, so each option moves its bottom down by half a button. Past
/// <see cref="EndMenu.SafeAmountCount"/> the panel it is in goes up by as much, so the bottom stays where it is.</item>
/// <item>The buttons appear one by one, in an animation with eleven steps (<c>Dispatcher_Menu</c>). Later buttons would stay
/// invisible until the cursor is on them, so they are shown here.</item>
/// </list>
/// </summary>
internal sealed unsafe partial class GameFlowHooks
{
    private const string EndMenuPanel = "CanvasMenu"; // only holds the menu, and no animation moves it
    private const string EndMenuWidget = "WBP_UI_Result_New_Menu";
    private const string EndMenuList = "VerticalBox_133";
    private const int AnimatedButtons = 11;

    /// <summary>The time between two buttons in the game's animation.</summary>
    private static readonly TimeSpan ButtonInterval = TimeSpan.FromSeconds(0.1);

    private WidgetStore _widgets = null!;
    private EndMenuLayout? _endMenuLayout;
    private bool _hasEndMenuLayoutFailed;

    /// <summary>Call on every scene update while an edited menu is up.</summary>
    private void UpdateEndMenuLayout(OpenEndMenu menu)
    {
        if (menu.Options.Length <= EndMenu.SafeAmountCount || _hasEndMenuLayoutFailed)
        {
            return;
        }

        try
        {
            PlaceEndMenu(menu.Options.Length);
        }
        catch (Exception ex)
        {
            // The menu works without this.
            _hasEndMenuLayoutFailed = true;
            Logger.Warning($"The end menu's layout could not be changed, so many options may not fit: {ex.Message}");
        }
    }

    private void PlaceEndMenu(int count)
    {
        _widgets.CheckUsable();
        if (ResultMenu.Addresses.Instance.Value == 0)
        {
            throw new InvalidOperationException("The menu was not found on this game version.");
        }

        var resultMenu = ResultMenu.Instance();
        var widget = resultMenu == null ? null : resultMenu->Widget.Get();
        if (widget == null)
        {
            return; // still loading
        }

        // A menu that opens again after a bind has a new widget.
        var current = WidgetStore.ToRef(widget);
        if (_endMenuLayout is not { } layout || layout.Widget != current)
        {
            layout = _endMenuLayout = FindEndMenuParts(current);
        }

        if (!_widgets.IsAlive(layout.Panel) || !_widgets.IsAlive(layout.Menu) || !_widgets.IsAlive(layout.List)
            || _widgets.GetChildCount(layout.List) != count)
        {
            return; // the options are not in yet
        }

        if (!layout.IsPlaced && _widgets.GetChild(layout.List, 0) is { } button)
        {
            // The list's size can be from before the options were added, until it is drawn.
            var buttonHeight = _widgets.GetSize(button).Y;
            var listHeight = _widgets.GetSize(layout.List).Y;
            if (buttonHeight > 0 && listHeight > (count - 0.5f) * buttonHeight)
            {
                var offset = (count - EndMenu.SafeAmountCount) * (listHeight / count) / 2;
                _widgets.SetOffset(layout.Panel, new Vector2(0, -offset), this);
                layout.IsPlaced = true;
                Logger.Info($"End menu: {count} options, {listHeight:0} high, moved up by {offset:0}.");
            }
        }

        OpenLaterButtons(layout, count);
    }

    /// <summary>Opens the buttons that the game's animation has no steps for, each one once, as if it went on.</summary>
    private void OpenLaterButtons(EndMenuLayout layout, int count)
    {
        if (layout.NextButton >= count)
        {
            return;
        }

        if (layout.LastButtonTime == 0)
        {
            // HasInAnimationFinished is also false while any button opens, so it only counts before the first one here. It is for
            // when the start of the game's last button was missed.
            if ((_widgets.GetChild(layout.List, AnimatedButtons - 1) is { } last && _widgets.CallBool(last.Object, "IsAnyAnimationPlaying"))
                || _widgets.CallBool(layout.Widget.Object, "HasInAnimationFinished"))
            {
                layout.LastButtonTime = Stopwatch.GetTimestamp();
            }

            return;
        }

        if (Stopwatch.GetElapsedTime(layout.LastButtonTime) >= ButtonInterval)
        {
            layout.LastButtonTime = Stopwatch.GetTimestamp();
            var index = layout.NextButton++;
            _widgets.Call(layout.Menu.Object, "PlayButtonAnimIn", &index);
        }
    }

    private EndMenuLayout FindEndMenuParts(WidgetStore.Ref widget)
    {
        if (_widgets.FindPart(widget, EndMenuPanel) is { } panel && _widgets.FindPart(panel, EndMenuWidget) is { } menu
            && _widgets.FindPart(menu, EndMenuList) is { } list)
        {
            return new EndMenuLayout(widget, panel, menu, list);
        }

        throw new InvalidOperationException("Its widget has no list that Hemisphere knows.");
    }

    /// <summary>Puts the panel back, in case the game uses the widget again for a menu of its own.</summary>
    private void ResetEndMenuLayout()
    {
        _hasEndMenuLayoutFailed = false;
        if (_endMenuLayout is { } layout)
        {
            _endMenuLayout = null;
            _widgets.Reset(layout.Panel);
        }
    }

    /// <summary>The parts of one end menu widget, and what was done to them.</summary>
    private sealed class EndMenuLayout(WidgetStore.Ref widget, WidgetStore.Ref panel, WidgetStore.Ref menu, WidgetStore.Ref list)
    {
        public WidgetStore.Ref Widget { get; } = widget;

        public WidgetStore.Ref Panel { get; } = panel;

        public WidgetStore.Ref Menu { get; } = menu;

        public WidgetStore.Ref List { get; } = list;

        public bool IsPlaced { get; set; }

        /// <summary>The next button to open. Only goes up, so that none opens twice.</summary>
        public int NextButton { get; set; } = AnimatedButtons;

        /// <summary>When the button before <see cref="NextButton"/> started to open, or 0 when the game's own are not that far
        /// yet.</summary>
        public long LastButtonTime { get; set; }
    }
}
