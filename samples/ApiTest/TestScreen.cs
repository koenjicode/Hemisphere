using Hemisphere;
using Hemisphere.Plugin.Services;

namespace ApiTest;

/// <summary>
/// A plugin screen on one of the game's simplest widgets, the logo screen shown at start-up (<c>WBP_UI_StartUp_Licence</c>):
/// a background and two sets of logos, each with an In and an Out animation and nothing to fill. It should fade in over the
/// menu that opened it with the Unreal Engine logo and take the buttons: select swaps between the two sets of logos, back
/// fades it out. The menu then carries on at the same row. Also checks widget functions and variables by name.
/// </summary>
internal sealed class TestScreen(IPluginLog log, Action<string, bool> check, bool hideCaller = true) : PluginScreen<int>
{
    /// <summary>False to leave the menu that opened it on screen, under it.</summary>
    public override bool HideCaller => hideCaller;

    private bool _isOther;
    private int _swaps;

    public override string WidgetClass => "/Game/UI/Widget/StartUp/WBP_UI_StartUp_Licence.WBP_UI_StartUp_Licence_C";

    public override async Task OnOpenAsync(ScreenContext<int> screen)
    {
        var widget = screen.Widget;
        log.Info($"Screen: created {widget}.");

        widget.Set("RenderOpacity", 0.5f);
        check("Screen: Set changes a float variable", Math.Abs(widget.Get<float>("RenderOpacity") - 0.5f) < 0.001f);
        widget.Set("RenderOpacity", 1f);
        widget.Set("ToolTipText", "Hemisphere");
        check("Screen: a text variable reads back", widget.Get<string>("ToolTipText") == "Hemisphere");
        check("Screen: Call<bool> gives a return value", widget.Call<bool>("GetIsEnabled"));

        await Show(screen, isOther: false, isIn: true);
        check("Screen: a Blueprint function and its variable agree",
            widget.Call<bool>("IsAnimUeFinished") == widget.Get<bool>("AnimUeFinished"));
    }

    public override void OnUpdate(ScreenContext<int> screen)
    {
        if (screen.IsPressed(screen.Back))
        {
            screen.PlaySound(MenuSound.Cancel);
            screen.Close(_swaps);
        }
        else if (screen.IsPressed(screen.Decide))
        {
            screen.PlaySound(MenuSound.Decide);
            _ = Swap(screen);
        }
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
        screen.Widget.Call($"OnPlayAnim{set}{(isIn ? "In" : "Out")}");
        await screen.NextFrame(); // the flag is cleared when the animation starts
        var isDone = await screen.WaitUntil(() => screen.Widget.Call<bool>($"IsAnim{set}Finished"));
        log.Info($"Screen: {set} {(isIn ? "in" : "out")} {(isDone ? "finished" : "did not finish")}.");
    }
}
