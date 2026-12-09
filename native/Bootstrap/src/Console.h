#pragma once

#include <string_view>

namespace Hemisphere::Console
{
    // Opens a console window for the game process, titled "Hemisphere Console Log (<version> - <build>)".
    // It belongs to the game, so it shares the game's taskbar button. Closing it ends the game: Windows does not
    // let a process refuse that, so the close button is removed where the console host allows it.
    bool Open();

    bool IsOpen();

    // CONOUT$ handle, or null. Owned by Console; valid for the life of the process.
    void* OutputHandle();

    // Writes text (may contain ANSI colour sequences). No-op when the console is not open.
    void Write(std::wstring_view text);
}
