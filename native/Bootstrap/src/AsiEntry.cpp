// Ultimate ASI Loader entry. This is the only file that knows how Hemisphere gets loaded: when the Polaris
// Mod Loader takes over, replace this file and keep calling Hemisphere::Run.

#include "Bootstrap.h"

namespace
{
    DWORD WINAPI BootstrapThread(LPVOID parameter)
    {
        return Hemisphere::Run(static_cast<HMODULE>(parameter));
    }
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(module);

        // Starting the CLR under the loader lock deadlocks, so do the work on our own thread.
        // FEngineLoop::Init runs seconds later, so the frame hooks are in place well before the first tick.
        HANDLE thread = CreateThread(nullptr, 0, BootstrapThread, module, 0, nullptr);
        if (thread != nullptr)
        {
            CloseHandle(thread);
        }
    }
    return TRUE;
}
