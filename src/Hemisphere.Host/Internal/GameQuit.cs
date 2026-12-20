using System.Runtime.InteropServices;
using Hemisphere.Host.Logging;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Internal;

/// <summary>Quits the game through Unreal's <c>UKismetSystemLibrary::QuitGame</c>, the Blueprint Quit Game node.</summary>
internal static unsafe class GameQuit
{
    /// <summary>Asks the engine to quit. Game thread only.</summary>
    /// <returns>False when the library or a player controller could not be found; nothing happens then.</returns>
    public static bool Quit(PluginLog log)
    {
        var objects = FUObjectArray.Instance();
        var library = objects->FindObject("/Script/Engine.Default__KismetSystemLibrary");
        var player = objects->FindFirstOf("PlayerController");
        var function = library == null ? null : library->FindFunction("QuitGame");
        if (function == null || player == null)
        {
            log.Warning($"Could not quit the game: {(function == null ? "no QuitGame function" : "no player controller")} was found.");
            return false;
        }

        var parameters = new QuitGameParams { WorldContextObject = player, SpecificPlayer = player, QuitPreference = 0 };
        library->ProcessEvent(function, &parameters);
        return true;
    }

    // UKismetSystemLibrary::QuitGame(UObject* WorldContextObject, APlayerController* SpecificPlayer,
    // TEnumAsByte<EQuitPreference::Type> QuitPreference, bool bIgnorePlatformRestrictions); QuitPreference 0 is Quit.
    [StructLayout(LayoutKind.Explicit, Size = 0x18)]
    private struct QuitGameParams
    {
        [FieldOffset(0x00)] public UObject* WorldContextObject;
        [FieldOffset(0x08)] public UObject* SpecificPlayer;
        [FieldOffset(0x10)] public byte QuitPreference;
        [FieldOffset(0x11)] public bool IgnorePlatformRestrictions;
    }
}
