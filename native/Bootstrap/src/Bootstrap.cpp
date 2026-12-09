#include "Bootstrap.h"

#include "DotNetHost.h"
#include "Log.h"

#include <Psapi.h>

#include <filesystem>
#include <string>

namespace
{
    std::filesystem::path ModulePath(HMODULE module)
    {
        std::wstring buffer(MAX_PATH, L'\0');
        for (;;)
        {
            const DWORD length = GetModuleFileNameW(module, buffer.data(), static_cast<DWORD>(buffer.size()));
            if (length < buffer.size())
            {
                buffer.resize(length);
                return buffer;
            }
            buffer.resize(buffer.size() * 2);
        }
    }
}

namespace Hemisphere
{
    DWORD Run(HMODULE self)
    {
        // Layout: <Win64>/Hemisphere.asi + <Win64>/Hemisphere/{Hemisphere.Host.dll, plugins/...}
        const auto hemisphereDir = ModulePath(self).parent_path() / L"Hemisphere";
        std::error_code ec;
        std::filesystem::create_directories(hemisphereDir, ec);
        Log::Open(hemisphereDir / L"Hemisphere.Bootstrap.log");
        Log::Info(L"Hemisphere bootstrap starting. Folder: " + hemisphereDir.wstring());

        HMODULE game = GetModuleHandleW(nullptr);
        MODULEINFO info{};
        if (!GetModuleInformation(GetCurrentProcess(), game, &info, sizeof(info)))
        {
            Log::Error(L"GetModuleInformation failed: " + std::to_wstring(GetLastError()));
            return 1;
        }

        const auto hemisphereDirString = hemisphereDir.wstring();
        DotNetHost::BootstrapArgs args{};
        args.structSize = sizeof(args);
        args.gameModuleBase = info.lpBaseOfDll;
        args.gameModuleSize = info.SizeOfImage;
        args.hemisphereDirectory = hemisphereDirString.c_str();

        if (!DotNetHost::Start(hemisphereDir, args))
        {
            Log::Error(L"Hemisphere failed to start; the game continues without plugins.");
            return 1;
        }

        Log::Info(L"Hemisphere started.");
        return 0;
    }
}
