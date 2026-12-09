#pragma once

#include <filesystem>
#include <string_view>

namespace Hemisphere::Log
{
    // Opens (truncates) the bootstrap log file. Safe to call once.
    void Open(const std::filesystem::path& file);

    void Info(std::wstring_view message);
    void Error(std::wstring_view message);
}
