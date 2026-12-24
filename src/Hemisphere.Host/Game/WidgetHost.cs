using System.Runtime.InteropServices;
using PolarisStructs.Tekken.Ui;
using PolarisStructs.Unreal.Core;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Loads widget classes and puts widgets on the screen and takes them away, the way the game's own screens do it (+5F0B360),
/// through the engine's Blueprint libraries. For plugin screens.
/// Game thread only, and not inside a screen's fiber: loading needs the main stack.
/// </summary>
internal static unsafe class WidgetHost
{
    private static UObject* s_systemLibrary;     // class default objects: they stay for as long as the game runs
    private static UObject* s_widgetLibrary;
    private static UObject* s_renderingLibrary;
    private static UObject* s_gameInstance;     // checked before use: finding it looks through every object
    private static int s_gameInstanceIndex;

    public static bool IsAvailable =>
        FUObjectArray.Addresses.Instance.Value != 0 && FName.Addresses.Ctor.Value != 0
        && UClass.Addresses.FindFunctionByName.Value != 0 && FNamePool.Addresses.Instance.Value != 0;

    /// <summary>Loads a widget class by path, such as <c>/Game/UI/Widget/JukeBox/WBP_UI_JukeBox.WBP_UI_JukeBox_C</c>.</summary>
    /// <returns>The class, or null when there is none at that path.</returns>
    public static UObject* LoadClass(string path) => LoadAsset(path, isClass: true);

    /// <summary>Loads an asset, such as a texture, by path, or returns the one that is already loaded.</summary>
    public static UObject* LoadAsset(string path, bool isClass)
    {
        s_systemLibrary = s_systemLibrary != null ? s_systemLibrary : FindObject("Default__KismetSystemLibrary");
        if (s_systemLibrary == null)
        {
            throw new InvalidOperationException("The game's KismetSystemLibrary was not found.");
        }

        var chars = Marshal.StringToHGlobalUni(path);
        try
        {
            var make = new MakePathParams
            {
                PathString = new FString { Chars = new TArray<char> { Data = (char*)chars, Num = path.Length + 1, Max = path.Length + 1 } },
            };
            Call(s_systemLibrary, isClass ? "MakeSoftClassPath" : "MakeSoftObjectPath", &make);
            var convert = new ConvertPathParams { Path = make.ReturnValue };
            Call(s_systemLibrary, isClass ? "Conv_SoftClassPathToSoftClassRef" : "Conv_SoftObjPathToSoftObjRef", &convert);
            var load = new LoadAssetParams { Asset = convert.ReturnValue };
            Call(s_systemLibrary, isClass ? "LoadClassAsset_Blocking" : "LoadAsset_Blocking", &load);
            return load.ReturnValue;
        }
        finally
        {
            Marshal.FreeHGlobal(chars);
        }
    }

    /// <summary>Creates a widget of a loaded class and adds it to the screen.</summary>
    /// <param name="type">The class, from <see cref="LoadClass"/>.</param>
    /// <param name="zOrder">Higher is on top. The game uses 255 for screens that cover others.</param>
    public static UObject* Create(UObject* type, int zOrder)
    {
        var widget = Create(type);
        Call(widget, "AddToViewport", &zOrder);
        if (widget->IsA("PolarisUserWidget"))
        {
            // As the game sets them for the widgets it adds to the viewport itself.
            ((PolarisUserWidget*)widget)->IsInActor = false;
            ((PolarisUserWidget*)widget)->IsManaged = true;
        }

        return widget;
    }

    /// <summary>Creates a widget of a loaded class, on no screen. Nothing keeps it alive until it is added to one.</summary>
    /// <param name="type">The class, from <see cref="LoadClass"/>.</param>
    public static UObject* Create(UObject* type)
    {
        var gameInstance = FindGameInstance();
        s_widgetLibrary = s_widgetLibrary != null ? s_widgetLibrary : FindObject("Default__WidgetBlueprintLibrary");
        if (gameInstance == null || s_widgetLibrary == null)
        {
            throw new InvalidOperationException($"Widgets can't be created now (game instance {(gameInstance == null ? "missing" : "found")}, "
                + $"widget library {(s_widgetLibrary == null ? "missing" : "found")}).");
        }

        var create = new CreateParams { WorldContextObject = gameInstance, WidgetType = type };
        Call(s_widgetLibrary, "Create", &create);
        var widget = create.ReturnValue;
        if (widget == null)
        {
            throw new InvalidOperationException($"The game could not create a '{type->GetName()}'.");
        }

        return widget;
    }

