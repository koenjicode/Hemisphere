using PolarisStructs.Unreal.Core;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>What the game's movie player is doing: CRI's player status.</summary>
internal enum VideoStatus
{
    Stopped = 0,
    Ready = 4,
    Playing = 5,
    Ended = 6,
    Failed = 7,
}

/// <summary>
/// One video on the game's movie player (<c>PolarisMoviePlayer</c>), full screen in the widget story mode uses.
/// <para>
/// The game plays a movie texture whose source is one of its own movie assets. This makes both itself: a <c>FileManaMovie</c>
/// takes any file on the disk. The other way is the game's own for videos in memory (<see cref="PlayFromMemory"/>).
/// The player decodes to three textures, which a material of the player turns into the picture.
/// </para>
/// Engine tick only, not inside a screen's fiber.
/// </summary>
internal sealed unsafe class VideoPlayer : IDisposable
{
    private const string WidgetPath = "/Game/UI/Widget/MoviePlayer/WBP_UI_StoryMoviePlayer.WBP_UI_StoryMoviePlayer_C";
    private const int ZOrder = 0x70; // over what the last screen left behind, under the pause menu (0x80)
    private const byte Visible = 0;
    private const byte VisibleNotHittable = 4;

    private static readonly string[] s_planes = ["Texture Y", "Texture U", "Texture V", "Texture A"];

    private readonly UObject* _gameInstance;
    private readonly UObject* _player;
    private readonly int _playerIndex;
    private UObject* _widget;
    private int _widgetIndex;

    public VideoPlayer()
    {
        if (!WidgetHost.IsAvailable)
        {
            throw new InvalidOperationException("Videos are not available on this game version.");
        }

        _gameInstance = WidgetHost.FindObject("PolarisGameInstance", isClassName: true);
        _player = _gameInstance == null ? null : (UObject*)(nint)UnrealReflection.Call(_gameInstance, "GetMoviePlayer", [], typeof(nint))!;
        if (_player == null)
        {
            throw new InvalidOperationException("The game's movie player was not found.");
        }

        _playerIndex = _player->InternalIndex;
    }

    public VideoStatus Status => IsPlayerAlive ? (VideoStatus)CallNumber("GetCriStatus") : VideoStatus.Failed;

    /// <summary>The first picture is there, so <see cref="Show"/> can be called.</summary>
    public bool IsReady => Status == VideoStatus.Playing && UnrealReflection.GetObjects(Texture, "ComponentTextures").Count >= 3;

    /// <summary>The last picture has been reached. The status can stay at playing then.</summary>
    public bool IsAtEnd
    {
        get
        {
            var total = CallNumber("GetMovieTotalFrame");
            return total > 0 && CallNumber("GetMovieFrame") >= total - 1;
        }
    }

    private bool IsPlayerAlive => WidgetHost.IsAlive(_player, _playerIndex);

    private UObject* Texture => (UObject*)(nint)UnrealReflection.Get(_player, "player_texture_", typeof(nint))!;

    /// <summary>Starts playing a file. The player opens it over the next ticks.</summary>
    /// <param name="path">The full path.</param>
    /// <param name="volume">0 to 1.</param>
    public void PlayFile(string path, float volume)
    {
        // All in one tick: nothing refers to the new objects until the player has the texture.
        var movie = Spawn("/Script/CriWareRuntime.FileManaMovie");
        UnrealReflection.Call(movie, "SetFilePath", [path], null);
        var texture = Spawn("/Script/CriWareRuntime.ManaTexture");
        UnrealReflection.Call(texture, "SetMovieSource", [(nint)movie], null);
        UnrealReflection.Call(_player, "PlayStream", [(nint)texture, true, false, volume], null);
    }

    /// <summary>Starts playing a file's contents. The player makes a copy.</summary>
    public void PlayFromMemory(byte[] data, float volume)
    {
        fixed (byte* bytes = data)
        {
            var array = new TArray<byte> { Data = bytes, Num = data.Length, Max = data.Length };
            UnrealReflection.Call(_player, "PlayMemory",
                [new ReadOnlySpan<byte>(&array, sizeof(TArray<byte>)).ToArray(), true, false, volume], null);
        }
    }

    public void Pause(bool isPaused)
    {
        if (IsPlayerAlive)
        {
            UnrealReflection.Call(_player, "Pause", [isPaused], null);
        }
    }

    public void Stop()
    {
        if (IsPlayerAlive)
        {
            UnrealReflection.Call(_player, "Stop", [], null);
        }
    }

    /// <summary>Puts the picture on the screen, once <see cref="IsReady"/>. Again after another start, which makes new
    /// textures.</summary>
    public void Show()
    {
        var library = Require(WidgetHost.FindObject("Default__KismetMaterialLibrary"), "material library");
        var parent = Require((UObject*)(nint)UnrealReflection.Get(_player, "material_opaque_", typeof(nint))!, "movie material");
        var material = Require((UObject*)(nint)UnrealReflection.Call(library, "CreateDynamicMaterialInstance",
            [(nint)_gameInstance, (nint)parent], typeof(nint))!, "movie material instance");
        var planes = UnrealReflection.GetObjects(Texture, "ComponentTextures");
        for (var i = 0; i < Math.Min(planes.Count, s_planes.Length); i++)
        {
            UnrealReflection.Call(material, "SetTextureParameterValue", [s_planes[i], planes[i]], null);
        }

        if (_widget == null)
        {
            _widget = WidgetHost.Create(Require(WidgetHost.LoadClass(WidgetPath), "movie widget"), ZOrder);
            _widgetIndex = _widget->InternalIndex;
        }

        var image = Require((UObject*)(nint)UnrealReflection.Call(_widget, "GetImage", [], typeof(nint))!, "movie widget's image");
        UnrealReflection.Call(image, "SetBrushFromMaterial", [(nint)material], null);
        UnrealReflection.Call(image, "SetVisibility", [Visible], null);
        UnrealReflection.Call(_widget, "SetVisibility", [VisibleNotHittable], null);
    }

    /// <summary>Stops the video and takes it off the screen.</summary>
    public void Dispose()
    {
        try
        {
            Stop();
        }
        finally
        {
            if (_widget != null && WidgetHost.IsAlive(_widget, _widgetIndex))
            {
                WidgetHost.Remove(_widget);
            }

            _widget = null;
        }
    }

    private int CallNumber(string function) => (int)UnrealReflection.Call(_player, function, [], typeof(int))!;

    private UObject* Spawn(string classPath)
    {
        var library = Require(WidgetHost.FindObject("Default__GameplayStatics"), "GameplayStatics");
        var type = Require(FUObjectArray.Instance()->FindObject(classPath), classPath);
        return Require((UObject*)(nint)UnrealReflection.Call(library, "SpawnObject", [(nint)type, (nint)_gameInstance], typeof(nint))!,
            $"new {type->GetName()}");
    }

    private static UObject* Require(UObject* found, string what) =>
        found != null ? found : throw new InvalidOperationException($"The game's {what} is missing.");
}
