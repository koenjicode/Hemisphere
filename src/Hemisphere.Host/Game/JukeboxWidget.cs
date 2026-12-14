using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hemisphere.Data;
using PolarisStructs.Tekken.Data;
using PolarisStructs.Tekken.Ui;
using PolarisStructs.Unreal.Core;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// The widget of the game's Jukebox screen, <c>WBP_UI_JukeBox</c>, with only its song window in use. It is a Blueprint: it is
/// created, filled and animated by calling its functions by name, in the order the game's own screen uses (+5ECE5F0).
/// The widget reports mouse clicks through callbacks, which are left empty here; it checks for that.
/// Game thread only, and not inside a screen's fiber: loading the widget's assets needs the main stack.
/// </summary>
internal sealed unsafe class JukeboxWidget
{
    private const string WidgetClass = "/Game/UI/Widget/JukeBox/WBP_UI_JukeBox.WBP_UI_JukeBox_C";
    private const string LogoFolder = "/Game/UI/Rep_Texture/JB_Logo/";
    private const byte SelfHitTestInvisible = 4; // ESlateVisibility: shown, but the mouse goes through it
    private const byte SongListMode = 3;         // EPolarisUMGJukeBoxMode::MYLIST_BGM
    private const int ZOrder = 0x100;            // as the game does for screens that cover others

    private readonly PolarisUserWidget* _widget;
    private readonly int _objectIndex;

    private JukeboxWidget(PolarisUserWidget* widget)
    {
        _widget = widget;
        _objectIndex = ((UObject*)widget)->InternalIndex;
    }

    /// <summary>False once the game has deleted the widget, as it does when a level is unloaded.</summary>
    public bool IsAlive => FUObjectArray.Instance()->GetObject(_objectIndex) == (UObject*)_widget;

    public bool IsOpen => CallBool("HasFinishedAnimMyListBGMWindowIn");

    public bool IsClosed => CallBool("HasFinishedAnimMyListBGMWindowOut");

    public static bool IsAvailable =>
        FUObjectArray.Addresses.Instance.Value != 0 && FName.Addresses.Ctor.Value != 0
        && UClass.Addresses.FindFunctionByName.Value != 0 && FNamePool.Addresses.Instance.Value != 0;

    /// <summary>Loads the widget and adds it to the screen, with everything in it still hidden.</summary>
    public static JukeboxWidget Create()
    {
        var type = LoadAsset(WidgetClass, isClass: true);
        var gameInstance = Find("PolarisGameInstance", isClassName: true);
        if (type == null || gameInstance == null)
        {
            throw new InvalidOperationException($"The Jukebox could not be loaded (widget {(type == null ? "missing" : "found")}, "
                + $"game instance {(gameInstance == null ? "missing" : "found")}).");
        }

        var create = new CreateParams { WorldContextObject = gameInstance, WidgetType = type };
        Call(Find("Default__WidgetBlueprintLibrary"), "Create", &create);
        var widget = (PolarisUserWidget*)create.ReturnValue;
        if (widget == null)
        {
            throw new InvalidOperationException("The game could not create the Jukebox's widget.");
        }

        var zOrder = ZOrder;
        Call((UObject*)widget, "AddToViewport", &zOrder);
        widget->IsInActor = false;
        widget->IsManaged = true;

        var result = new JukeboxWidget(widget);
        var visibility = SelfHitTestInvisible;
        result.Call("SetVisibility", &visibility);
        result.CallWithBool("SetInputEnable", false);
        return result;
    }

    /// <summary>Takes the widget off the screen.</summary>
    public void Remove()
    {
        if (!IsAlive)
        {
            return;
        }

        if (PolarisUserWidget.Addresses.Remove.Value != 0)
        {
            _widget->Remove();
        }
        else
        {
            Call("RemoveFromParent", null);
        }
    }

    /// <summary>Fills the series tabs.</summary>
    public void SetSeries(IReadOnlyList<SongSeries> series)
    {
        using var strings = new Strings();
        var tabs = new JukeBoxSeriesTab[series.Count];
        for (var i = 0; i < tabs.Length; i++)
        {
            tabs[i] = Tab(i, series[i], strings);
        }

        fixed (JukeBoxSeriesTab* data = tabs)
        {
            var infos = new TArray<JukeBoxSeriesTab> { Data = data, Num = tabs.Length, Max = tabs.Length };
            Call("SetupBGMSeriesTab", &infos);
        }
    }

    /// <summary>Shows the songs of a series.</summary>
    public void ShowSongs(int tab, SongSeries series, IReadOnlyList<Song> songs, Song? playing)
    {
        Call("SelectSeriesTab", &tab);

        using var strings = new Strings();
        var rows = new JukeBoxBgm[songs.Count];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = Row(i, songs[i], playing, strings);
        }

