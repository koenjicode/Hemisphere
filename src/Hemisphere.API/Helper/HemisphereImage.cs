namespace Hemisphere.Helper;

/// <summary>A picture to show in a widget with <see cref="Plugin.Services.IWidget.SetImage"/>: a file of the plugin, or a texture
/// of the game.</summary>
/// <remarks>This only says which picture. It is loaded each time a widget is given it.</remarks>
/// <example><code>
/// screen.Widget.FindPart("Img_Trophy")?.SetImage(HemisphereImage.File("images/trophy.png"));
/// </code></example>
public sealed class HemisphereImage
{
    private HemisphereImage(string path, bool isGame)
    {
        Path = path;
        IsGame = isGame;
    }

    /// <summary>Where the picture is: a file's path as it was given to <see cref="File"/>, or a texture's in the game.</summary>
    public string Path { get; }

    /// <summary>Whether <see cref="Path"/> is a texture in the game, not a file.</summary>
    public bool IsGame { get; }

    /// <summary>A PNG on disk.</summary>
    /// <param name="path">Its path in the plugin's folder, such as <c>images/trophy.png</c>, or a full path. The plugin SDK copies
    /// the <c>images</c> folder of a project there on each build.</param>
    /// <remarks>The game makes no smaller versions of it, so save it close to the size it is shown at: a large picture shown
    /// small looks rough.</remarks>
    public static HemisphereImage File(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new HemisphereImage(path, isGame: false);
    }

    /// <summary>A texture of the game, or of a pak in its <c>Paks/Mods</c> folder.</summary>
    /// <param name="path">Its path, such as
    /// <c>/Game/UI/Widget/Elements/Texture/T_UI_Icon_Clock_S.T_UI_Icon_Clock_S</c>.</param>
    public static HemisphereImage Game(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new HemisphereImage(path, isGame: true);
    }

    /// <summary>The path, for logs.</summary>
    public override string ToString() => Path;
}
