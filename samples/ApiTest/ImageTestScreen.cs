using System.Diagnostics;
using Hemisphere;
using Hemisphere.Helper;
using Hemisphere.Plugin.Services;

namespace ApiTest;

/// <summary>
/// Pictures from files and from the game, on the widgets of the Hemisphere Plugins page: one card for each picture, with how long
/// it took to load. The cards that should fail keep the dark square they start with.
/// </summary>
internal sealed class ImageTestScreen(IPluginLog log, IWidgets widgets, Action<string, bool> check) : PluginScreen<bool>
{
    private const string Folder = "/Game/UI/Widget/Hemisphere/Internal/UI/Widget/PluginInstaller/";
    private const string CardClass = Folder + "WBP_UI_PluginInstaller_Entry.WBP_UI_PluginInstaller_Entry_C";

    private static readonly byte[] White = [.. Enumerable.Repeat(BitConverter.GetBytes(1f), 4).SelectMany(static b => b)]; // FLinearColor

    public override string WidgetClass => Folder + "WBP_UI_PluginInstaller.WBP_UI_PluginInstaller_C";

    public override string? OpenAnimation => "FadeIn";

    public override bool ClosesInReverse => true;

    public override Task OnOpenAsync(ScreenContext<bool> screen)
    {
        var list = screen.Widget.FindPart("List") ?? throw new InvalidOperationException("The widget has no List.");
        list.Call("ClearChildren");
        AddCard(list, "PNG", HemisphereImage.File("images/circle.png"), "A blue circle, see-through around it", true);
        AddCard(list, "Same PNG again", HemisphereImage.File("images/circle.png"), "The same circle", true);
        AddCard(list, "PNG, own size", HemisphereImage.File("images/wide.png"), "Stripes, 320 x 80: wide, or squeezed if the card's size is fixed", true, true);
        AddCard(list, "Game texture", HemisphereImage.Game("/Game/UI/Widget/Elements/Texture/T_UI_Icon_Clock_S.T_UI_Icon_Clock_S"),
            "The main menu's clock", true);
        AddCard(list, "Missing file", HemisphereImage.File("images/missing.png"), "Stays a plain square", false);
        AddCard(list, "Not a PNG", HemisphereImage.File("images/broken.png"), "Stays a plain square", false);
        return base.OnOpenAsync(screen);
    }

    private void AddCard(IWidget list, string name, HemisphereImage image, string expected, bool shouldLoad, bool matchSize = false)
    {
        var card = widgets.Create(CardClass);
        list.Call("AddChild", card);
        foreach (var unused in new[] { "Img_New", "Img_Download" })
        {
            card.Get<IWidget>(unused)?.Call("SetVisibility", (int)WidgetVisibility.Collapsed);
        }

        var picture = card.Get<IWidget>("Img_Icon") ?? throw new InvalidOperationException("The card has no Img_Icon.");
        var time = Stopwatch.StartNew();
        var isLoaded = picture.SetImage(image, matchSize);
        time.Stop();
        if (isLoaded)
        {
            picture.Call("SetColorAndOpacity", White); // the card tints it dark until it has a picture
        }

        check($"SetImage {image} gives {shouldLoad}", isLoaded == shouldLoad);
        log.Info($"Image test: {name}, {time.Elapsed.TotalMilliseconds:0.00} ms.");
        SetText(card, "TB_Name", name);
        SetText(card, "TB_Description", expected);
        SetText(card, "TB_Info", $"{(isLoaded ? "loaded" : "not loaded")} | {time.Elapsed.TotalMilliseconds:0.00} ms");
    }

    private static void SetText(IWidget card, string block, string text) => card.Get<IWidget>(block)?.Call("SetRawText", text, false);
}
