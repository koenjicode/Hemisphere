using Hemisphere;
using Hemisphere.Plugin.Services;

namespace ApiTest;

/// <summary>
/// Going back on Hemisphere's own widget, <c>WBP_UI_TextTest</c>, whose one text shows where the player is. The top face button
/// opens a level, up to three; select opens a modal, and the left face button shows a second screen of the same kind. Back
/// closes one level at a time. At the root it asks before it leaves, on the first screen only.
/// </summary>
internal sealed class LevelTestScreen(IPluginLog log, IModalGui modals, IWidgets widgets, Action<string, bool> check, int number = 1)
    : PluginScreen<int>
{
    private const int MaxLevels = 3;

    private int _levels;
    private int _backs;
    private bool _isAsking;

    public override string WidgetClass =>
        "/Game/UI/Widget/Hemisphere/Internal/UI/Widget/Debug/WBP_UI_TextTest.WBP_UI_TextTest_C";

    public override string? CloseAnimation => "PlayAnimOut";

    public override async Task OnOpenAsync(ScreenContext<int> screen)
    {
        await base.OnOpenAsync(screen);
        check($"Levels: screen {number} starts at depth 0", screen.Depth == 0);
        check($"Levels: screen {number} knows where it came from",
            number == 1 ? screen.Previous is null : screen.Previous is LevelTestScreen);
        ShowPlace(screen);
    }

    public override void OnDecide(ScreenContext<int> screen)
    {
        screen.PlaySound(MenuSound.Decide);
        _ = ShowModal(screen);
    }

    public override void OnUpdate(ScreenContext<int> screen)
    {
        if (screen.IsPressed(PadButtons.FaceTop) && _levels < MaxLevels)
        {
            screen.PlaySound(MenuSound.Decide);
            screen.PushLevel(() => _levels++, () => _levels--);
            check($"Levels: depth is {_levels} after opening a level", screen.Depth == _levels);
            ShowPlace(screen);
        }
        else if (screen.IsPressed(PadButtons.FaceLeft))
        {
            screen.PlaySound(MenuSound.Decide);
            _ = ShowNext(screen);
        }
    }

    public override void OnBack(ScreenContext<int> screen)
    {
        base.OnBack(screen);
        _backs++;
        check($"Levels: depth is {_levels} after going back", screen.Depth == _levels);
        ShowPlace(screen);
    }

    public override void OnExit(ScreenContext<int> screen)
    {
        check("Levels: OnExit only comes at the root", _levels == 0);
        if (number == 1)
        {
            _ = AskToLeave(screen);
            return;
        }

        screen.PlaySound(MenuSound.Cancel);
        screen.Close(_backs);
    }

    private async Task ShowModal(ScreenContext<int> screen)
    {
        var picked = modals.ShowChoice(new ModalChoiceOptions { Text = "Back closes only this modal.", Options = ["OK"], CanCancel = true });
        check("Levels: a modal adds one to the depth", screen.Depth == _levels + 1);
        log.Info($"Levels: the modal closed with {await picked}; screen {number} is {(screen.IsClosing ? "closing" : "still open")}.");
    }

    private async Task AskToLeave(ScreenContext<int> screen)
    {
        if (_isAsking)
        {
            return;
        }

        _isAsking = true;
        try
        {
            if (await modals.ShowChoice(new ModalChoiceOptions { Text = "Leave this screen?", Options = ["Yes", "No"], CanCancel = true }) == 0)
            {
                screen.Close(_backs);
            }
        }
        finally
        {
            _isAsking = false;
        }
    }

    private async Task ShowNext(ScreenContext<int> screen)
    {
        var levels = _levels;
        var backs = await widgets.Show(new LevelTestScreen(log, modals, widgets, check, number + 1));
        log.Info($"Levels: screen {number + 1} closed after {backs} levels; back on screen {number}.");
        check($"Levels: screen {number} kept its levels", _levels == levels && screen.Widget.IsValid);
    }

    private void ShowPlace(ScreenContext<int> screen) =>
        screen.Widget.Get<IWidget>("PolarisTestText")?.Call("SetText", $"Screen {number}, level {_levels}");
}
