using System.Diagnostics;
using Hemisphere.Host.Logging;
using Reloaded.Memory.Buffers;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Reserves the memory Reloaded.Hooks copies each hooked function's first instructions into, close enough to the
/// game that those instructions can still reach any address inside it.
/// </summary>
/// <remarks>
/// Reloaded.Hooks only asks for a buffer within 2GB of the hooked function, and takes the first one it finds in
/// that range. A buffer near the far edge of the range is too far from the game's globals: when the copied code
/// reads one relative to its own address (as ShouldHideButtonHelp's <c>mov rcx, [rip+x]</c> does), the copy
/// cannot be encoded and the hook throws "IP relative memory operand is too far away". Whether that happens
/// depended on where the first buffer landed on each launch. Creating one large buffer that is within reach of
/// the whole image before any hook exists makes every later hook find and use this one.
/// </remarks>
internal static class NearHookBuffer
{
    /// <summary>Room for every hook's copied instructions; each takes well under 100 bytes.</summary>
    private const int Size = 0x100000;

    /// <summary>The longest distance a rel32 operand can cover, less room for the buffer itself and the copied
    /// code.</summary>
    private const long Reach = int.MaxValue - (Size * 2L);

    /// <summary>Call once, before the first hook is created.</summary>
    public static void Reserve(nint moduleBase, nint moduleSize)
    {
        // Every address in [min, max] is within Reach of both ends of the image, and so of every byte in it.
        var min = (nuint)Math.Max((long)moduleBase + moduleSize - Reach, 0x10000);
        var max = (nuint)((long)moduleBase + Reach);
        try
        {
            var helper = new MemoryBufferHelper(Process.GetCurrentProcess());
            var buffer = helper.CreateMemoryBuffer(Size, min, max);
            Logger.Info($"Hook buffer reserved at 0x{(nuint)buffer.Properties.DataPointer:X} (game image 0x{moduleBase:X}).");
        }
        catch (Exception ex)
        {
            Logger.Warning($"Could not reserve a hook buffer near the game: {ex.Message} Hooks on functions that read "
                + "memory relative to their own address may fail.");
        }
    }
}
