namespace ApiTest;

/// <summary>A plugin screen on the game's Player Match friend list, <c>WBP_UI_PM_FriendList</c>. That widget is a wrapper: its
/// <c>Show</c> creates the Community friend list and keeps it in <c>friendList</c>, and <c>HasClosed</c> turns true once that
/// list has gone. The list reads the buttons itself, also back, so this screen closes when the list has. Offline it may be
/// empty.</summary>
internal sealed class FriendListScreen(IPluginLog log, IWidgets widgets) : PluginScreen<bool>
{
    private IWidget? _list;
    private int _depth;

    public override string WidgetClass => "/Game/UI/Widget/PlayerMatch/WBP_UI_PM_FriendList.WBP_UI_PM_FriendList_C";

    public override async Task OnOpenAsync(ScreenContext<bool> screen)
    {
        screen.Widget.Call("Show");
        await screen.NextFrame();
        _list = screen.Widget.Get<IWidget>("friendList");
        log.Info($"Friend list: {(_list is null ? "Show made no list" : $"Show made {_list}")}.");
        if (_list is not null)
        {
            widgets.LogTree(_list);
        }
    }

    public override void OnExit(ScreenContext<bool> screen)
    {
        // The list closes itself. Without one there is nothing that would.
        if (_list is not { IsValid: true })
        {
            base.OnExit(screen);
        }
    }

    public override void OnUpdate(ScreenContext<bool> screen)
    {
        if (screen.Depth != _depth)
        {
            _depth = screen.Depth;
            log.Info($"Friend list: depth {_depth}.");
        }

        // The profile button asks the game's screen to open a profile, and the list waits until that has closed. Nothing opens
        // one here, so tell the list to go on.
        if (_list is { IsValid: true } && _list.Get<bool>("IsShortProfileOpen"))
        {
            log.Info("Friend list: it asked for a profile, which this test doesn't show.");
            _list.Call("OnCloseShortProfile");
        }

        if (screen.Widget.Call<bool>("HasClosed"))
        {
            log.Info("Friend list: the list closed itself.");
            screen.Close(true);
        }
    }

    public override Task OnCloseAsync(ScreenContext<bool> screen)
    {
        // The list is a widget of its own on the screen: it goes with the wrapper.
        if (_list is { IsValid: true })
        {
            _list.Call("RemoveFromParent");
        }

        return Task.CompletedTask;
    }
}
