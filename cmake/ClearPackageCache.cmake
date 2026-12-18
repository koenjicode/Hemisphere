# Removes one package version from the NuGet global packages folder, so the next restore takes the freshly packed one.
#   cmake -DPACKAGE=<lower-case id> -DVERSION=<x.y.z> -P ClearPackageCache.cmake
if(DEFINED ENV{NUGET_PACKAGES})
    set(_cache "$ENV{NUGET_PACKAGES}")
else()
    set(_cache "$ENV{USERPROFILE}/.nuget/packages")
endif()
file(TO_CMAKE_PATH "${_cache}/${PACKAGE}/${VERSION}" _dir)
if(EXISTS "${_dir}")
    file(REMOVE_RECURSE "${_dir}")
    message(STATUS "Cleared the cached ${PACKAGE} ${VERSION} (${_dir})")
endif()
