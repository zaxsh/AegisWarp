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

typedef uint32_t AEGIS_IPFILTER_STATUS;

// Layer indices must match AegisWarp.NetworkFilter.WfpLayer enum values:
// 0 = FWPM_LAYER_ALE_FLOW_ESTABLISHED_V4
// 1 = FWPM_LAYER_ALE_FLOW_ESTABLISHED_V6
// 2 = FWPM_LAYER_ALE_AUTH_CONNECT_V4
// 3 = FWPM_LAYER_ALE_AUTH_CONNECT_V6
// 4 = FWPM_LAYER_ALE_BIND_REDIRECT_V4
// 5 = FWPM_LAYER_ALE_BIND_REDIRECT_V6
// 6 = FWPM_LAYER_ALE_CONNECT_REDIRECT_V4
// 7 = FWPM_LAYER_ALE_CONNECT_REDIRECT_V6
// 8 = FWPM_LAYER_OUTBOUND_IPPACKET_V4
// 9 = FWPM_LAYER_ALE_AUTH_RECV_ACCEPT_V6

// Actions:
// 0 = FWP_ACTION_PERMIT
// 1 = FWP_ACTION_BLOCK

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterCreateSession(
    BOOL dynamicSession,
    HANDLE* sessionHandle);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterDestroySession(
    HANDLE sessionHandle);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterBeginTransaction(
    HANDLE sessionHandle);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterCommitTransaction(
    HANDLE sessionHandle);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterAbortTransaction(
    HANDLE sessionHandle);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterCreateProvider(
    HANDLE sessionHandle,
    const GUID* providerId,
    const wchar_t* displayName,
    const wchar_t* description,
    BOOL persistent);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterCreateSublayer(
    HANDLE sessionHandle,
    const GUID* providerId,
    const GUID* sublayerId,
    const wchar_t* displayName,
    uint16_t weight,
    BOOL persistent);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterDestroySublayerFilters(
    HANDLE sessionHandle,
    const GUID* providerId,
    const GUID* sublayerId);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterDestroyProvider(
    HANDLE sessionHandle,
    const GUID* providerId,
    const GUID* sublayerId);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterDeleteFilterById(
    HANDLE sessionHandle,
    uint64_t filterId);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterBlockLayer(
    HANDLE sessionHandle,
    const GUID* providerId,
    const GUID* sublayerId,
    int32_t layerIndex,
    uint64_t weight,
    BOOL persistent,
    uint64_t* filterIdOut);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterPermitLoopback(
    HANDLE sessionHandle,
    const GUID* providerId,
    const GUID* sublayerId,
    int32_t layerIndex,
    uint64_t weight,
    BOOL persistent,
    uint64_t* filterIdOut);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterPermitDhcp(
    HANDLE sessionHandle,
    const GUID* providerId,
    const GUID* sublayerId,
    int32_t layerIndex,
    uint64_t weight,
    BOOL persistent,
    uint64_t* filterIdOut);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterPermitNetworkInterface(
    HANDLE sessionHandle,
    const GUID* providerId,
    const GUID* sublayerId,
    int32_t layerIndex,
    uint64_t interfaceLuid,
    uint64_t weight,
    BOOL persistent,
    uint64_t* filterIdOut);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterAddIpv4CidrRule(
    HANDLE sessionHandle,
    const GUID* providerId,
    const GUID* sublayerId,
    int32_t layerIndex,
    uint32_t addressHostOrder,
    uint32_t maskHostOrder,
    uint16_t remotePort,
    int32_t protocol,
    int32_t action,
    uint64_t weight,
    BOOL persistent,
    uint64_t* filterIdOut);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterAddIpv6CidrRule(
    HANDLE sessionHandle,
    const GUID* providerId,
    const GUID* sublayerId,
    int32_t layerIndex,
    const uint8_t* addressBytes16,
    uint8_t prefixLength,
    uint16_t remotePort,
    int32_t protocol,
    int32_t action,
    uint64_t weight,
    BOOL persistent,
    uint64_t* filterIdOut);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterAddAppRule(
    HANDLE sessionHandle,
    const GUID* providerId,
    const GUID* sublayerId,
    int32_t layerIndex,
    const wchar_t* applicationPath,
    int32_t action,
    uint64_t weight,
    BOOL persistent,
    uint64_t* filterIdOut);

__declspec(dllexport) AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterRemoveAllObjects(
    const GUID* dynamicProviderId,
    const GUID* dynamicSublayerId,
    const GUID* permanentProviderId,
    const GUID* permanentSublayerId,
    const GUID* splitProviderId,
    const GUID* splitSublayerId);

#ifdef __cplusplus
}
#endif
