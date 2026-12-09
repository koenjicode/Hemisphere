#include "Console.h"
#include "Version.h"

#include <Windows.h>

#include <atomic>
#include <memory>
#include <string>

namespace
{
    std::atomic<HANDLE> g_pipe = nullptr;

    std::string ToUtf8(std::wstring_view text)
    {
        if (text.empty())
        {
            return {};
        }
        const int size = WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), nullptr, 0, nullptr, nullptr);
        std::string result(static_cast<size_t>(size), '\0');
        WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), result.data(), size, nullptr, nullptr);
        return result;
    }
}

namespace Hemisphere::Console
{
    bool Open(const std::filesystem::path& hemisphereDir)
    {
        if (g_pipe.load() != nullptr)
        {
            return true;
        }

        const auto viewer = hemisphereDir / L"HemisphereConsole.exe";
        if (!std::filesystem::exists(viewer))
        {
            SetLastError(ERROR_FILE_NOT_FOUND);
            return false;
        }

        // Read end goes to the viewer's stdin (inheritable); the write end stays here (not inheritable).
        SECURITY_ATTRIBUTES inheritable{sizeof(inheritable), nullptr, TRUE};
        HANDLE readEnd = nullptr;
        HANDLE writeEnd = nullptr;
        if (!CreatePipe(&readEnd, &writeEnd, &inheritable, 64 * 1024))
        {
            return false;
        }
        SetHandleInformation(writeEnd, HANDLE_FLAG_INHERIT, 0);

        // Let the viewer inherit only the read end, not every inheritable handle the game owns.
        SIZE_T attributeSize = 0;
        InitializeProcThreadAttributeList(nullptr, 1, 0, &attributeSize);
        auto attributeBuffer = std::make_unique<unsigned char[]>(attributeSize);
        auto attributes = reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(attributeBuffer.get());
        InitializeProcThreadAttributeList(attributes, 1, 0, &attributeSize);
        UpdateProcThreadAttribute(attributes, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, &readEnd, sizeof(readEnd), nullptr, nullptr);

        STARTUPINFOEXW startup{};
        startup.StartupInfo.cb = sizeof(startup);
        startup.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
        startup.StartupInfo.hStdInput = readEnd;
        startup.lpAttributeList = attributes;

        std::wstring commandLine = L"\"" + viewer.wstring() + L"\" \"Hemisphere Console Log (" HEMISPHERE_VERSION_W
                                   L" - " HEMISPHERE_BUILD_ID_W L")\"";
        PROCESS_INFORMATION process{};
        const BOOL started = CreateProcessW(viewer.c_str(), commandLine.data(), nullptr, nullptr, TRUE,
                                            CREATE_NEW_CONSOLE | EXTENDED_STARTUPINFO_PRESENT, nullptr,
                                            hemisphereDir.c_str(), &startup.StartupInfo, &process);
        const DWORD error = GetLastError();
        DeleteProcThreadAttributeList(attributes);
        CloseHandle(readEnd); // the viewer has its own copy now

        if (!started)
        {
            CloseHandle(writeEnd);
            SetLastError(error);
            return false;
        }

        CloseHandle(process.hThread);
        CloseHandle(process.hProcess);
        g_pipe = writeEnd;
        return true;
    }

    bool IsOpen()
    {
        return g_pipe.load() != nullptr;
    }

    void* OutputHandle()
    {
        return g_pipe.load();
    }

    void Write(std::wstring_view text)
    {
        HANDLE pipe = g_pipe.load();
        if (pipe == nullptr)
        {
            return;
        }

        const std::string bytes = ToUtf8(text);
        DWORD written = 0;
        if (!WriteFile(pipe, bytes.data(), static_cast<DWORD>(bytes.size()), &written, nullptr))
        {
            // The viewer was closed. Keep the handle (the host may still hold it) but stop writing.
            g_pipe = nullptr;
        }
    }
}
