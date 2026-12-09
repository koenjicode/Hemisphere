# HemisphereConsole.exe: the live log window, run as its own process so closing it cannot close the game.
add_executable(HemisphereConsole main.cpp)
set_target_properties(HemisphereConsole PROPERTIES MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
target_compile_options(HemisphereConsole PRIVATE /W4 /permissive- /utf-8)
target_compile_definitions(HemisphereConsole PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE)

if(HEMISPHERE_DIST_DIR)
    add_custom_command(TARGET HemisphereConsole POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E make_directory "${HEMISPHERE_DIST_DIR}/Hemisphere"
        COMMAND ${CMAKE_COMMAND} -E copy_if_different "$<TARGET_FILE:HemisphereConsole>" "${HEMISPHERE_DIST_DIR}/Hemisphere/"
        COMMENT "Copying HemisphereConsole.exe to dist/Hemisphere"
        VERBATIM)
endif()
