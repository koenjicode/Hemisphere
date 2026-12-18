# Builds all of Hemisphere: the native bootstrap (Hemisphere.asi), the .NET host and API, and the sample plugins,
# and lays the result out in dist/ exactly as it is installed next to the game:
#
#   dist/Hemisphere.asi
#   dist/Hemisphere/Hemisphere.Host.dll (+ runtimeconfig, deps, Hemisphere.API, Reloaded.Hooks)
#   dist/Hemisphere/plugins/<Name>/<Name>.dll
#   dist/packages/Hemisphere.Plugin.Sdk.<version>.nupkg, Hemisphere.Templates.<version>.nupkg (for plugin creators)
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

option(HEMISPHERE_BUILD_SAMPLES "Build the sample plugins into dist/" ON)
option(HEMISPHERE_BUILD_PACKAGES "Pack the plugin SDK and dotnet new templates into dist/packages" ON)
set(HEMISPHERE_DIST_DIR "${CMAKE_SOURCE_DIR}/dist" CACHE PATH "Where the installable layout is written")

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
            ${_dotnet_args} -o "${HEMISPHERE_DIST_DIR}/Hemisphere"
    WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
    COMMENT "Publishing Hemisphere.Host and Hemisphere.API to dist/Hemisphere"
    VERBATIM)
add_dependencies(HemisphereManaged HemisphereBuildInfo)

if(HEMISPHERE_BUILD_SAMPLES)
    set(HEMISPHERE_SAMPLE_PLUGINS HelloWorld BattleInfo SuperSurvival ApiTest)
    set(_previous_sample HemisphereManaged)
    foreach(plugin IN LISTS HEMISPHERE_SAMPLE_PLUGINS)
        add_custom_target(HemisphereSample${plugin} ALL
            COMMAND "${DOTNET_EXECUTABLE}" publish "${CMAKE_SOURCE_DIR}/samples/${plugin}/${plugin}.csproj"
                    ${_dotnet_args} -o "${HEMISPHERE_DIST_DIR}/Hemisphere/plugins/${plugin}"
            WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
            COMMENT "Publishing sample plugin ${plugin} to dist/Hemisphere/plugins/${plugin}"
            VERBATIM)
        # One dotnet process at a time, so two never build Hemisphere.API or PolarisStructs at once.
        add_dependencies(HemisphereSample${plugin} ${_previous_sample})
        set(_previous_sample HemisphereSample${plugin})
    endforeach()
endif()

# ---- Packages for plugin creators ---------------------------------------------------------------------------
# Hemisphere.Plugin.Sdk (what a plugin's <Project Sdk="..."> names) and Hemisphere.Templates (dotnet new hemisphere-plugin).
if(HEMISPHERE_BUILD_PACKAGES)
    set(_packages_dir "${HEMISPHERE_DIST_DIR}/packages")
    add_custom_target(HemispherePackages ALL
        COMMAND "${DOTNET_EXECUTABLE}" pack "${CMAKE_SOURCE_DIR}/sdk/Hemisphere.Plugin.Sdk/Hemisphere.Plugin.Sdk.csproj"
                ${_dotnet_args} -o "${_packages_dir}"
        COMMAND "${DOTNET_EXECUTABLE}" pack "${CMAKE_SOURCE_DIR}/templates/Hemisphere.Templates/Hemisphere.Templates.csproj"
                ${_dotnet_args} -o "${_packages_dir}"
        # NuGet never re-reads a version it has cached, so drop this version's cached copy: plugins built on this
        # machine then pick up the package just packed.
        COMMAND ${CMAKE_COMMAND} -DPACKAGE=hemisphere.plugin.sdk -DVERSION=${HEMISPHERE_VERSION}
                -P "${CMAKE_SOURCE_DIR}/cmake/ClearPackageCache.cmake"
        WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
        COMMENT "Packing Hemisphere.Plugin.Sdk and Hemisphere.Templates to dist/packages"
        VERBATIM)
    if(HEMISPHERE_BUILD_SAMPLES)
        add_dependencies(HemispherePackages ${_previous_sample})
    else()
        add_dependencies(HemispherePackages HemisphereManaged)
    endif()
endif()
