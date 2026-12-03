cmake_minimum_required(VERSION 3.24)
project(AegisWarp_IPFilter LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_library(AegisWarp.IPFilter SHARED
    src/ipfilter.cpp
)

target_include_directories(AegisWarp.IPFilter PUBLIC
    ${CMAKE_CURRENT_SOURCE_DIR}/include
)

target_link_libraries(AegisWarp.IPFilter PRIVATE
    fwpuclnt
    iphlpapi
    rpcrt4
)
