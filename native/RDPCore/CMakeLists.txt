cmake_minimum_required(VERSION 3.24)
project(RDPCore C)

set(CMAKE_C_STANDARD 11)

find_package(FreeRDP CONFIG REQUIRED)
find_package(FreeRDP-Client CONFIG REQUIRED)
find_package(WinPR CONFIG REQUIRED)
find_package(OpenSSL REQUIRED)

add_library(RDPCore SHARED
    RDPCore.c
    RDPCore.h
)

target_compile_definitions(RDPCore PRIVATE
    RDPCORE_EXPORTS
    _CRT_SECURE_NO_WARNINGS
)

target_link_libraries(RDPCore PRIVATE
    freerdp
    freerdp-client
    winpr
    OpenSSL::Crypto
    OpenSSL::SSL
    ws2_32
)

# Automatyczne kopiowanie RDPCore.dll i wszystkich bibliotek vcpkg (FreeRDP, WinPR, OpenSSL, legacy.dll) do bin/Debug i bin/Release
set(APP_OUT_DIRS
    "${CMAKE_SOURCE_DIR}/../../GhostSocket.App/bin/Debug/net9.0-windows"
    "${CMAKE_SOURCE_DIR}/../../GhostSocket.App/bin/Release/net9.0-windows"
    "${CMAKE_SOURCE_DIR}/../../GhostSocket.Tests/bin/Debug/net9.0"
)

foreach(OUT_DIR ${APP_OUT_DIRS})
    add_custom_command(TARGET RDPCore POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E make_directory "${OUT_DIR}"
        COMMAND ${CMAKE_COMMAND} -E copy_if_different "$<TARGET_FILE:RDPCore>" "${OUT_DIR}/"
        COMMAND ${CMAKE_COMMAND} -E copy_directory "D:/vcpkg/installed/x64-windows/bin" "${OUT_DIR}/"
    )
    # Kopiowanie legacy.dll (moduł OpenSSL 3.5 dla NTLM/MD4) jeśli znajduje się w ossl-modules
    if(EXISTS "D:/vcpkg/installed/x64-windows/bin/ossl-modules/legacy.dll")
        add_custom_command(TARGET RDPCore POST_BUILD
            COMMAND ${CMAKE_COMMAND} -E copy_if_different "D:/vcpkg/installed/x64-windows/bin/ossl-modules/legacy.dll" "${OUT_DIR}/"
        )
    endif()
endforeach()
