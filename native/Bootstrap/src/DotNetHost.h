#pragma once

#include <filesystem>

namespace Hemisphere::DotNetHost
{
    // Arguments handed to the managed entry point. Keep in sync with
    // src/Hemisphere.Host/Interop/BootstrapArgs.cs.
    struct BootstrapArgs
    {
        int structSize;
        void* gameModuleBase;
        unsigned long long gameModuleSize;
        const wchar_t* hemisphereDirectory;
        void* consoleOutput; // CONOUT$ handle of the live log console, or null when there is none
    };

    // Starts the .NET runtime from <hemisphereDir>/Hemisphere.Host.runtimeconfig.json and calls
    // Hemisphere.Host.EntryPoint.Initialize. Returns true when the managed host reported success.
    bool Start(const std::filesystem::path& hemisphereDir, const BootstrapArgs& args);
}
