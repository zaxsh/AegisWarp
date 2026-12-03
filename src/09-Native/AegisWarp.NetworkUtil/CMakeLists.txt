cmake_minimum_required(VERSION 3.24)
project(AegisWarp_NetworkUtil LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_library(AegisWarp.NetworkUtil SHARED
    src/network_util.cpp
)

target_include_directories(AegisWarp.NetworkUtil PUBLIC
    ${CMAKE_CURRENT_SOURCE_DIR}/include
)

target_link_libraries(AegisWarp.NetworkUtil PRIVATE
    iphlpapi
    ws2_32
)
