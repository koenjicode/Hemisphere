#include "Log.h"

#include "Console.h"

#include <Windows.h>

#include <cstdio>
#include <mutex>
#include <string>

namespace
{
    std::mutex g_lock;
    FILE* g_file = nullptr;

    void Write(const wchar_t* level, std::wstring_view message)
    {
        SYSTEMTIME t{};
        GetLocalTime(&t);

        wchar_t prefix[64];
        swprintf_s(prefix, L"[%02u:%02u:%02u.%03u] [%s] ", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, level);

        std::wstring line = prefix;
        line.append(message);
        line.append(L"\n");

        std::lock_guard guard(g_lock);
        OutputDebugStringW(line.c_str());
        if (g_file != nullptr)
        {
            fputws(line.c_str(), g_file);
            fflush(g_file);
        }

        if (Hemisphere::Console::IsOpen())
        {
            // Same look as the managed host's lines: dim grey for the bootstrap, red for errors.
            const bool error = std::wstring_view(level) == L"ERROR";
            std::wstring colored = error ? L"\x1b[91m" : L"\x1b[90m";
            colored.append(prefix).append(L"[Bootstrap] ").append(message).append(L"\x1b[0m\n");
            Hemisphere::Console::Write(colored);
        }
    }
}

namespace Hemisphere::Log
{
    void Open(const std::filesystem::path& file)
    {
        std::lock_guard guard(g_lock);
        if (g_file == nullptr)
        {
            _wfopen_s(&g_file, file.c_str(), L"w, ccs=UTF-8");
        }
    }

    void Info(std::wstring_view message) { Write(L"INFO", message); }
    void Error(std::wstring_view message) { Write(L"ERROR", message); }
}
