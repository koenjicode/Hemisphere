using Hemisphere;
using Hemisphere.Plugin.Services;

namespace ApiTest;

/// <summary>
/// A plugin screen on a widget that is not the game's: <c>WBP_UI_TextTest</c>, from <c>HemispherePakContent</c> in the game's
/// <c>Paks/Mods</c> folder. It has one text, and its <c>RandomText</c> function puts a random line from a list in it: the top
/// face button (Triangle, Y) calls it. The same line can come up twice in a row. Its entrance animation is its own, from its
/// <c>Event Construct</c>; its closing one is its <c>PlayAnimOut</c> function.
/// </summary>
internal sealed class TextTestScreen(IPluginLog log) : PluginScreen<int>
{
    private int _calls;

    public override string WidgetClass =>
        "/Game/UI/Widget/Hemisphere/Internal/UI/Widget/Debug/WBP_UI_TextTest.WBP_UI_TextTest_C";

    /// <summary>The function in the widget that plays its closing animation. The animation's own name would do too.</summary>
    public override string? CloseAnimation => "PlayAnimOut";

    /// <summary>True from the start until the screen closes, for the navigation bar prompt.</summary>
    public bool IsOpen { get; private set; } = true;

    public override Task OnOpenAsync(ScreenContext<int> screen)
    {
        log.Info($"Text screen: created {screen.Widget}, text \"{ReadText(screen)}\".");
        return Task.CompletedTask;
    }

    public override void OnExit(ScreenContext<int> screen)
    {
        screen.PlaySound(MenuSound.Cancel);
        screen.Close(_calls);
    }

    public override void OnUpdate(ScreenContext<int> screen)
    {
        if (screen.IsPressed(PadButtons.FaceTop))
        {
            screen.PlaySound(MenuSound.Decide);
            screen.Widget.Call("RandomText");
            _calls++;
            log.Info($"Text screen: RandomText gave \"{ReadText(screen)}\".");
        }
    }

    public override async Task OnCloseAsync(ScreenContext<int> screen)
    {
        // As the default does, with a log line.
        var isPlayed = await screen.PlayAnimation(CloseAnimation!);
        log.Info($"Text screen: {CloseAnimation} {(isPlayed ? "finished" : "is not there or did not finish")}.");
        IsOpen = false;
    }

    private static string? ReadText(ScreenContext<int> screen) =>
        screen.Widget.Get<IWidget>("PolarisTestText")?.Call<string>("GetText");
}
