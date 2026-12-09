using System.Runtime.InteropServices;

namespace Hemisphere.Host.Interop;

/// <summary>Mirror of <c>Hemisphere::DotNetHost::BootstrapArgs</c> in native/Bootstrap/src/DotNetHost.h.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct BootstrapArgs
{
    public int StructSize;
    public nint GameModuleBase;
    public ulong GameModuleSize;
    public char* HemisphereDirectory;
    /// <summary>CONOUT$ handle of the live log console, owned by the bootstrap; 0 when there is none.</summary>
    public nint ConsoleOutput;
}
