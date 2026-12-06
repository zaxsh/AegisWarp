#include "aegis_ipfilter.h"

#include <cstring>
#include <fwpmu.h>
#include <rpc.h>
#include <vector>

namespace
{
    bool TryMapLayerGuid(int32_t layerIndex, GUID* layerGuidOut)
    {
        if (layerGuidOut == nullptr)
        {
            return false;
        }

        switch (layerIndex)
        {
        case 0:
            *layerGuidOut = FWPM_LAYER_ALE_FLOW_ESTABLISHED_V4;
            return true;
        case 1:
            *layerGuidOut = FWPM_LAYER_ALE_FLOW_ESTABLISHED_V6;
            return true;
        case 2:
            *layerGuidOut = FWPM_LAYER_ALE_AUTH_CONNECT_V4;
            return true;
        case 3:
            *layerGuidOut = FWPM_LAYER_ALE_AUTH_CONNECT_V6;
            return true;
        case 4:
            *layerGuidOut = FWPM_LAYER_ALE_BIND_REDIRECT_V4;
            return true;
        case 5:
            *layerGuidOut = FWPM_LAYER_ALE_BIND_REDIRECT_V6;
            return true;
        case 6:
            *layerGuidOut = FWPM_LAYER_ALE_CONNECT_REDIRECT_V4;
            return true;
        case 7:
            *layerGuidOut = FWPM_LAYER_ALE_CONNECT_REDIRECT_V6;
            return true;
        case 8:
            *layerGuidOut = FWPM_LAYER_OUTBOUND_IPPACKET_V4;
            return true;
        case 9:
            *layerGuidOut = FWPM_LAYER_ALE_AUTH_RECV_ACCEPT_V6;
            return true;
        default:
            return false;
        }
    }

    FWP_ACTION_TYPE MapAction(int32_t action)
    {
        return action == 0 ? FWP_ACTION_PERMIT : FWP_ACTION_BLOCK;
    }

    bool IsIpv6Layer(int32_t layerIndex)
    {
        return layerIndex == 1 || layerIndex == 3 || layerIndex == 5 || layerIndex == 7 || layerIndex == 9;
    }

    bool IsAleConnectOrFlowLayer(int32_t layerIndex)
    {
        return layerIndex == 0 || layerIndex == 1 || layerIndex == 2 || layerIndex == 3;
    }

