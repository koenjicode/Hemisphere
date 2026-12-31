namespace ApiTest;

/// <summary>A plugin screen on the logo screen shown at start-up (<c>WBP_UI_StartUp_Licence</c>). It should fade in over the
/// menu with the Unreal Engine logo; select swaps between the two sets of logos, and back fades it out, also while a logo is
/// still coming in. The menu then carries on at the same row.
/// <para>The widget fades a set of logos out by itself after two seconds. For the Unreal Engine logo its <c>AnimUeFinished</c>
/// variable stops that.</para></summary>
internal sealed class TestScreen(IPluginLog log, Action<string, bool> check, MenuTransition transition = MenuTransition.Wipe)
    : PluginScreen<int>
{
    /// <summary><see cref="MenuTransition.None"/> leaves the menu that opened it on screen, under it.</summary>
    public override MenuTransition Transition => transition;

    private bool _isOther;
    private int _swaps;

    public override string WidgetClass => "/Game/UI/Widget/StartUp/WBP_UI_StartUp_Licence.WBP_UI_StartUp_Licence_C";

    public override Task OnOpenAsync(ScreenContext<int> screen)
    {
        var widget = screen.Widget;
        log.Info($"Screen: created {widget}.");

        widget.Set("RenderOpacity", 0.5f);
        check("Screen: Set changes a float variable", Math.Abs(widget.Get<float>("RenderOpacity") - 0.5f) < 0.001f);
        widget.Set("RenderOpacity", 1f);
        widget.Set("ToolTipText", "Hemisphere");
        check("Screen: a text variable reads back", widget.Get<string>("ToolTipText") == "Hemisphere");
        check("Screen: Call<bool> gives a return value", widget.Call<bool>("GetIsEnabled"));

        widget.Set("AnimUeFinished", true); // or the logo goes by itself
        check("Screen: a Blueprint function and its variable agree", widget.Call<bool>("IsAnimUeFinished"));

        widget.Call("OnPlayAnimUeIn"); // not waited for: the screen gets no buttons until this method is done
        return Task.CompletedTask;
    }

    public override void OnExit(ScreenContext<int> screen)
    {
        screen.PlaySound(MenuSound.Cancel);
        screen.Close(_swaps);
    }

    public override void OnDecide(ScreenContext<int> screen)
    {
        screen.PlaySound(MenuSound.Decide);
        _ = Swap(screen);
    }

    public override Task OnCloseAsync(ScreenContext<int> screen) => Show(screen, _isOther, isIn: false);

    private bool _isSwapping;

    private async Task Swap(ScreenContext<int> screen)
    {
        if (_isSwapping)
        {
            return;
        }

        _isSwapping = true;
        try
        {
            await Show(screen, _isOther, isIn: false);
            _isOther = !_isOther;
            _swaps++;
            if (!screen.IsClosing)
            {
                await Show(screen, _isOther, isIn: true);
            }
        }
        finally
        {
            _isSwapping = false;
        }
    }

    /// <summary>Plays one of the logo animations and waits for it to end.</summary>
    private async Task Show(ScreenContext<int> screen, bool isOther, bool isIn)
    {
        var set = isOther ? "Other" : "Ue";
        if (isOther && isIn)
        {
            screen.Widget.Set("AnimOtherFinished", false);
        }
        else if (isOther && screen.Widget.Get<bool>("AnimOtherFinished"))
        {
            return; // they have gone by themselves
        }

        var isDone = await screen.PlayAnimation($"OnPlayAnim{set}{(isIn ? "In" : "Out")}");
        log.Info($"Screen: {set} {(isIn ? "in" : "out")} {(isDone ? "finished" : "did not finish")}.");
    }
}
