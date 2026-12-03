using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using AegisWarp.Logging.Contracts;
using AegisWarp.Native;
using AegisWarp.OperatingSystems.Contracts;

namespace AegisWarp.OperatingSystems;

public static unsafe partial class NetworkUtilNative
{
    public const string LibraryName = "AegisWarp.NetworkUtil";
    public const ushort AfInet = 2;
    public const ushort AfInet6 = 23;

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisNetworkUtilGetBestInterfaceIndex(
        uint destIpv4NetworkOrder,
        out uint interfaceIndexOut);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisNetworkUtilGetInterfaceMetric(
        ulong interfaceLuid,
        ushort addressFamily,
        out uint metricOut,
        out byte useAutomaticMetricOut);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisNetworkUtilSetInterfaceMetric(
        ulong interfaceLuid,
        ushort addressFamily,
        uint metric,
        byte useAutomaticMetric);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisNetworkUtilGetWeakHostSendReceive(
        ulong interfaceLuid,
        ushort addressFamily,
        out byte weakHostSendOut,
        out byte weakHostReceiveOut);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisNetworkUtilSetWeakHostSendReceive(
        ulong interfaceLuid,
        ushort addressFamily,
        byte weakHostSend,
        byte weakHostReceive);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisNetworkUtilSetIpv6Forwarding(
        ulong interfaceLuid,
        byte enabled);
}

public interface INetworkUtilNativeClient
{
    uint GetBestInterfaceIndex(uint destIpv4NetworkOrder, out uint interfaceIndex);
    uint GetInterfaceMetric(ulong interfaceLuid, ushort addressFamily, out uint metric, out bool useAutomaticMetric);
    uint SetInterfaceMetric(ulong interfaceLuid, ushort addressFamily, uint metric, bool useAutomaticMetric);
    uint GetWeakHostSendReceive(ulong interfaceLuid, ushort addressFamily, out bool weakHostSend, out bool weakHostReceive);
    uint SetWeakHostSendReceive(ulong interfaceLuid, ushort addressFamily, bool weakHostSend, bool weakHostReceive);
    uint SetIpv6Forwarding(ulong interfaceLuid, bool enabled);
}

public sealed class NativeNetworkUtilClient : INetworkUtilNativeClient
{
    static NativeNetworkUtilClient()
    {
        NativeBootstrap.Initialize(typeof(NativeNetworkUtilClient).Assembly);
    }

    public uint GetBestInterfaceIndex(uint destIpv4NetworkOrder, out uint interfaceIndex)
        => NetworkUtilNative.AegisNetworkUtilGetBestInterfaceIndex(destIpv4NetworkOrder, out interfaceIndex);

    public uint GetInterfaceMetric(ulong interfaceLuid, ushort addressFamily, out uint metric, out bool useAutomaticMetric)
    {
        uint status = NetworkUtilNative.AegisNetworkUtilGetInterfaceMetric(interfaceLuid, addressFamily, out metric, out byte autoByte);
        useAutomaticMetric = autoByte != 0;
        return status;
    }

    public uint SetInterfaceMetric(ulong interfaceLuid, ushort addressFamily, uint metric, bool useAutomaticMetric)
        => NetworkUtilNative.AegisNetworkUtilSetInterfaceMetric(interfaceLuid, addressFamily, metric, useAutomaticMetric ? (byte)1 : (byte)0);

    public uint GetWeakHostSendReceive(ulong interfaceLuid, ushort addressFamily, out bool weakHostSend, out bool weakHostReceive)
    {
        uint status = NetworkUtilNative.AegisNetworkUtilGetWeakHostSendReceive(interfaceLuid, addressFamily, out byte send, out byte recv);
        weakHostSend = send != 0;
        weakHostReceive = recv != 0;
        return status;
    }

    public uint SetWeakHostSendReceive(ulong interfaceLuid, ushort addressFamily, bool weakHostSend, bool weakHostReceive)
        => NetworkUtilNative.AegisNetworkUtilSetWeakHostSendReceive(
            interfaceLuid,
            addressFamily,
            weakHostSend ? (byte)1 : (byte)0,
            weakHostReceive ? (byte)1 : (byte)0);

    public uint SetIpv6Forwarding(ulong interfaceLuid, bool enabled)
        => NetworkUtilNative.AegisNetworkUtilSetIpv6Forwarding(interfaceLuid, enabled ? (byte)1 : (byte)0);
}

public sealed class NetworkInterfacePolicyLease : INetworkInterfacePolicyLease
{
    private readonly INetworkUtilNativeClient _native;
    private readonly ulong _luid;
    private readonly bool _originalWeakHostSend;
    private readonly bool _originalWeakHostReceive;
    private readonly IAegisLogger _logger;
    private int _disposed;

    public NetworkInterfacePolicyLease(
        string interfaceId,
        ulong luid,
        bool weakHostModified,
        bool originalWeakHostSend,
        bool originalWeakHostReceive,
        INetworkUtilNativeClient native,
        IAegisLogger logger)
    {
        InterfaceId = interfaceId;
        _luid = luid;
        WeakHostModified = weakHostModified;
        _originalWeakHostSend = originalWeakHostSend;
        _originalWeakHostReceive = originalWeakHostReceive;
        _native = native;
        _logger = logger;
    }

