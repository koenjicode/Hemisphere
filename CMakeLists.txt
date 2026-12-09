# Builds all of Hemisphere: the native bootstrap (Hemisphere.asi), the .NET host and API, and the sample plugins,
# and lays the result out in dist/ exactly as it is installed next to the game:
#
#   dist/Hemisphere.asi
#   dist/Hemisphere/Hemisphere.Host.dll (+ runtimeconfig, deps, Hemisphere.API, Reloaded.Hooks)
#   dist/Hemisphere/plugins/<Name>/<Name>.dll
#
#   cmake --preset default
#   cmake --build --preset release
cmake_minimum_required(VERSION 3.25)
project(Hemisphere VERSION 0.1.0 LANGUAGES CXX)

if(NOT CMAKE_SYSTEM_NAME STREQUAL "Windows")
    message(FATAL_ERROR "Hemisphere targets Windows only.")
endif()

option(HEMISPHERE_BUILD_SAMPLES "Build the sample plugins into dist/" ON)
set(HEMISPHERE_DIST_DIR "${CMAKE_SOURCE_DIR}/dist" CACHE PATH "Where the installable layout is written")

find_program(DOTNET_EXECUTABLE dotnet REQUIRED)

# ---- Native -------------------------------------------------------------------------------------------------
add_subdirectory(native/Bootstrap)

# ---- Managed ------------------------------------------------------------------------------------------------
# dotnet does its own incremental build, so these targets simply run every time.
set(_dotnet_args -c $<CONFIG> --nologo -v:minimal)

add_custom_target(HemisphereManaged ALL
    COMMAND "${DOTNET_EXECUTABLE}" publish "${CMAKE_SOURCE_DIR}/src/Hemisphere.Host/Hemisphere.Host.csproj"
            ${_dotnet_args} -o "${HEMISPHERE_DIST_DIR}/Hemisphere"
    WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
    COMMENT "Publishing Hemisphere.Host and Hemisphere.API to dist/Hemisphere"
    VERBATIM)

if(HEMISPHERE_BUILD_SAMPLES)
    set(HEMISPHERE_SAMPLE_PLUGINS HelloWorld)
    foreach(plugin IN LISTS HEMISPHERE_SAMPLE_PLUGINS)
        add_custom_target(HemisphereSample${plugin} ALL
            COMMAND "${DOTNET_EXECUTABLE}" publish "${CMAKE_SOURCE_DIR}/samples/${plugin}/${plugin}.csproj"
                    ${_dotnet_args} -o "${HEMISPHERE_DIST_DIR}/Hemisphere/plugins/${plugin}"
            WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
            COMMENT "Publishing sample plugin ${plugin} to dist/Hemisphere/plugins/${plugin}"
            VERBATIM)
        # Avoid two dotnet processes building Hemisphere.API at the same time.
        add_dependencies(HemisphereSample${plugin} HemisphereManaged)
    endforeach()
endif()
