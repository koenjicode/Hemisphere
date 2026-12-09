#pragma once

#include <string_view>

namespace Hemisphere::Console
{
    // Opens a console window for live logs. The window cannot close the game: its close button is removed,
    // Ctrl+C/Ctrl+Break are ignored, and QuickEdit is off so selecting text cannot freeze a thread that logs.
    // Returns false if the process already has a console or one could not be created.
    bool Open();

    bool IsOpen();

    // The console's output buffer (CONOUT$), or null. Owned by Console; valid for the life of the process.
    void* OutputHandle();

    // Writes text as-is (may contain ANSI colour sequences). No-op when the console is not open.
    void Write(std::wstring_view text);
}