    public string InterfaceId { get; }
    public bool WeakHostModified { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (WeakHostModified && _luid != 0)
        {
            uint status = _native.SetWeakHostSendReceive(
                _luid,
                NetworkUtilNative.AfInet,
                _originalWeakHostSend,
                _originalWeakHostReceive);
            if (status != 0)
            {
                _logger.Warn("NetUtil", $"Failed to restore WeakHost setting on interface LUID {_luid} (status=0x{status:X8}).");
            }
            else
            {
                _logger.Info("NetUtil", $"Restored original WeakHost setting (Send={_originalWeakHostSend}, Recv={_originalWeakHostReceive}) on {InterfaceId}.");
            }
        }
    }
}

public sealed class NetworkInterfaceManager(
    INetworkUtilNativeClient nativeClient,
    IAegisLogger logger) : INetworkInterfaceManager
{
    public string? GetBestInterfaceId(string? excludedHardwareId = null)
    {
        // Probe 1.1.1.1 in network byte order (0x01010101)
        uint targetIpv4 = BitConverter.ToUInt32(IPAddress.Parse("1.1.1.1").GetAddressBytes(), 0);
        if (nativeClient.GetBestInterfaceIndex(targetIpv4, out uint bestIndex) == 0 && bestIndex != 0)
        {
            NetworkInterface? match = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(nic => nic.Supports(NetworkInterfaceComponent.IPv4)
                    && nic.GetIPProperties().GetIPv4Properties()?.Index == (int)bestIndex
                    && (excludedHardwareId is null || !string.Equals(nic.Id, excludedHardwareId, StringComparison.OrdinalIgnoreCase)));
            if (match is not null)
            {
                return match.Id;
            }
        }

        NetworkInterface? fallback = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(nic => nic.OperationalStatus == OperationalStatus.Up
                && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback
                && (excludedHardwareId is null || !string.Equals(nic.Id, excludedHardwareId, StringComparison.OrdinalIgnoreCase)));
        return fallback?.Id;
    }

    public Task<INetworkInterfacePolicyLease> AcquireTunnelPolicyLeaseAsync(string interfaceId, bool disableWeakHost, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ulong luid = ResolveInterfaceLuid(interfaceId);
        if (!disableWeakHost || luid == 0)
        {
            INetworkInterfacePolicyLease noop = new NetworkInterfacePolicyLease(interfaceId, luid, false, false, false, nativeClient, logger);
            return Task.FromResult(noop);
        }

        uint getStatus = nativeClient.GetWeakHostSendReceive(luid, NetworkUtilNative.AfInet, out bool origSend, out bool origRecv);
        if (getStatus != 0)
        {
            logger.Warn("NetUtil", $"Could not read WeakHost state for '{interfaceId}' (status=0x{getStatus:X8}).");
            INetworkInterfacePolicyLease fallback = new NetworkInterfacePolicyLease(interfaceId, luid, false, false, false, nativeClient, logger);
            return Task.FromResult(fallback);
        }

        bool modified = false;
        if (origSend || origRecv)
        {
            uint setStatus = nativeClient.SetWeakHostSendReceive(luid, NetworkUtilNative.AfInet, false, false);
            if (setStatus == 0)
            {
                modified = true;
                logger.Info("NetUtil", $"Disabled WeakHost on '{interfaceId}' (original Send={origSend}, Recv={origRecv}).");
            }
            else
            {
                logger.Warn("NetUtil", $"Failed to disable WeakHost on '{interfaceId}' (status=0x{setStatus:X8}).");
            }
        }

        INetworkInterfacePolicyLease lease = new NetworkInterfacePolicyLease(interfaceId, luid, modified, origSend, origRecv, nativeClient, logger);
        return Task.FromResult(lease);
    }

    public Task SetLowestMetricAsync(string interfaceId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ulong luid = ResolveInterfaceLuid(interfaceId);
        if (luid != 0)
        {
            nativeClient.SetInterfaceMetric(luid, NetworkUtilNative.AfInet, 1, useAutomaticMetric: false);
            nativeClient.SetInterfaceMetric(luid, NetworkUtilNative.AfInet6, 1, useAutomaticMetric: false);
        }
        return Task.CompletedTask;
    }

    public Task RestoreDefaultMetricAsync(string interfaceId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ulong luid = ResolveInterfaceLuid(interfaceId);
        if (luid != 0)
        {
            nativeClient.SetInterfaceMetric(luid, NetworkUtilNative.AfInet, 0, useAutomaticMetric: true);
            nativeClient.SetInterfaceMetric(luid, NetworkUtilNative.AfInet6, 0, useAutomaticMetric: true);
        }
        return Task.CompletedTask;
    }

    internal static ulong ResolveInterfaceLuid(string interfaceId)
    {
        if (ulong.TryParse(interfaceId, out ulong directLuid))
        {
            return directLuid;
        }
        return 0;
    }
}
