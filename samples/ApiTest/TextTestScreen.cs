using Hemisphere;
using Hemisphere.Plugin.Services;

namespace ApiTest;

/// <summary>
/// A plugin screen on a widget that is not the game's: <c>WBP_TextTest</c>, from <c>HemispherePakContent</c> in the game's
/// <c>Paks/Mods</c> folder. It has one text, and its <c>RandomText</c> function puts a random line from a list in it: the top
/// face button (Triangle, Y) calls it. The same line can come up twice in a row.
/// </summary>
internal sealed class TextTestScreen(IPluginLog log) : PluginScreen<int>
{
    private int _calls;

    public override string WidgetClass => "/Game/UI/Widget/Hemisphere/WBP_TextTest.WBP_TextTest_C";

    /// <summary>True from the start until the screen closes, for the navigation bar prompt.</summary>
    public bool IsOpen { get; private set; } = true;

    public override Task OnOpenAsync(ScreenContext<int> screen)
    {
        log.Info($"Text screen: created {screen.Widget}, text \"{ReadText(screen)}\".");
        return Task.CompletedTask;
    }

    public override void OnUpdate(ScreenContext<int> screen)
    {
        if (screen.IsPressed(screen.Back))
        {
            screen.PlaySound(MenuSound.Cancel);
            screen.Close(_calls);
        }
        else if (screen.IsPressed(PadButtons.FaceTop))
        {
            screen.PlaySound(MenuSound.Decide);
            screen.Widget.Call("RandomText");
            _calls++;
            log.Info($"Text screen: RandomText gave \"{ReadText(screen)}\".");
        }
    }

    public override Task OnCloseAsync(ScreenContext<int> screen)
    {
        IsOpen = false;
        return Task.CompletedTask;
    }

    private static string? ReadText(ScreenContext<int> screen) =>
        screen.Widget.Get<IWidget>("PolarisTestText")?.Call<string>("GetText");
}