    AEGIS_IPFILTER_STATUS AddFilterInternal(
        HANDLE sessionHandle,
        const GUID* providerId,
        const GUID* sublayerId,
        int32_t layerIndex,
        const wchar_t* filterName,
        int32_t action,
        uint64_t weight,
        BOOL persistent,
        FWPM_FILTER_CONDITION0* conditions,
        uint32_t numConditions,
        uint64_t* filterIdOut)
    {
        if (sessionHandle == nullptr || providerId == nullptr || sublayerId == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        GUID layerGuid{};
        if (!TryMapLayerGuid(layerIndex, &layerGuid))
        {
            return ERROR_INVALID_PARAMETER;
        }

        uint64_t localWeight = weight;
        FWPM_FILTER0 filter{};
        filter.displayData.name = const_cast<wchar_t*>(filterName != nullptr ? filterName : L"AegisWarp Rule");
        filter.displayData.description = const_cast<wchar_t*>(L"AegisWarp WFP Rule");
        filter.providerKey = const_cast<GUID*>(providerId);
        filter.layerKey = layerGuid;
        filter.subLayerKey = *sublayerId;
        filter.weight.type = FWP_UINT64;
        filter.weight.uint64 = &localWeight;
        filter.action.type = MapAction(action);
        filter.numFilterConditions = numConditions;
        filter.filterCondition = conditions;
        if (persistent)
        {
            filter.flags |= FWPM_FILTER_FLAG_PERSISTENT;
        }

        uint64_t createdId = 0;
        const DWORD status = FwpmFilterAdd0(sessionHandle, &filter, nullptr, &createdId);
        if (status == ERROR_SUCCESS && filterIdOut != nullptr)
        {
            *filterIdOut = createdId;
        }

        return status;
    }

    DWORD DeleteSublayerFiltersInternal(
        HANDLE sessionHandle,
        const GUID* providerId,
        const GUID* sublayerId)
    {
        if (sessionHandle == nullptr || sublayerId == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        HANDLE enumHandle = nullptr;
        DWORD status = FwpmFilterCreateEnumHandle0(sessionHandle, nullptr, &enumHandle);
        if (status != ERROR_SUCCESS)
        {
            return status;
        }

        std::vector<uint64_t> idsToDelete;
        for (;;)
        {
            FWPM_FILTER0** entries = nullptr;
            uint32_t returned = 0;
            status = FwpmFilterEnum0(sessionHandle, enumHandle, 256, &entries, &returned);
            if (status != ERROR_SUCCESS)
            {
                break;
            }
            if (returned == 0 || entries == nullptr)
            {
                if (entries != nullptr)
                {
                    FwpmFreeMemory0(reinterpret_cast<void**>(&entries));
                }
                break;
            }

            for (uint32_t i = 0; i < returned; ++i)
            {
                if (entries[i] != nullptr
                    && IsEqualGUID(entries[i]->subLayerKey, *sublayerId)
                    && (providerId == nullptr || (entries[i]->providerKey != nullptr && IsEqualGUID(*entries[i]->providerKey, *providerId))))
                {
                    idsToDelete.push_back(entries[i]->filterId);
                }
            }

            FwpmFreeMemory0(reinterpret_cast<void**>(&entries));
            if (returned < 256)
            {
                break;
            }
        }

        FwpmFilterDestroyEnumHandle0(sessionHandle, enumHandle);

        DWORD lastError = ERROR_SUCCESS;
        for (uint64_t id : idsToDelete)
        {
            const DWORD delStatus = FwpmFilterDeleteById0(sessionHandle, id);
            if (delStatus != ERROR_SUCCESS && delStatus != FWP_E_FILTER_NOT_FOUND)
            {
                lastError = delStatus;
            }
        }

        return lastError;
    }

    void CleanupProviderAndSublayer(
        HANDLE engine,
        const GUID* providerId,
        const GUID* sublayerId)
    {
        if (engine == nullptr)
        {
            return;
        }

        if (providerId != nullptr && sublayerId != nullptr)
        {
            DeleteSublayerFiltersInternal(engine, providerId, sublayerId);
        }
        if (sublayerId != nullptr)
        {
            FwpmSubLayerDeleteByKey0(engine, sublayerId);
        }
        if (providerId != nullptr)
        {
            FwpmProviderDeleteByKey0(engine, providerId);
        }
    }
}

extern "C"
{
    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterCreateSession(
        BOOL dynamicSession,
        HANDLE* sessionHandle)
    {
        if (sessionHandle == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        *sessionHandle = nullptr;
        FWPM_SESSION0 session{};
        session.displayData.name = const_cast<wchar_t*>(L"AegisWarp WFP Session");
        session.displayData.description = const_cast<wchar_t*>(L"AegisWarp Clean-Room Network Filter");
        if (dynamicSession)
        {
            session.flags = FWPM_SESSION_FLAG_DYNAMIC;
        }

        return FwpmEngineOpen0(
            nullptr,
            RPC_C_AUTHN_WINNT,
            nullptr,
            &session,
            sessionHandle);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterDestroySession(HANDLE sessionHandle)
    {
        if (sessionHandle == nullptr)
        {
            return ERROR_SUCCESS;
        }
        return FwpmEngineClose0(sessionHandle);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterBeginTransaction(HANDLE sessionHandle)
    {
        if (sessionHandle == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }
        return FwpmTransactionBegin0(sessionHandle, 0);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterCommitTransaction(HANDLE sessionHandle)
    {
        if (sessionHandle == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }
        return FwpmTransactionCommit0(sessionHandle);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterAbortTransaction(HANDLE sessionHandle)
    {
        if (sessionHandle == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }
        return FwpmTransactionAbort0(sessionHandle);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterCreateProvider(
        HANDLE sessionHandle,
        const GUID* providerId,
        const wchar_t* displayName,
        const wchar_t* description,
        BOOL persistent)
    {
        if (sessionHandle == nullptr || providerId == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        FWPM_PROVIDER0 provider{};
        provider.providerKey = *providerId;
        provider.displayData.name = const_cast<wchar_t*>(displayName != nullptr ? displayName : L"AegisWarp");
        provider.displayData.description = const_cast<wchar_t*>(description != nullptr ? description : L"AegisWarp Provider");
        if (persistent)
        {
            provider.flags = FWPM_PROVIDER_FLAG_PERSISTENT;
        }

        const DWORD status = FwpmProviderAdd0(sessionHandle, &provider, nullptr);
        return status == FWP_E_ALREADY_EXISTS ? ERROR_SUCCESS : status;
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterCreateSublayer(
        HANDLE sessionHandle,
        const GUID* providerId,
        const GUID* sublayerId,
        const wchar_t* displayName,
        uint16_t weight,
        BOOL persistent)
    {
        if (sessionHandle == nullptr || providerId == nullptr || sublayerId == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        FWPM_SUBLAYER0 sublayer{};
        sublayer.subLayerKey = *sublayerId;
        sublayer.providerKey = const_cast<GUID*>(providerId);
        sublayer.displayData.name = const_cast<wchar_t*>(displayName != nullptr ? displayName : L"AegisWarp Sublayer");
        sublayer.displayData.description = const_cast<wchar_t*>(L"AegisWarp WFP Sublayer");
        sublayer.weight = weight;
        if (persistent)
        {
            sublayer.flags = FWPM_SUBLAYER_FLAG_PERSISTENT;
        }

        const DWORD status = FwpmSubLayerAdd0(sessionHandle, &sublayer, nullptr);
        return status == FWP_E_ALREADY_EXISTS ? ERROR_SUCCESS : status;
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterDestroySublayerFilters(
        HANDLE sessionHandle,
        const GUID* providerId,
        const GUID* sublayerId)
    {
        return DeleteSublayerFiltersInternal(sessionHandle, providerId, sublayerId);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterDestroyProvider(
        HANDLE sessionHandle,
        const GUID* providerId,
        const GUID* sublayerId)
    {
        if (sessionHandle == nullptr || providerId == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        if (sublayerId != nullptr)
        {
            DeleteSublayerFiltersInternal(sessionHandle, providerId, sublayerId);
            const DWORD subStatus = FwpmSubLayerDeleteByKey0(sessionHandle, sublayerId);
            if (subStatus != ERROR_SUCCESS && subStatus != FWP_E_SUBLAYER_NOT_FOUND)
            {
                return subStatus;
            }
        }

        const DWORD provStatus = FwpmProviderDeleteByKey0(sessionHandle, providerId);
        return provStatus == FWP_E_PROVIDER_NOT_FOUND ? ERROR_SUCCESS : provStatus;
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterDeleteFilterById(
        HANDLE sessionHandle,
        uint64_t filterId)
    {
        if (sessionHandle == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }
        const DWORD status = FwpmFilterDeleteById0(sessionHandle, filterId);
        return status == FWP_E_FILTER_NOT_FOUND ? ERROR_SUCCESS : status;
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterBlockLayer(
        HANDLE sessionHandle,
        const GUID* providerId,
        const GUID* sublayerId,
        int32_t layerIndex,
        uint64_t weight,
        BOOL persistent,
        uint64_t* filterIdOut)
    {
        return AddFilterInternal(
            sessionHandle,
            providerId,
            sublayerId,
            layerIndex,
            L"AegisWarp Layer Block",
            1,
            weight,
            persistent,
            nullptr,
            0,
            filterIdOut);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterPermitLoopback(
        HANDLE sessionHandle,
        const GUID* providerId,
        const GUID* sublayerId,
        int32_t layerIndex,
        uint64_t weight,
        BOOL persistent,
        uint64_t* filterIdOut)
    {
        if (IsIpv6Layer(layerIndex))
        {
            uint8_t loopbackV6[16]{};
            loopbackV6[15] = 1;
            return AegisIpFilterAddIpv6CidrRule(
                sessionHandle,
                providerId,
                sublayerId,
                layerIndex,
                loopbackV6,
                128,
                0,
                -1,
                0,
                weight,
                persistent,
                filterIdOut);
        }

        return AegisIpFilterAddIpv4CidrRule(
            sessionHandle,
            providerId,
            sublayerId,
            layerIndex,
            0x7F000000U,
            0xFF000000U,
            0,
            -1,
            0,
            weight,
            persistent,
            filterIdOut);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterPermitDhcp(
        HANDLE sessionHandle,
        const GUID* providerId,
        const GUID* sublayerId,
        int32_t layerIndex,
        uint64_t weight,
        BOOL persistent,
        uint64_t* filterIdOut)
    {
        if (!IsAleConnectOrFlowLayer(layerIndex))
        {
            return ERROR_INVALID_PARAMETER;
        }

        FWPM_FILTER_CONDITION0 conditions[3]{};
        conditions[0].fieldKey = FWPM_CONDITION_IP_PROTOCOL;
        conditions[0].matchType = FWP_MATCH_EQUAL;
        conditions[0].conditionValue.type = FWP_UINT8;
        conditions[0].conditionValue.uint8 = IPPROTO_UDP;

        const bool ipv6 = IsIpv6Layer(layerIndex);
        conditions[1].fieldKey = FWPM_CONDITION_IP_LOCAL_PORT;
        conditions[1].matchType = FWP_MATCH_EQUAL;
        conditions[1].conditionValue.type = FWP_UINT16;
        conditions[1].conditionValue.uint16 = ipv6 ? 546 : 68;

        conditions[2].fieldKey = FWPM_CONDITION_IP_REMOTE_PORT;
        conditions[2].matchType = FWP_MATCH_EQUAL;
        conditions[2].conditionValue.type = FWP_UINT16;
        conditions[2].conditionValue.uint16 = ipv6 ? 547 : 67;

        return AddFilterInternal(
            sessionHandle,
            providerId,
            sublayerId,
            layerIndex,
            L"AegisWarp Permit DHCP",
            0,
            weight,
            persistent,
            conditions,
            3,
            filterIdOut);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterPermitNetworkInterface(
        HANDLE sessionHandle,
        const GUID* providerId,
        const GUID* sublayerId,
        int32_t layerIndex,
        uint64_t interfaceLuid,
        uint64_t weight,
        BOOL persistent,
        uint64_t* filterIdOut)
    {
        uint64_t localLuid = interfaceLuid;
        FWPM_FILTER_CONDITION0 condition{};
        condition.fieldKey = FWPM_CONDITION_IP_LOCAL_INTERFACE;
        condition.matchType = FWP_MATCH_EQUAL;
        condition.conditionValue.type = FWP_UINT64;
        condition.conditionValue.uint64 = &localLuid;

        return AddFilterInternal(
            sessionHandle,
            providerId,
            sublayerId,
            layerIndex,
            L"AegisWarp Permit Tunnel Interface",
            0,
            weight,
            persistent,
            &condition,
            1,
            filterIdOut);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterAddIpv4CidrRule(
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
        uint64_t* filterIdOut)
    {
        FWP_V4_ADDR_AND_MASK addrMask{};
        addrMask.addr = addressHostOrder & maskHostOrder;
        addrMask.mask = maskHostOrder;

        FWPM_FILTER_CONDITION0 conditions[3]{};
        uint32_t numConditions = 0;

        if (maskHostOrder != 0)
        {
            conditions[numConditions].fieldKey = FWPM_CONDITION_IP_REMOTE_ADDRESS;
            conditions[numConditions].matchType = FWP_MATCH_EQUAL;
            conditions[numConditions].conditionValue.type = FWP_V4_ADDR_MASK;
            conditions[numConditions].conditionValue.v4AddrMask = &addrMask;
            ++numConditions;
        }

        if (protocol >= 0 && protocol <= 255)
        {
            conditions[numConditions].fieldKey = FWPM_CONDITION_IP_PROTOCOL;
            conditions[numConditions].matchType = FWP_MATCH_EQUAL;
            conditions[numConditions].conditionValue.type = FWP_UINT8;
            conditions[numConditions].conditionValue.uint8 = static_cast<uint8_t>(protocol);
            ++numConditions;
        }

        if (remotePort > 0)
        {
            conditions[numConditions].fieldKey = FWPM_CONDITION_IP_REMOTE_PORT;
            conditions[numConditions].matchType = FWP_MATCH_EQUAL;
            conditions[numConditions].conditionValue.type = FWP_UINT16;
            conditions[numConditions].conditionValue.uint16 = remotePort;
            ++numConditions;
        }

        return AddFilterInternal(
            sessionHandle,
            providerId,
            sublayerId,
            layerIndex,
            action == 0 ? L"AegisWarp IPv4 Permit" : L"AegisWarp IPv4 Block",
            action,
            weight,
            persistent,
            numConditions > 0 ? conditions : nullptr,
            numConditions,
            filterIdOut);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterAddIpv6CidrRule(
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
        uint64_t* filterIdOut)
    {
        if (addressBytes16 == nullptr || prefixLength > 128)
        {
            return ERROR_INVALID_PARAMETER;
        }

        FWP_V6_ADDR_AND_MASK addrMask{};
        if (prefixLength > 0)
        {
            std::memcpy(addrMask.addr, addressBytes16, 16);
            const uint8_t fullBytes = prefixLength / 8;
            const uint8_t remBits = prefixLength % 8;
            if (fullBytes < 16)
            {
                if (remBits > 0)
                {
                    addrMask.addr[fullBytes] &= static_cast<uint8_t>(0xFFu << (8 - remBits));
                    if (fullBytes + 1 < 16)
                    {
                        std::memset(addrMask.addr + fullBytes + 1, 0, 16 - (fullBytes + 1));
                    }
                }
                else
                {
                    std::memset(addrMask.addr + fullBytes, 0, 16 - fullBytes);
                }
            }
            addrMask.prefixLength = prefixLength;
        }

        FWPM_FILTER_CONDITION0 conditions[3]{};
        uint32_t numConditions = 0;

        if (prefixLength > 0)
        {
            conditions[numConditions].fieldKey = FWPM_CONDITION_IP_REMOTE_ADDRESS;
            conditions[numConditions].matchType = FWP_MATCH_EQUAL;
            conditions[numConditions].conditionValue.type = FWP_V6_ADDR_MASK;
            conditions[numConditions].conditionValue.v6AddrMask = &addrMask;
            ++numConditions;
        }

        if (protocol >= 0 && protocol <= 255)
        {
            conditions[numConditions].fieldKey = FWPM_CONDITION_IP_PROTOCOL;
            conditions[numConditions].matchType = FWP_MATCH_EQUAL;
            conditions[numConditions].conditionValue.type = FWP_UINT8;
            conditions[numConditions].conditionValue.uint8 = static_cast<uint8_t>(protocol);
            ++numConditions;
        }

        if (remotePort > 0)
        {
            conditions[numConditions].fieldKey = FWPM_CONDITION_IP_REMOTE_PORT;
            conditions[numConditions].matchType = FWP_MATCH_EQUAL;
            conditions[numConditions].conditionValue.type = FWP_UINT16;
            conditions[numConditions].conditionValue.uint16 = remotePort;
            ++numConditions;
        }

        return AddFilterInternal(
            sessionHandle,
            providerId,
            sublayerId,
            layerIndex,
            action == 0 ? L"AegisWarp IPv6 Permit" : L"AegisWarp IPv6 Block",
            action,
            weight,
            persistent,
            numConditions > 0 ? conditions : nullptr,
            numConditions,
            filterIdOut);
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterAddAppRule(
        HANDLE sessionHandle,
        const GUID* providerId,
        const GUID* sublayerId,
        int32_t layerIndex,
        const wchar_t* applicationPath,
        int32_t action,
        uint64_t weight,
        BOOL persistent,
        uint64_t* filterIdOut)
    {
        if (applicationPath == nullptr || applicationPath[0] == L'\0')
        {
            return ERROR_INVALID_PARAMETER;
        }

        FWP_BYTE_BLOB* appIdBlob = nullptr;
        const DWORD appStatus = FwpmGetAppIdFromFileName0(applicationPath, &appIdBlob);
        if (appStatus != ERROR_SUCCESS)
        {
            return appStatus;
        }

        FWPM_FILTER_CONDITION0 condition{};
        condition.fieldKey = FWPM_CONDITION_ALE_APP_ID;
        condition.matchType = FWP_MATCH_EQUAL;
        condition.conditionValue.type = FWP_BYTE_BLOB_TYPE;
        condition.conditionValue.byteBlob = appIdBlob;

        const DWORD filterStatus = AddFilterInternal(
            sessionHandle,
            providerId,
            sublayerId,
            layerIndex,
            action == 0 ? L"AegisWarp App Permit" : L"AegisWarp App Block",
            action,
            weight,
            persistent,
            &condition,
            1,
            filterIdOut);

        if (appIdBlob != nullptr)
        {
            FwpmFreeMemory0(reinterpret_cast<void**>(&appIdBlob));
        }

        return filterStatus;
    }

    AEGIS_IPFILTER_STATUS __cdecl AegisIpFilterRemoveAllObjects(
        const GUID* dynamicProviderId,
        const GUID* dynamicSublayerId,
        const GUID* permanentProviderId,
        const GUID* permanentSublayerId,
        const GUID* splitProviderId,
        const GUID* splitSublayerId)
    {
        HANDLE engine = nullptr;
        const DWORD openStatus = FwpmEngineOpen0(nullptr, RPC_C_AUTHN_WINNT, nullptr, nullptr, &engine);
        if (openStatus != ERROR_SUCCESS)
        {
            return openStatus;
        }

        const DWORD txStatus = FwpmTransactionBegin0(engine, 0);
        if (txStatus != ERROR_SUCCESS)
        {
            FwpmEngineClose0(engine);
            return txStatus;
        }

        CleanupProviderAndSublayer(engine, dynamicProviderId, dynamicSublayerId);
        CleanupProviderAndSublayer(engine, permanentProviderId, permanentSublayerId);
        CleanupProviderAndSublayer(engine, splitProviderId, splitSublayerId);

        const DWORD commitStatus = FwpmTransactionCommit0(engine);
        if (commitStatus != ERROR_SUCCESS)
        {
            FwpmTransactionAbort0(engine);
        }

        FwpmEngineClose0(engine);
        return commitStatus;
    }
}
