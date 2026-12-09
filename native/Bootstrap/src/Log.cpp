#include "Log.h"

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
