#pragma once

#include <filesystem>
#include <string_view>

namespace Hemisphere::Console
{
    // Starts HemisphereConsole.exe (from hemisphereDir) in its own window and connects a pipe to it.
    // The window is a separate process, so closing it never closes the game; logging then simply stops.
    // Returns false if the viewer could not be started.
    bool Open(const std::filesystem::path& hemisphereDir);

    bool IsOpen();

    // Write end of the pipe, or null. Owned by Console; valid for the life of the process.
    void* OutputHandle();

    // Writes text (may contain ANSI colour sequences) as UTF-8. No-op when the viewer is not running.
    void Write(std::wstring_view text);
}
