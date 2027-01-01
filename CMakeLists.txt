# Builds all of Hemisphere: the native bootstrap (Hemisphere.asi) and the .NET host and API,
# and lays the result out in releases/ exactly as it is installed next to the game:
#
#   releases/Hemisphere.asi
#   releases/Hemisphere/Hemisphere.Host.dll (+ runtimeconfig, deps, Hemisphere.API, Reloaded.Hooks)
#
# The plugin SDK (Hemisphere.Plugin.Sdk.<version>.nupkg) goes to build/packages, as players don't need it.
#
#   cmake --preset default
#   cmake --build --preset release
cmake_minimum_required(VERSION 3.25)

# The version lives in Directory.Build.props only; both the .NET and native sides use it from there.
file(READ "${CMAKE_CURRENT_SOURCE_DIR}/Directory.Build.props" _props)
if(NOT _props MATCHES "<Version>([0-9]+\\.[0-9]+\\.[0-9]+)</Version>")
    message(FATAL_ERROR "No <Version>x.y.z</Version> in Directory.Build.props")
endif()
set(HEMISPHERE_VERSION "${CMAKE_MATCH_1}")
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${CMAKE_CURRENT_SOURCE_DIR}/Directory.Build.props")

project(Hemisphere VERSION ${HEMISPHERE_VERSION} LANGUAGES CXX)

if(NOT CMAKE_SYSTEM_NAME STREQUAL "Windows")
    message(FATAL_ERROR "Hemisphere targets Windows only.")
endif()

option(HEMISPHERE_BUILD_PACKAGES "Pack the plugin SDK into build/packages" ON)
set(HEMISPHERE_RELEASE_DIR "${CMAKE_SOURCE_DIR}/releases" CACHE PATH "Where the installable layout is written")

find_program(DOTNET_EXECUTABLE dotnet REQUIRED)

# ---- Build info ---------------------------------------------------------------------------------------------
# Regenerated on every build (files only change when the commit or dirty state does).
set(HEMISPHERE_GENERATED_DIR "${CMAKE_BINARY_DIR}/generated")
add_custom_target(HemisphereBuildInfo
    COMMAND ${CMAKE_COMMAND} -DSOURCE_DIR=${CMAKE_SOURCE_DIR} -DOUT_DIR=${HEMISPHERE_GENERATED_DIR}
            -DVERSION=${HEMISPHERE_VERSION} -P "${CMAKE_SOURCE_DIR}/cmake/GenerateBuildInfo.cmake"
    BYPRODUCTS "${HEMISPHERE_GENERATED_DIR}/BuildInfo.h" "${HEMISPHERE_GENERATED_DIR}/BuildInfo.props"
    COMMENT "Generating build info"
    VERBATIM)

# ---- Native -------------------------------------------------------------------------------------------------
add_subdirectory(native/Bootstrap)
target_include_directories(HemisphereBootstrap PRIVATE "${HEMISPHERE_GENERATED_DIR}")
target_compile_definitions(HemisphereBootstrap PRIVATE HEMISPHERE_HAS_BUILD_INFO)
add_dependencies(HemisphereBootstrap HemisphereBuildInfo)

# ---- Managed ------------------------------------------------------------------------------------------------
# dotnet does its own incremental build, so these targets simply run every time.
set(_dotnet_args -c $<CONFIG> --nologo -v:minimal "-p:HemisphereBuildInfoProps=${HEMISPHERE_GENERATED_DIR}/BuildInfo.props")

add_custom_target(HemisphereManaged ALL
    COMMAND "${DOTNET_EXECUTABLE}" publish "${CMAKE_SOURCE_DIR}/src/Hemisphere.Host/Hemisphere.Host.csproj"
            ${_dotnet_args} -o "${HEMISPHERE_RELEASE_DIR}/Hemisphere"
    WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
    COMMENT "Publishing Hemisphere.Host and Hemisphere.API to releases/Hemisphere"
    VERBATIM)
add_dependencies(HemisphereManaged HemisphereBuildInfo)

# ---- Packages for plugin creators ---------------------------------------------------------------------------
# Hemisphere.Plugin.Sdk (what a plugin's <Project Sdk="..."> names). The dotnet new template has its own repo.
if(HEMISPHERE_BUILD_PACKAGES)
    set(_packages_dir "${CMAKE_BINARY_DIR}/packages")
    add_custom_target(HemispherePackages ALL
        COMMAND "${DOTNET_EXECUTABLE}" pack "${CMAKE_SOURCE_DIR}/sdk/Hemisphere.Plugin.Sdk/Hemisphere.Plugin.Sdk.csproj"
                ${_dotnet_args} -o "${_packages_dir}"
        # NuGet never re-reads a version it has cached, so drop this version's cached copy: plugins built on this
        # machine then pick up the package just packed.
        COMMAND ${CMAKE_COMMAND} -DPACKAGE=hemisphere.plugin.sdk -DVERSION=${HEMISPHERE_VERSION}
                -P "${CMAKE_SOURCE_DIR}/cmake/ClearPackageCache.cmake"
        WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
        COMMENT "Packing Hemisphere.Plugin.Sdk to build/packages"
        VERBATIM)
    # One dotnet process at a time, so two never build Hemisphere.API or PolarisStructs at once.
    add_dependencies(HemispherePackages HemisphereManaged)
endif()
