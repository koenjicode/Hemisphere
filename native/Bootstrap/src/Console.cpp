#include "Console.h"
#include "Version.h"

#include <Windows.h>

#include <atomic>

namespace
{
    std::atomic<HANDLE> g_output = nullptr;

    BOOL WINAPI IgnoreCtrl(DWORD type)
    {
        // Swallow Ctrl+C and Ctrl+Break so they do not terminate the game. Close/logoff/shutdown fall through.
        return type == CTRL_C_EVENT || type == CTRL_BREAK_EVENT;
    }
}

namespace Hemisphere::Console
{
    bool Open()
    {
        if (g_output.load() != nullptr)
        {
            return true;
        }

        if (!AllocConsole())
        {
            return false;
        }

        SetConsoleTitleW(L"Hemisphere Console Log (" HEMISPHERE_VERSION_W L" - " HEMISPHERE_BUILD_ID_W L")");
        SetConsoleOutputCP(CP_UTF8);
        SetConsoleCtrlHandler(IgnoreCtrl, TRUE);

        // Closing a console window kills its process, so take the close button away.
        if (HWND window = GetConsoleWindow(); window != nullptr)
        {
            if (HMENU menu = GetSystemMenu(window, FALSE); menu != nullptr)
            {
                DeleteMenu(menu, SC_CLOSE, MF_BYCOMMAND);
            }
        }

        // Open the console buffers by name: the standard handles may still point at whatever the game was
        // started with (a pipe or a file), which AllocConsole does not replace.
        HANDLE input = CreateFileW(L"CONIN$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                   nullptr, OPEN_EXISTING, 0, nullptr);
        DWORD inputMode = 0;
        if (input != INVALID_HANDLE_VALUE)
        {
            // QuickEdit pauses every write while text is selected, which would stall the game thread.
            if (GetConsoleMode(input, &inputMode))
            {
                inputMode &= ~ENABLE_QUICK_EDIT_MODE;
                SetConsoleMode(input, inputMode | ENABLE_EXTENDED_FLAGS);
            }
            CloseHandle(input);
        }

        HANDLE output = CreateFileW(L"CONOUT$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                    nullptr, OPEN_EXISTING, 0, nullptr);
        if (output == INVALID_HANDLE_VALUE)
        {
            FreeConsole();
            return false;
        }

        DWORD outputMode = 0;
        if (GetConsoleMode(output, &outputMode))
        {
            SetConsoleMode(output, outputMode | ENABLE_VIRTUAL_TERMINAL_PROCESSING | ENABLE_PROCESSED_OUTPUT);
        }

        g_output = output;
        return true;
    }

    bool IsOpen()
    {
        return g_output.load() != nullptr;
    }

    void* OutputHandle()
    {
        return g_output.load();
    }

    void Write(std::wstring_view text)
    {
        HANDLE output = g_output.load();
        if (output != nullptr && output != INVALID_HANDLE_VALUE)
        {
            DWORD written = 0;
            WriteConsoleW(output, text.data(), static_cast<DWORD>(text.size()), &written, nullptr);
        }
    }
}