    /// <summary>Makes a texture of a picture file on disk, such as a PNG.</summary>
    /// <returns>The texture, or 0 when the file is no picture the game can read. The game deletes it unless something uses it by
    /// the end of the frame.</returns>
    public static nint LoadImage(string path)
    {
        s_renderingLibrary = s_renderingLibrary != null ? s_renderingLibrary : FindObject("Default__KismetRenderingLibrary");
        var gameInstance = FindGameInstance();
        if (s_renderingLibrary == null || gameInstance == null)
        {
            throw new InvalidOperationException("The game can't load pictures now.");
        }

        return UnrealReflection.Call(s_renderingLibrary, "ImportFileAsTexture2D", [(nint)gameInstance, path], typeof(nint)) is nint texture
            ? texture : 0;
    }

    private static UObject* FindGameInstance()
    {
        if (s_gameInstance == null || !IsAlive(s_gameInstance, s_gameInstanceIndex))
        {
            s_gameInstance = FindObject("PolarisGameInstance", isClassName: true);
            s_gameInstanceIndex = s_gameInstance == null ? 0 : s_gameInstance->InternalIndex;
        }

        return s_gameInstance;
    }

    /// <summary>Takes a widget off the screen for good, the game's way for its own widgets.</summary>
    public static void Remove(UObject* widget)
    {
        if (widget->IsA("PolarisUserWidget") && PolarisUserWidget.Addresses.Remove.Value != 0)
        {
            ((PolarisUserWidget*)widget)->Remove();
        }
        else
        {
            Call(widget, "RemoveFromParent", null);
        }
    }

    /// <summary>The widget's animation with this name in its Blueprint, or 0. Every animation has a variable of its name.</summary>
    public static nint FindAnimation(UObject* widget, string name)
    {
        var animation = UnrealReflection.FindObjectVariable(widget, name);
        return animation != 0 && ((UObject*)animation)->IsA("WidgetAnimation") ? animation : 0;
    }

    /// <summary>Plays an animation from <see cref="FindAnimation"/> once, forward or from its end to its
    /// start.</summary>
    public static void PlayAnimation(UObject* widget, nint animation, bool isReversed = false) =>
        UnrealReflection.Call(widget, "PlayAnimation", [animation, 0f, 1, isReversed ? 1 : 0, 1f], null); // start time, loops, play mode, speed

    public static bool IsPlaying(UObject* widget, nint animation) =>
        UnrealReflection.Call(widget, "IsAnimationPlaying", [animation], typeof(bool)) is true;

    /// <summary>Whether the object at <paramref name="index"/> is still <paramref name="widget"/>.</summary>
    public static bool IsAlive(UObject* widget, int index) => FUObjectArray.Instance()->GetObject(index) == widget;

    /// <summary>The first live object with this name, or the first one of the class with this name.</summary>
    public static UObject* FindObject(string name, bool isClassName = false)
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

    private static void Call(UObject* target, string function, void* parameters)
    {
        var found = target == null ? null : target->FindFunction(function);
        if (found == null)
        {
            throw new InvalidOperationException($"The game has no '{function}' to call.");
        }

        target->ProcessEvent(found, parameters);
    }

    // Parameter blocks, as in the game's reflection data.
    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    private struct CreateParams
    {
        [FieldOffset(0x0)] public UObject* WorldContextObject;
        [FieldOffset(0x8)] public UObject* WidgetType;
        [FieldOffset(0x10)] public UObject* OwningPlayer;
        [FieldOffset(0x18)] public UObject* ReturnValue;
    }

    [System.Runtime.CompilerServices.InlineArray(4)]
    private struct SoftPath
    {
        private ulong _value;
    }

    [System.Runtime.CompilerServices.InlineArray(6)]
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
