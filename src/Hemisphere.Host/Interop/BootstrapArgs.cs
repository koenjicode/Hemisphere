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
    /// <summary>Write end of the pipe to HemisphereConsole.exe, owned by the bootstrap; 0 when there is no console.</summary>
    public nint ConsoleOutput;
}
