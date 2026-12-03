#pragma once

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif

#include <stdint.h>
#include <winsock2.h>
#include <windows.h>

#ifdef __cplusplus
extern "C" {
#endif

__declspec(dllexport) uint32_t __cdecl AegisNetworkUtilGetBestInterfaceIndex(
    uint32_t destIpv4NetworkOrder,
    uint32_t* interfaceIndexOut);

__declspec(dllexport) uint32_t __cdecl AegisNetworkUtilGetInterfaceMetric(
    uint64_t interfaceLuid,
    uint16_t addressFamily,
    uint32_t* metricOut,
    uint8_t* useAutomaticMetricOut);

__declspec(dllexport) uint32_t __cdecl AegisNetworkUtilSetInterfaceMetric(
    uint64_t interfaceLuid,
    uint16_t addressFamily,
    uint32_t metric,
    uint8_t useAutomaticMetric);

__declspec(dllexport) uint32_t __cdecl AegisNetworkUtilGetWeakHostSendReceive(
    uint64_t interfaceLuid,
    uint16_t addressFamily,
    uint8_t* weakHostSendOut,
    uint8_t* weakHostReceiveOut);

__declspec(dllexport) uint32_t __cdecl AegisNetworkUtilSetWeakHostSendReceive(
    uint64_t interfaceLuid,
    uint16_t addressFamily,
    uint8_t weakHostSend,
    uint8_t weakHostReceive);

__declspec(dllexport) uint32_t __cdecl AegisNetworkUtilSetIpv6Forwarding(
    uint64_t interfaceLuid,
    uint8_t enabled);

#ifdef __cplusplus
}
#endif
