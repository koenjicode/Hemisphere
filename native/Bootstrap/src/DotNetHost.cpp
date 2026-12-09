#include "DotNetHost.h"

#include "Log.h"

#include <Windows.h>

#include <coreclr_delegates.h>
#include <hostfxr.h>
#include <nethost.h>

#include <string>

namespace
{
    constexpr const wchar_t* HostAssemblyName = L"Hemisphere.Host";
    constexpr const wchar_t* EntryType = L"Hemisphere.Host.EntryPoint, Hemisphere.Host";
    constexpr const wchar_t* EntryMethod = L"Initialize";

    using InitializeFn = int(CORECLR_DELEGATE_CALLTYPE*)(const Hemisphere::DotNetHost::BootstrapArgs* args);

    std::wstring HexStatus(int status)
    {
        wchar_t buffer[16];
        swprintf_s(buffer, L"0x%08X", static_cast<unsigned int>(status));
        return buffer;
    }

    template <typename T>
    T GetExport(HMODULE module, const char* name)
    {
        return reinterpret_cast<T>(GetProcAddress(module, name));
    }
}

namespace Hemisphere::DotNetHost
{
    bool Start(const std::filesystem::path& hemisphereDir, const BootstrapArgs& args)
    {
        // 1. Find hostfxr. nethost honours DOTNET_ROOT and then the global install.
        wchar_t hostfxrPath[MAX_PATH];
        size_t hostfxrPathSize = MAX_PATH;
        int rc = get_hostfxr_path(hostfxrPath, &hostfxrPathSize, nullptr);
        if (rc != 0)
        {
            Log::Error(L"Could not find hostfxr (" + HexStatus(rc) + L"). Is the .NET 10 runtime (x64) installed?");
            return false;
        }
        Log::Info(std::wstring(L"hostfxr: ") + hostfxrPath);

        HMODULE hostfxr = LoadLibraryW(hostfxrPath);
        if (hostfxr == nullptr)
        {
            Log::Error(L"LoadLibrary(hostfxr) failed: " + std::to_wstring(GetLastError()));
            return false;
        }

        auto initForConfig = GetExport<hostfxr_initialize_for_runtime_config_fn>(hostfxr, "hostfxr_initialize_for_runtime_config");
        auto getDelegate = GetExport<hostfxr_get_runtime_delegate_fn>(hostfxr, "hostfxr_get_runtime_delegate");
        auto closeHandle = GetExport<hostfxr_close_fn>(hostfxr, "hostfxr_close");
        if (initForConfig == nullptr || getDelegate == nullptr || closeHandle == nullptr)
        {
            Log::Error(L"hostfxr is missing expected exports.");
            return false;
        }

        // 2. Start the runtime from the host's runtimeconfig.
        const auto configPath = hemisphereDir / (std::wstring(HostAssemblyName) + L".runtimeconfig.json");
        const auto assemblyPath = hemisphereDir / (std::wstring(HostAssemblyName) + L".dll");
        if (!std::filesystem::exists(configPath) || !std::filesystem::exists(assemblyPath))
        {
            Log::Error(L"Missing " + configPath.wstring() + L" or " + assemblyPath.wstring());
            return false;
        }

        hostfxr_handle context = nullptr;
        rc = initForConfig(configPath.c_str(), nullptr, &context);
        if (rc < 0 || context == nullptr)
        {
            Log::Error(L"hostfxr_initialize_for_runtime_config failed: " + HexStatus(rc));
            if (context != nullptr)
            {
                closeHandle(context);
            }
            return false;
        }

        load_assembly_and_get_function_pointer_fn loadAssembly = nullptr;
        rc = getDelegate(context, hdt_load_assembly_and_get_function_pointer, reinterpret_cast<void**>(&loadAssembly));
        closeHandle(context);
        if (rc < 0 || loadAssembly == nullptr)
        {
            Log::Error(L"hostfxr_get_runtime_delegate failed: " + HexStatus(rc));
            return false;
        }

        // 3. Resolve the [UnmanagedCallersOnly] entry point and call it.
        InitializeFn initialize = nullptr;
        rc = loadAssembly(assemblyPath.c_str(), EntryType, EntryMethod, UNMANAGEDCALLERSONLY_METHOD, nullptr,
                          reinterpret_cast<void**>(&initialize));
        if (rc < 0 || initialize == nullptr)
        {
            Log::Error(L"Could not resolve Hemisphere.Host.EntryPoint.Initialize: " + HexStatus(rc));
            return false;
        }

        Log::Info(L".NET runtime started, calling managed host.");
        const int result = initialize(&args);
        if (result != 0)
        {
            Log::Error(L"Managed host returned " + std::to_wstring(result) + L"; see Hemisphere.log.");
            return false;
        }
        return true;
    }
}
