#include "aegis_network_util.h"

#include <ws2ipdef.h>
#include <iphlpapi.h>
#include <netioapi.h>

namespace
{
    DWORD GetIpInterfaceRowByLuid(uint64_t interfaceLuid, uint16_t addressFamily, MIB_IPINTERFACE_ROW* rowOut)
    {
        if (rowOut == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        if (addressFamily != AF_INET && addressFamily != AF_INET6)
        {
            return ERROR_INVALID_PARAMETER;
        }

        InitializeIpInterfaceEntry(rowOut);
        rowOut->Family = addressFamily;
        rowOut->InterfaceLuid.Value = interfaceLuid;
        return GetIpInterfaceEntry(rowOut);
    }

    DWORD ApplyIpInterfaceRow(MIB_IPINTERFACE_ROW* row)
    {
        if (row == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        // Windows requires SitePrefixLength = 0 on IPv4 before SetIpInterfaceEntry.
        if (row->Family == AF_INET)
        {
            row->SitePrefixLength = 0;
        }

        return SetIpInterfaceEntry(row);
    }
}

extern "C"
{
    uint32_t __cdecl AegisNetworkUtilGetBestInterfaceIndex(
        uint32_t destIpv4NetworkOrder,
        uint32_t* interfaceIndexOut)
    {
        if (interfaceIndexOut == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        DWORD idx = 0;
        const DWORD status = GetBestInterface(destIpv4NetworkOrder, &idx);
        if (status == NO_ERROR)
        {
            *interfaceIndexOut = static_cast<uint32_t>(idx);
        }
        return static_cast<uint32_t>(status);
    }

    uint32_t __cdecl AegisNetworkUtilGetInterfaceMetric(
        uint64_t interfaceLuid,
        uint16_t addressFamily,
        uint32_t* metricOut,
        uint8_t* useAutomaticMetricOut)
    {
        if (metricOut == nullptr || useAutomaticMetricOut == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        MIB_IPINTERFACE_ROW row{};
        const DWORD status = GetIpInterfaceRowByLuid(interfaceLuid, addressFamily, &row);
        if (status == NO_ERROR)
        {
            *metricOut = row.Metric;
            *useAutomaticMetricOut = row.UseAutomaticMetric ? 1 : 0;
        }
        return static_cast<uint32_t>(status);
    }

    uint32_t __cdecl AegisNetworkUtilSetInterfaceMetric(
        uint64_t interfaceLuid,
        uint16_t addressFamily,
        uint32_t metric,
        uint8_t useAutomaticMetric)
    {
        MIB_IPINTERFACE_ROW row{};
        const DWORD status = GetIpInterfaceRowByLuid(interfaceLuid, addressFamily, &row);
        if (status != NO_ERROR)
        {
            return static_cast<uint32_t>(status);
        }

        row.UseAutomaticMetric = useAutomaticMetric != 0 ? TRUE : FALSE;
        if (!row.UseAutomaticMetric)
        {
            row.Metric = metric;
        }
        return static_cast<uint32_t>(ApplyIpInterfaceRow(&row));
    }

    uint32_t __cdecl AegisNetworkUtilGetWeakHostSendReceive(
        uint64_t interfaceLuid,
        uint16_t addressFamily,
        uint8_t* weakHostSendOut,
        uint8_t* weakHostReceiveOut)
    {
        if (weakHostSendOut == nullptr || weakHostReceiveOut == nullptr)
        {
            return ERROR_INVALID_PARAMETER;
        }

        MIB_IPINTERFACE_ROW row{};
        const DWORD status = GetIpInterfaceRowByLuid(interfaceLuid, addressFamily, &row);
        if (status == NO_ERROR)
        {
            *weakHostSendOut = row.WeakHostSend ? 1 : 0;
            *weakHostReceiveOut = row.WeakHostReceive ? 1 : 0;
        }
        return static_cast<uint32_t>(status);
    }

    uint32_t __cdecl AegisNetworkUtilSetWeakHostSendReceive(
        uint64_t interfaceLuid,
        uint16_t addressFamily,
        uint8_t weakHostSend,
        uint8_t weakHostReceive)
    {
        MIB_IPINTERFACE_ROW row{};
        const DWORD status = GetIpInterfaceRowByLuid(interfaceLuid, addressFamily, &row);
        if (status != NO_ERROR)
        {
            return static_cast<uint32_t>(status);
        }

        row.WeakHostSend = weakHostSend != 0 ? TRUE : FALSE;
        row.WeakHostReceive = weakHostReceive != 0 ? TRUE : FALSE;
        return static_cast<uint32_t>(ApplyIpInterfaceRow(&row));
    }

    uint32_t __cdecl AegisNetworkUtilSetIpv6Forwarding(
        uint64_t interfaceLuid,
        uint8_t enabled)
    {
        MIB_IPINTERFACE_ROW row{};
        const DWORD status = GetIpInterfaceRowByLuid(interfaceLuid, AF_INET6, &row);
        if (status != NO_ERROR)
        {
            return static_cast<uint32_t>(status);
        }

        row.ForwardingEnabled = enabled != 0 ? TRUE : FALSE;
        return static_cast<uint32_t>(ApplyIpInterfaceRow(&row));
    }
}
