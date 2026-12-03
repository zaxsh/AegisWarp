using System.Net;
using System.Runtime.InteropServices;
using AegisWarp.OperatingSystems;
using Xunit;

namespace AegisWarp.Security.Tests;

public sealed class PInvokeExportVerificationTests
{
    private static readonly string[] ExpectedIpFilterExports =
    [
        "AegisIpFilterCreateSession",
        "AegisIpFilterDestroySession",
        "AegisIpFilterBeginTransaction",
        "AegisIpFilterCommitTransaction",
        "AegisIpFilterAbortTransaction",
        "AegisIpFilterCreateProvider",
        "AegisIpFilterCreateSublayer",
        "AegisIpFilterDestroySublayerFilters",
        "AegisIpFilterDestroyProvider",
        "AegisIpFilterDeleteFilterById",
        "AegisIpFilterBlockLayer",
        "AegisIpFilterPermitLoopback",
        "AegisIpFilterPermitDhcp",
        "AegisIpFilterPermitNetworkInterface",
        "AegisIpFilterAddIpv4CidrRule",
        "AegisIpFilterAddIpv6CidrRule",
        "AegisIpFilterAddAppRule",
        "AegisIpFilterRemoveAllObjects",
    ];

    private static readonly string[] ExpectedNetworkUtilExports =
    [
        "AegisNetworkUtilGetBestInterfaceIndex",
        "AegisNetworkUtilGetInterfaceMetric",
        "AegisNetworkUtilSetInterfaceMetric",
        "AegisNetworkUtilGetWeakHostSendReceive",
        "AegisNetworkUtilSetWeakHostSendReceive",
        "AegisNetworkUtilSetIpv6Forwarding",
    ];

    [Fact]
    public void IpFilterNativeDll_ContainsAll18ExpectedCExports()
    {
        string dllPath = Path.Combine(AppContext.BaseDirectory, "Resources", "AegisWarp.IPFilter.dll");
        Assert.True(File.Exists(dllPath), $"Expected staged native DLL at '{dllPath}'.");

        nint handle = NativeLibrary.Load(dllPath);
        try
        {
            foreach (string exportName in ExpectedIpFilterExports)
            {
                bool found = NativeLibrary.TryGetExport(handle, exportName, out nint addr);
                Assert.True(found && addr != nint.Zero, $"Missing export '{exportName}' in AegisWarp.IPFilter.dll.");
            }
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }

    [Fact]
    public void NetworkUtilNativeDll_ContainsAll6ExpectedCExports_AndRunsReadQuery()
    {
        string dllPath = Path.Combine(AppContext.BaseDirectory, "Resources", "AegisWarp.NetworkUtil.dll");
        Assert.True(File.Exists(dllPath), $"Expected staged native DLL at '{dllPath}'.");

        nint handle = NativeLibrary.Load(dllPath);
        try
        {
            foreach (string exportName in ExpectedNetworkUtilExports)
            {
                bool found = NativeLibrary.TryGetExport(handle, exportName, out nint addr);
                Assert.True(found && addr != nint.Zero, $"Missing export '{exportName}' in AegisWarp.NetworkUtil.dll.");
            }
        }
        finally
        {
            NativeLibrary.Free(handle);
        }

        // Non-elevated read check via [LibraryImport] P/Invoke wrapper
        var client = new NativeNetworkUtilClient();
        uint destNetworkOrder = BitConverter.ToUInt32(IPAddress.Parse("127.0.0.1").GetAddressBytes(), 0);
        uint status = client.GetBestInterfaceIndex(destNetworkOrder, out uint ifIndex);
        Assert.Equal(0u, status);
        Assert.True(ifIndex > 0);
    }
}
