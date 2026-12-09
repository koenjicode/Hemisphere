// HemisphereConsole.exe: the live log window. The bootstrap starts it in its own console and writes UTF-8 log text
// (with ANSI colours) into its stdin through a pipe. Because the window belongs to this process and not to the
// game, closing it only ends the viewer; the game sees a broken pipe and stops sending logs.
//
// Usage: HemisphereConsole.exe "<window title>"

#include <Windows.h>

#include <string>

namespace
{
    void WriteText(HANDLE out, const char* text, DWORD size)
    {
        DWORD written = 0;
        WriteFile(out, text, size, &written, nullptr);
    }

    void WriteText(HANDLE out, const std::string& text)
    {
        WriteText(out, text.data(), static_cast<DWORD>(text.size()));
    }
}

int wmain(int argc, wchar_t** argv)
{
    SetConsoleTitleW(argc > 1 ? argv[1] : L"Hemisphere Console Log");
    SetConsoleOutputCP(CP_UTF8);

    HANDLE out = GetStdHandle(STD_OUTPUT_HANDLE);
    DWORD mode = 0;
    if (GetConsoleMode(out, &mode))
    {
        SetConsoleMode(out, mode | ENABLE_VIRTUAL_TERMINAL_PROCESSING | ENABLE_PROCESSED_OUTPUT);
    }

    HANDLE in = GetStdHandle(STD_INPUT_HANDLE);
    char buffer[16 * 1024];
    for (;;)
    {
        DWORD read = 0;
        if (!ReadFile(in, buffer, sizeof(buffer), &read, nullptr) || read == 0)
        {
            break; // the game closed its end: it exited or crashed
        }
        WriteText(out, buffer, read);
    }

    // Keep the window open so the last lines (a crash, for example) can still be read.
    WriteText(out, std::string("\n\x1b[93mThe game has exited. Press any key to close this window.\x1b[0m\n"));
    HANDLE console = CreateFileW(L"CONIN$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                 nullptr, OPEN_EXISTING, 0, nullptr);
    if (console != INVALID_HANDLE_VALUE)
    {
        FlushConsoleInputBuffer(console);
        INPUT_RECORD record{};
        DWORD count = 0;
        while (ReadConsoleInputW(console, &record, 1, &count))
        {
            if (record.EventType == KEY_EVENT && record.Event.KeyEvent.bKeyDown)
            {
                break;
            }
        }
        CloseHandle(console);
    }
    return 0;
}
