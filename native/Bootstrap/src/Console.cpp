#include "Console.h"
#include "Log.h"
#include "Version.h"

#include <Windows.h>

#include <atomic>
#include <string>

namespace
{
    std::atomic<HANDLE> g_output = nullptr;

    BOOL WINAPI OnConsoleControl(DWORD type)
    {
        switch (type)
        {
        case CTRL_C_EVENT:
        case CTRL_BREAK_EVENT:
            return TRUE; // never let Ctrl+C in the log window end the game
        case CTRL_CLOSE_EVENT:
            // Windows ends the process after this and cannot be stopped; leave a note so the log explains the exit.
            Hemisphere::Log::Error(L"The console window was closed; Windows is ending the game.");
            return TRUE;
        default:
            return FALSE;
        }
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
        SetConsoleCtrlHandler(OnConsoleControl, TRUE);

        // Remove the close button (honoured by the classic console host; Windows Terminal ignores it).
        if (HWND window = GetConsoleWindow())
        {
            if (HMENU menu = GetSystemMenu(window, FALSE))
            {
                DeleteMenu(menu, SC_CLOSE, MF_BYCOMMAND);
            }
        }

        // Clicking in the window would otherwise pause all output (QuickEdit) until a key is pressed.
        HANDLE input = CreateFileW(L"CONIN$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                   nullptr, OPEN_EXISTING, 0, nullptr);
        if (input != INVALID_HANDLE_VALUE)
        {
            DWORD mode = 0;
            if (GetConsoleMode(input, &mode))
            {
                SetConsoleMode(input, (mode & ~ENABLE_QUICK_EDIT_MODE) | ENABLE_EXTENDED_FLAGS);
            }
            CloseHandle(input);
        }

        // Open the console's own buffer: the game's std handles may be inherited pipes.
        HANDLE output = CreateFileW(L"CONOUT$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                    nullptr, OPEN_EXISTING, 0, nullptr);
        if (output == INVALID_HANDLE_VALUE)
        {
            const DWORD error = GetLastError();
            FreeConsole();
            SetLastError(error);
            return false;
        }

        DWORD mode = 0;
        if (GetConsoleMode(output, &mode))
        {
            SetConsoleMode(output, mode | ENABLE_VIRTUAL_TERMINAL_PROCESSING | ENABLE_PROCESSED_OUTPUT);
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
        if (output == nullptr || text.empty())
        {
            return;
        }
        DWORD written = 0;
        WriteConsoleW(output, text.data(), static_cast<DWORD>(text.size()), &written, nullptr);
    }
}
