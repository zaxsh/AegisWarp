using AegisWarp.Native;

namespace AegisWarp.NetworkFilter;

public interface IWfpNativeClient
{
    uint CreateSession(bool dynamicSession, out nint sessionHandle);
    uint DestroySession(nint sessionHandle);
    uint BeginTransaction(nint sessionHandle);
    uint CommitTransaction(nint sessionHandle);
    uint AbortTransaction(nint sessionHandle);
    uint CreateProvider(nint sessionHandle, Guid providerId, string displayName, string description, bool persistent);
    uint CreateSublayer(nint sessionHandle, Guid providerId, Guid sublayerId, string displayName, ushort weight, bool persistent);
    uint DestroySublayerFilters(nint sessionHandle, Guid providerId, Guid sublayerId);
    uint DestroyProvider(nint sessionHandle, Guid providerId, Guid sublayerId);
    uint BlockLayer(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong weight, bool persistent, out ulong filterId);
    uint PermitLoopback(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong weight, bool persistent, out ulong filterId);
    uint PermitDhcp(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong weight, bool persistent, out ulong filterId);
    uint PermitNetworkInterface(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong interfaceLuid, ulong weight, bool persistent, out ulong filterId);
    uint AddIpv4CidrRule(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, uint addressHostOrder, uint maskHostOrder, ushort remotePort, int protocol, WfpAction action, ulong weight, bool persistent, out ulong filterId);
    uint AddIpv6CidrRule(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ReadOnlySpan<byte> addressBytes16, byte prefixLength, ushort remotePort, int protocol, WfpAction action, ulong weight, bool persistent, out ulong filterId);
    uint AddAppRule(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, string applicationPath, WfpAction action, ulong weight, bool persistent, out ulong filterId);
    uint RemoveAllAegisObjects();
}

public sealed unsafe class NativeWfpClient : IWfpNativeClient
{
    static NativeWfpClient()
    {
        NativeBootstrap.Initialize(typeof(NativeWfpClient).Assembly);
    }

    public uint CreateSession(bool dynamicSession, out nint sessionHandle)
        => IpFilterNative.AegisIpFilterCreateSession(dynamicSession, out sessionHandle);

    public uint DestroySession(nint sessionHandle)
        => IpFilterNative.AegisIpFilterDestroySession(sessionHandle);

    public uint BeginTransaction(nint sessionHandle)
        => IpFilterNative.AegisIpFilterBeginTransaction(sessionHandle);

    public uint CommitTransaction(nint sessionHandle)
        => IpFilterNative.AegisIpFilterCommitTransaction(sessionHandle);

    public uint AbortTransaction(nint sessionHandle)
        => IpFilterNative.AegisIpFilterAbortTransaction(sessionHandle);

    public uint CreateProvider(nint sessionHandle, Guid providerId, string displayName, string description, bool persistent)
        => IpFilterNative.AegisIpFilterCreateProvider(sessionHandle, in providerId, displayName, description, persistent);

    public uint CreateSublayer(nint sessionHandle, Guid providerId, Guid sublayerId, string displayName, ushort weight, bool persistent)
        => IpFilterNative.AegisIpFilterCreateSublayer(sessionHandle, in providerId, in sublayerId, displayName, weight, persistent);

    public uint DestroySublayerFilters(nint sessionHandle, Guid providerId, Guid sublayerId)
        => IpFilterNative.AegisIpFilterDestroySublayerFilters(sessionHandle, in providerId, in sublayerId);

    public uint DestroyProvider(nint sessionHandle, Guid providerId, Guid sublayerId)
        => IpFilterNative.AegisIpFilterDestroyProvider(sessionHandle, in providerId, in sublayerId);

    public uint BlockLayer(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong weight, bool persistent, out ulong filterId)
        => IpFilterNative.AegisIpFilterBlockLayer(sessionHandle, in providerId, in sublayerId, (int)layer, weight, persistent, out filterId);

    public uint PermitLoopback(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong weight, bool persistent, out ulong filterId)
        => IpFilterNative.AegisIpFilterPermitLoopback(sessionHandle, in providerId, in sublayerId, (int)layer, weight, persistent, out filterId);

    public uint PermitDhcp(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong weight, bool persistent, out ulong filterId)
        => IpFilterNative.AegisIpFilterPermitDhcp(sessionHandle, in providerId, in sublayerId, (int)layer, weight, persistent, out filterId);

    public uint PermitNetworkInterface(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong interfaceLuid, ulong weight, bool persistent, out ulong filterId)
        => IpFilterNative.AegisIpFilterPermitNetworkInterface(sessionHandle, in providerId, in sublayerId, (int)layer, interfaceLuid, weight, persistent, out filterId);

    public uint AddIpv4CidrRule(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, uint addressHostOrder, uint maskHostOrder, ushort remotePort, int protocol, WfpAction action, ulong weight, bool persistent, out ulong filterId)
        => IpFilterNative.AegisIpFilterAddIpv4CidrRule(sessionHandle, in providerId, in sublayerId, (int)layer, addressHostOrder, maskHostOrder, remotePort, protocol, (int)action, weight, persistent, out filterId);

    public uint AddIpv6CidrRule(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ReadOnlySpan<byte> addressBytes16, byte prefixLength, ushort remotePort, int protocol, WfpAction action, ulong weight, bool persistent, out ulong filterId)
    {
        if (addressBytes16.Length < 16)
        {
            throw new ArgumentException("IPv6 address must be 16 bytes.", nameof(addressBytes16));
        }

        fixed (byte* ptr = addressBytes16)
        {
            return IpFilterNative.AegisIpFilterAddIpv6CidrRule(sessionHandle, in providerId, in sublayerId, (int)layer, ptr, prefixLength, remotePort, protocol, (int)action, weight, persistent, out filterId);
        }
    }

    public uint AddAppRule(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, string applicationPath, WfpAction action, ulong weight, bool persistent, out ulong filterId)
        => IpFilterNative.AegisIpFilterAddAppRule(sessionHandle, in providerId, in sublayerId, (int)layer, applicationPath, (int)action, weight, persistent, out filterId);

    public uint RemoveAllAegisObjects()
        => IpFilterNative.AegisIpFilterRemoveAllObjects(
            in WfpProviderIdentifiers.DynamicProviderId,
            in WfpProviderIdentifiers.DynamicSublayerId,
            in WfpProviderIdentifiers.PermanentProviderId,
            in WfpProviderIdentifiers.PermanentSublayerId,
            in WfpProviderIdentifiers.SplitTunnelProviderId,
            in WfpProviderIdentifiers.SplitTunnelSublayerId);
}
