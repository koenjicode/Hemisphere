#pragma once

#include <Windows.h>

namespace Hemisphere
{
    // Loader-agnostic start-up: whatever loads Hemisphere.asi (Ultimate ASI Loader today, Polaris Mod
    // Loader later) only has to call this once, off the loader lock, with the bootstrap module handle.
    // Finds the Hemisphere folder next to the module, starts .NET and hands control to Hemisphere.Host.
    DWORD Run(HMODULE self);
}