        fixed (JukeBoxBgm* data = rows)
        {
            var list = new SetupBgmListParams
            {
                Series = Tab(tab, series, strings),
                Infos = new TArray<JukeBoxBgm> { Data = data, Num = rows.Length, Max = rows.Length },
            };
            Call("SetupBGMList", &list);
        }
    }

    /// <summary>Updates the marks of one song.</summary>
    public void UpdateSong(int index, Song song, Song? playing)
    {
        using var strings = new Strings();
        var row = Row(index, song, playing, strings);
        Call("ApplyBGM", &row);
    }

    /// <summary>Moves the cursor.</summary>
    /// <param name="index">The song in the list.</param>
    /// <param name="isFirst">Goes there at once, as after the list was filled.</param>
    public void SelectSong(int index, bool isFirst)
    {
        var select = new SelectBgmParams { Index = index, Force = isFirst };
        Call("SelectBGM", &select);
    }

    /// <summary>Plays the animation of a song being chosen.</summary>
    public void ChooseSong(int index) => Call("DecideBGM", &index);

    /// <summary>Starts the animation that opens or closes the window.</summary>
    public void Open(bool isOpen) => CallWithBool("RequestAnimMyListBGMWindowIO", isOpen);

    public void SetSongListMode()
    {
        var mode = SongListMode;
        Call("SetMode", &mode);
    }

    private static JukeBoxBgm Row(int index, Song song, Song? playing, Strings strings) => new()
    {
        Index = index,
        BgmId = song.Id,
        BgmTextId = strings.Add(song.NameTextId),
        Playing = song == playing,
        Unlocked = song.IsUnlocked,
    };

    // The logo is looked up each time: nothing keeps it loaded while its tab is not on screen.
    private static JukeBoxSeriesTab Tab(int index, SongSeries series, Strings strings) => new()
    {
        Index = index,
        Thumbnail = LoadAsset($"{LogoFolder}{series.LogoTexture}.{series.LogoTexture}", isClass: false),
        TextId = strings.Add(series.NameTextId),
    };

    private void Call(string function, void* parameters) => Call((UObject*)_widget, function, parameters);

    private void CallWithBool(string function, bool value) => Call(function, &value);

    private bool CallBool(string function)
    {
        var value = false;
        Call(function, &value);
        return value;
    }

    private static void Call(UObject* target, string function, void* parameters)
    {
        var found = target == null ? null : target->FindFunction(function);
        if (found == null)
        {
            throw new InvalidOperationException($"The game has no '{function}' to call.");
        }

        target->ProcessEvent(found, parameters);
    }

    /// <summary>The first live object with this name, or the first one of the class with this name.</summary>
    private static UObject* Find(string name, bool isClassName = false)
    {
        var wanted = FName.FromString(name);
        var objects = FUObjectArray.Instance();
        for (int i = 0, count = objects->Count; i < count; i++)
        {
            var candidate = objects->GetObject(i);
            if (candidate == null)
            {
                continue;
            }

            if (!isClassName)
            {
                if (candidate->NamePrivate == wanted)
                {
                    return candidate;
                }

                continue;
            }

            for (var type = (UStruct*)candidate->ClassPrivate; type != null && !candidate->IsDefaultObject; type = type->SuperStruct)
            {
                if (((UObject*)type)->NamePrivate == wanted)
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static UObject* s_library; // a class default object: it stays for as long as the game runs

    /// <summary>Loads an asset through the engine's Blueprint library, or returns the one that is already loaded.</summary>
    private static UObject* LoadAsset(string path, bool isClass)
    {
        if (s_library == null)
        {
            s_library = Find("Default__KismetSystemLibrary");
        }

        using var strings = new Strings();
        var make = new MakePathParams { PathString = strings.Add(path) };
        Call(s_library, isClass ? "MakeSoftClassPath" : "MakeSoftObjectPath", &make);
        var convert = new ConvertPathParams { Path = make.ReturnValue };
        Call(s_library, isClass ? "Conv_SoftClassPathToSoftClassRef" : "Conv_SoftObjPathToSoftObjRef", &convert);
        var load = new LoadAssetParams { Asset = convert.ReturnValue };
        Call(s_library, isClass ? "LoadClassAsset_Blocking" : "LoadAsset_Blocking", &load);
        return load.ReturnValue;
    }

    /// <summary>Unreal strings for the length of one call. The functions copy what they keep.</summary>
    private sealed class Strings : IDisposable
    {
        private readonly List<nint> _texts = [];

        public FString Add(string text)
        {
            var address = Marshal.StringToHGlobalUni(text);
            _texts.Add(address);
            return new FString { Chars = new TArray<char> { Data = (char*)address, Num = text.Length + 1, Max = text.Length + 1 } };
        }

        public void Dispose() => _texts.ForEach(Marshal.FreeHGlobal);
    }

    // Parameter blocks, as in the game's reflection data.
    [StructLayout(LayoutKind.Explicit, Size = 0x38)]
    private struct SetupBgmListParams
    {
        [FieldOffset(0x0)] public JukeBoxSeriesTab Series;
        [FieldOffset(0x28)] public TArray<JukeBoxBgm> Infos;
    }

    [StructLayout(LayoutKind.Explicit, Size = 0x8)]
    private struct SelectBgmParams
    {
        [FieldOffset(0x0)] public int Index;
        [FieldOffset(0x4)] public bool Force;
    }

    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    private struct CreateParams
    {
        [FieldOffset(0x0)] public UObject* WorldContextObject;
        [FieldOffset(0x8)] public UObject* WidgetType;
        [FieldOffset(0x10)] public UObject* OwningPlayer;
        [FieldOffset(0x18)] public UObject* ReturnValue;
    }

    [InlineArray(4)]
    private struct SoftPath
    {
        private ulong _value;
    }

    [InlineArray(6)]
    private struct SoftReference
    {
        private ulong _value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MakePathParams
    {
        public FString PathString;
        public SoftPath ReturnValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ConvertPathParams
    {
        public SoftPath Path;
        public SoftReference ReturnValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LoadAssetParams
    {
        public SoftReference Asset;
        public UObject* ReturnValue;
    }
}
