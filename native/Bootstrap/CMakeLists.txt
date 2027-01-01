cmake_minimum_required(VERSION 3.25)
project(HemisphereBootstrap LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
# Static CRT so the .asi has no Visual C++ redistributable dependency.
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

if(NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
    message(FATAL_ERROR "Tekken 8 is 64-bit: configure with -A x64.")
endif()

# nethost/hostfxr headers and the static nethost library ship in the .NET SDK's apphost pack.
# Override with -DHEMISPHERE_NETHOST_DIR=... if the SDK lives somewhere else.
set(HEMISPHERE_DOTNET_MAJOR 10)
if(NOT HEMISPHERE_NETHOST_DIR)
    file(GLOB _hostpacks LIST_DIRECTORIES true
        "$ENV{ProgramFiles}/dotnet/packs/Microsoft.NETCore.App.Host.win-x64/${HEMISPHERE_DOTNET_MAJOR}.*")
    list(SORT _hostpacks COMPARE NATURAL ORDER DESCENDING)
    list(GET _hostpacks 0 _hostpack)
    set(HEMISPHERE_NETHOST_DIR "${_hostpack}/runtimes/win-x64/native" CACHE PATH "Folder with nethost.h and libnethost.lib")
endif()
if(NOT EXISTS "${HEMISPHERE_NETHOST_DIR}/nethost.h")
    message(FATAL_ERROR "nethost.h not found in '${HEMISPHERE_NETHOST_DIR}'. Install the .NET ${HEMISPHERE_DOTNET_MAJOR} SDK or set HEMISPHERE_NETHOST_DIR.")
endif()
message(STATUS "Using nethost from ${HEMISPHERE_NETHOST_DIR}")

add_library(HemisphereBootstrap SHARED
    src/AsiEntry.cpp
    src/Bootstrap.cpp
    src/Bootstrap.h
    src/Console.cpp
    src/Console.h
    src/DotNetHost.cpp
    src/DotNetHost.h
    src/Log.cpp
    src/Log.h
    src/Version.h
)

target_include_directories(HemisphereBootstrap PRIVATE "${HEMISPHERE_NETHOST_DIR}")
target_compile_definitions(HemisphereBootstrap PRIVATE
    NETHOST_USE_AS_STATIC
    WIN32_LEAN_AND_MEAN
    NOMINMAX
    UNICODE
    _UNICODE
)
target_compile_options(HemisphereBootstrap PRIVATE /W4 /permissive- /utf-8)
target_link_libraries(HemisphereBootstrap PRIVATE "${HEMISPHERE_NETHOST_DIR}/libnethost.lib")

# Ultimate ASI Loader picks up *.asi files: it is a plain DLL with another extension.
set_target_properties(HemisphereBootstrap PROPERTIES
    OUTPUT_NAME "Hemisphere"
    SUFFIX ".asi"
)

# When built from the repository root, copy the .asi into the releases/ layout.
if(HEMISPHERE_RELEASE_DIR)
    add_custom_command(TARGET HemisphereBootstrap POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E make_directory "${HEMISPHERE_RELEASE_DIR}"
        COMMAND ${CMAKE_COMMAND} -E copy_if_different "$<TARGET_FILE:HemisphereBootstrap>" "${HEMISPHERE_RELEASE_DIR}/"
        COMMENT "Copying Hemisphere.asi to releases/"
        VERBATIM)
endif()
