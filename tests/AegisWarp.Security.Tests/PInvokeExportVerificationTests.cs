using System.Net;
using System.Runtime.InteropServices;
using AegisWarp.NetworkFilter;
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

    [Fact]
    public void IpFilterNativeDll_AllowsZeroMaskCidrAndSublayerEnumerationWithoutBfeErrors()
    {
        var nativeClient = new NativeWfpClient();
        uint openStatus = nativeClient.CreateSession(dynamicSession: true, out nint session);
        if (openStatus == 5u) // ERROR_ACCESS_DENIED when running non-elevated
        {
            Assert.Equal(nint.Zero, session);
            return;
        }

        Assert.Equal(0u, openStatus);
        Assert.NotEqual(nint.Zero, session);

        try
        {
            Guid testProviderId = new("4A8D9B7E-6B1C-4D25-9E4C-7C8F1A229901");
            Guid testSublayerId = new("4A8D9B7E-6B1C-4D25-9E4C-7C8F1A229902");

            uint beginStatus = nativeClient.BeginTransaction(session);
            if (beginStatus == 5u) // ERROR_ACCESS_DENIED when running non-elevated
            {
                return;
            }

            Assert.Equal(0u, beginStatus);
            try
            {
                Assert.Equal(0u, nativeClient.CreateProvider(session, testProviderId, "AegisWarp Test", "Test", persistent: false));
                Assert.Equal(0u, nativeClient.CreateSublayer(session, testProviderId, testSublayerId, "AegisWarp Test Sublayer", 1001, persistent: false));
                Assert.Equal(0u, nativeClient.DestroySublayerFilters(session, testProviderId, testSublayerId));
                Assert.Equal(0u, nativeClient.AddIpv4CidrRule(session, testProviderId, testSublayerId, WfpLayer.AppAuthConnectV4, 0, 0, 53, -1, WfpAction.Block, 8, persistent: false, out _));
                Span<byte> zeroV6 = stackalloc byte[16];
                Assert.Equal(0u, nativeClient.AddIpv6CidrRule(session, testProviderId, testSublayerId, WfpLayer.AppAuthConnectV6, zeroV6, 0, 53, -1, WfpAction.Block, 8, persistent: false, out _));
            }
            finally
            {
                nativeClient.AbortTransaction(session);
            }
        }
        finally
        {
            nativeClient.DestroySession(session);
        }
    }
}
