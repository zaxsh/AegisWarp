using System.Runtime.InteropServices;

namespace AegisWarp.NetworkFilter;

public static unsafe partial class IpFilterNative
{
    public const string LibraryName = "AegisWarp.IPFilter";

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterCreateSession(
        [MarshalAs(UnmanagedType.Bool)] bool dynamicSession,
        out nint sessionHandle);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterDestroySession(nint sessionHandle);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterBeginTransaction(nint sessionHandle);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterCommitTransaction(nint sessionHandle);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterAbortTransaction(nint sessionHandle);

    [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterCreateProvider(
        nint sessionHandle,
        in Guid providerId,
        string displayName,
        string description,
        [MarshalAs(UnmanagedType.Bool)] bool persistent);

    [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterCreateSublayer(
        nint sessionHandle,
        in Guid providerId,
        in Guid sublayerId,
        string displayName,
        ushort weight,
        [MarshalAs(UnmanagedType.Bool)] bool persistent);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterDestroySublayerFilters(
        nint sessionHandle,
        in Guid providerId,
        in Guid sublayerId);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterDestroyProvider(
        nint sessionHandle,
        in Guid providerId,
        in Guid sublayerId);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterDeleteFilterById(
        nint sessionHandle,
        ulong filterId);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterBlockLayer(
        nint sessionHandle,
        in Guid providerId,
        in Guid sublayerId,
        int layerIndex,
        ulong weight,
        [MarshalAs(UnmanagedType.Bool)] bool persistent,
        out ulong filterIdOut);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterPermitLoopback(
        nint sessionHandle,
        in Guid providerId,
        in Guid sublayerId,
        int layerIndex,
        ulong weight,
        [MarshalAs(UnmanagedType.Bool)] bool persistent,
        out ulong filterIdOut);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterPermitDhcp(
        nint sessionHandle,
        in Guid providerId,
        in Guid sublayerId,
        int layerIndex,
        ulong weight,
        [MarshalAs(UnmanagedType.Bool)] bool persistent,
        out ulong filterIdOut);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterPermitNetworkInterface(
        nint sessionHandle,
        in Guid providerId,
        in Guid sublayerId,
        int layerIndex,
        ulong interfaceLuid,
        ulong weight,
        [MarshalAs(UnmanagedType.Bool)] bool persistent,
        out ulong filterIdOut);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterAddIpv4CidrRule(
        nint sessionHandle,
        in Guid providerId,
        in Guid sublayerId,
        int layerIndex,
        uint addressHostOrder,
        uint maskHostOrder,
        ushort remotePort,
        int protocol,
        int action,
        ulong weight,
        [MarshalAs(UnmanagedType.Bool)] bool persistent,
        out ulong filterIdOut);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterAddIpv6CidrRule(
        nint sessionHandle,
        in Guid providerId,
        in Guid sublayerId,
        int layerIndex,
        byte* addressBytes16,
        byte prefixLength,
        ushort remotePort,
        int protocol,
        int action,
        ulong weight,
        [MarshalAs(UnmanagedType.Bool)] bool persistent,
        out ulong filterIdOut);

    [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterAddAppRule(
        nint sessionHandle,
        in Guid providerId,
        in Guid sublayerId,
        int layerIndex,
        string applicationPath,
        int action,
        ulong weight,
        [MarshalAs(UnmanagedType.Bool)] bool persistent,
        out ulong filterIdOut);

    [LibraryImport(LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    public static partial uint AegisIpFilterRemoveAllObjects(
        in Guid dynamicProviderId,
        in Guid dynamicSublayerId,
        in Guid permanentProviderId,
        in Guid permanentSublayerId,
        in Guid splitProviderId,
        in Guid splitSublayerId);
}
