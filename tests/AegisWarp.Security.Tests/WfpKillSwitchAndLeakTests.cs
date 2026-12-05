using AegisWarp.Common.Core;
using AegisWarp.Logging;
using AegisWarp.NetworkFilter;
using AegisWarp.OperatingSystems;
using AegisWarp.OperatingSystems.Contracts;
using Xunit;

namespace AegisWarp.Security.Tests;

public sealed class WfpKillSwitchAndLeakTests
{
    private sealed class FakeBfeChecker(bool isRunning) : IBfeHealthChecker
    {
        public Task<bool> IsBaseFilteringEngineRunningAsync(CancellationToken ct = default)
            => Task.FromResult(isRunning);
    }

    /// <summary>A recorded CIDR rule, with the parts a test needs to evaluate it like WFP would.</summary>
    private sealed record FakeCidrRule(
        WfpLayer Layer,
        WfpAction Action,
        ulong Weight,
        uint AddressHostOrder,
        uint MaskHostOrder,
        ushort RemotePort,
        int Protocol,
        bool IsIpv6,
        string Tag);

    private sealed class FakeWfpNativeClient : IWfpNativeClient
    {
        private nint _nextSession = 100;
        private ulong _nextFilter = 1;

        public List<(bool Dynamic, nint Handle)> CreatedSessions { get; } = [];
        public List<(Guid ProviderId, Guid SublayerId, ushort Weight, bool Persistent)> CreatedSublayers { get; } = [];
        public List<(Guid SublayerId, WfpLayer Layer, WfpAction Action, ulong Weight, string Tag)> AddedRules { get; } = [];
        public List<FakeCidrRule> CidrRules { get; } = [];
        public List<Guid> DestroyedProviders { get; } = [];
        public int CommitCount { get; private set; }

        public uint CreateSession(bool dynamicSession, out nint sessionHandle)
        {
            sessionHandle = _nextSession++;
            CreatedSessions.Add((dynamicSession, sessionHandle));
            return 0;
        }

        public uint DestroySession(nint sessionHandle) => 0;
        public uint BeginTransaction(nint sessionHandle) => 0;
        public uint CommitTransaction(nint sessionHandle) { CommitCount++; return 0; }
        public uint AbortTransaction(nint sessionHandle) => 0;
        public uint CreateProvider(nint sessionHandle, Guid providerId, string displayName, string description, bool persistent) => 0;

        public uint CreateSublayer(nint sessionHandle, Guid providerId, Guid sublayerId, string displayName, ushort weight, bool persistent)
        {
            CreatedSublayers.Add((sublayerId, sublayerId == WfpProviderIdentifiers.DynamicSublayerId ? WfpProviderIdentifiers.DynamicSublayerId : sublayerId, weight, persistent));
            return 0;
        }

        public uint DestroySublayerFilters(nint sessionHandle, Guid providerId, Guid sublayerId) => 0;

        public uint DestroyProvider(nint sessionHandle, Guid providerId, Guid sublayerId)
        {
            DestroyedProviders.Add(providerId);
            return 0;
        }

        public uint BlockLayer(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong weight, bool persistent, out ulong filterId)
        {
            filterId = _nextFilter++;
            AddedRules.Add((sublayerId, layer, WfpAction.Block, weight, $"BlockLayer:{layer}"));
            return 0;
        }

        public uint PermitLoopback(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong weight, bool persistent, out ulong filterId)
        {
            filterId = _nextFilter++;
            AddedRules.Add((sublayerId, layer, WfpAction.Permit, weight, "Loopback"));
            return 0;
        }

        public uint PermitDhcp(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong weight, bool persistent, out ulong filterId)
        {
            filterId = _nextFilter++;
            AddedRules.Add((sublayerId, layer, WfpAction.Permit, weight, "DHCP"));
            return 0;
        }

        public uint PermitNetworkInterface(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ulong interfaceLuid, ulong weight, bool persistent, out ulong filterId)
        {
            filterId = _nextFilter++;
            AddedRules.Add((sublayerId, layer, WfpAction.Permit, weight, $"IfLuid:{interfaceLuid}"));
            return 0;
        }

        public uint AddIpv4CidrRule(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, uint addressHostOrder, uint maskHostOrder, ushort remotePort, int protocol, WfpAction action, ulong weight, bool persistent, out ulong filterId)
        {
            filterId = _nextFilter++;
            string tag = $"V4:{addressHostOrder:X8}/{maskHostOrder:X8}:p{remotePort}/proto{protocol}";
            AddedRules.Add((sublayerId, layer, action, weight, tag));
            CidrRules.Add(new FakeCidrRule(layer, action, weight, addressHostOrder, maskHostOrder, remotePort, protocol, IsIpv6: false, tag));
            return 0;
        }

        public uint AddIpv6CidrRule(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, ReadOnlySpan<byte> addressBytes16, byte prefixLength, ushort remotePort, int protocol, WfpAction action, ulong weight, bool persistent, out ulong filterId)
        {
            filterId = _nextFilter++;
            string tag = $"V6/{prefixLength}:p{remotePort}/proto{protocol}";
            AddedRules.Add((sublayerId, layer, action, weight, tag));
            CidrRules.Add(new FakeCidrRule(layer, action, weight, 0, 0, remotePort, protocol, IsIpv6: true, tag));
            return 0;
        }

        public uint AddAppRule(nint sessionHandle, Guid providerId, Guid sublayerId, WfpLayer layer, string applicationPath, WfpAction action, ulong weight, bool persistent, out ulong filterId)
        {
            filterId = _nextFilter++;
            AddedRules.Add((sublayerId, layer, action, weight, $"App:{applicationPath}"));
            return 0;
        }

        public uint RemoveAllAegisObjects() => 0;
    }

    private sealed class FakeNetworkUtilClient : INetworkUtilNativeClient
    {
        public bool CurrentWeakSend { get; set; } = true;
        public bool CurrentWeakRecv { get; set; } = true;

        public uint GetBestInterfaceIndex(uint destIpv4NetworkOrder, out uint interfaceIndex) { interfaceIndex = 1; return 0; }
        public uint GetInterfaceMetric(ulong interfaceLuid, ushort addressFamily, out uint metric, out bool useAutomaticMetric) { metric = 15; useAutomaticMetric = true; return 0; }
        public uint SetInterfaceMetric(ulong interfaceLuid, ushort addressFamily, uint metric, bool useAutomaticMetric) => 0;
        public uint GetWeakHostSendReceive(ulong interfaceLuid, ushort addressFamily, out bool weakHostSend, out bool weakHostReceive)
        {
            weakHostSend = CurrentWeakSend;
            weakHostReceive = CurrentWeakRecv;
            return 0;
        }
        public uint SetWeakHostSendReceive(ulong interfaceLuid, ushort addressFamily, bool weakHostSend, bool weakHostReceive)
        {
            CurrentWeakSend = weakHostSend;
            CurrentWeakRecv = weakHostReceive;
            return 0;
        }
        public uint SetIpv6Forwarding(ulong interfaceLuid, bool enabled) => 0;
    }

    [Fact]
    public async Task KillSwitch_FailsSafely_WhenBfeServiceIsStopped()
    {
        var fakeNative = new FakeWfpNativeClient();
        using var firewall = new WfpFirewallEngine(fakeNative, new FakeBfeChecker(false), new InMemoryRingLogger(50));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            firewall.ApplyKillSwitchAsync(KillSwitchMode.Dynamic, allowLan: true, blockOutsideDns: true, blockIpv6Leaks: true, ["162.159.193.1"], [], []));
        Assert.Empty(fakeNative.CreatedSessions);
    }

    [Fact]
    public async Task DynamicAndPermanentKillSwitch_UseThreeTierWeightsAndLeakRules()
    {
        var fakeNative = new FakeWfpNativeClient();
        using var firewall = new WfpFirewallEngine(fakeNative, new FakeBfeChecker(true), new InMemoryRingLogger(100));

        await firewall.ApplyKillSwitchAsync(
            KillSwitchMode.Dynamic,
            allowLan: true,
            blockOutsideDns: true,
            blockIpv6Leaks: true,
            ["162.159.193.1"],
            [@"C:\Program Files\AegisWarp\AegisWarp.exe"],
            ["1.1.1.1"]);

        Assert.Single(fakeNative.CreatedSublayers);
        Assert.Equal(WfpProviderIdentifiers.DynamicSublayerWeight, fakeNative.CreatedSublayers[0].Weight);
        Assert.Contains(fakeNative.AddedRules, r => r.Tag == "Loopback" && r.Action == WfpAction.Permit);
        Assert.Contains(fakeNative.AddedRules, r => r.Tag == "DHCP" && r.Action == WfpAction.Permit);
        Assert.Contains(fakeNative.AddedRules, r => r.Tag == "V4:0A000000/FF000000:p0/proto-1" && r.Action == WfpAction.Permit); // 10.0.0.0/8 LAN
        Assert.Contains(fakeNative.AddedRules, r => r.Tag == "V4:00000000/00000000:p53/proto-1" && r.Action == WfpAction.Block); // DNS leak block
        Assert.Contains(fakeNative.AddedRules, r => r.Tag.StartsWith("App:", StringComparison.Ordinal) && r.Action == WfpAction.Permit && r.Weight == 16); // tunnel host stays usable
        Assert.Contains(fakeNative.AddedRules, r => r.Weight == 10 && r.Action == WfpAction.Permit); // system resolvers stay reachable
        Assert.Contains(fakeNative.AddedRules, r => r.Tag == "BlockLayer:AppAuthConnectV6" && r.Action == WfpAction.Block); // IPv6 leak block

        await firewall.ApplyKillSwitchAsync(
            KillSwitchMode.Permanent,
            allowLan: false,
            blockOutsideDns: true,
            blockIpv6Leaks: false,
            ["162.159.193.2"],
            [],
            []);

        Assert.Equal(WfpProviderIdentifiers.PermanentSublayerWeight, fakeNative.CreatedSublayers[1].Weight);
        Assert.True(fakeNative.CreatedSublayers[1].Persistent);

        await firewall.RemoveDynamicFiltersAsync();
        Assert.Contains(WfpProviderIdentifiers.DynamicProviderId, fakeNative.DestroyedProviders);
        Assert.DoesNotContain(WfpProviderIdentifiers.PermanentProviderId, fakeNative.DestroyedProviders);

        await firewall.RemovePermanentFiltersAsync();
        Assert.Contains(WfpProviderIdentifiers.PermanentProviderId, fakeNative.DestroyedProviders);
    }

    [Fact]
    public async Task CustomDnsServers_ArePermittedOnDnsPortUnderKillSwitch()
    {
        var fakeNative = new FakeWfpNativeClient();
        using var firewall = new WfpFirewallEngine(fakeNative, new FakeBfeChecker(true), new InMemoryRingLogger(100));

        await firewall.ApplyKillSwitchAsync(
            KillSwitchMode.Dynamic,
            allowLan: false,
            blockOutsideDns: true,
            blockIpv6Leaks: true,
            ["162.159.193.1"],
            [],
            ["1.1.1.1", "8.8.8.8"]);

        // 1.1.1.1 -> 0x01010101, 8.8.8.8 -> 0x08080808, both on TCP/UDP 53 above the DNS block (8).
        foreach (uint resolver in new[] { 0x01010101U, 0x08080808U })
        {
            Assert.Contains(fakeNative.AddedRules, r =>
                r.Action == WfpAction.Permit && r.Weight == 10 && r.Tag == $"V4:{resolver:X8}/FFFFFFFF:p53/proto6");
            Assert.Contains(fakeNative.AddedRules, r =>
                r.Action == WfpAction.Permit && r.Weight == 10 && r.Tag == $"V4:{resolver:X8}/FFFFFFFF:p53/proto17");
        }

        // The block itself still covers the whole address space on port 53.
        Assert.Contains(fakeNative.AddedRules, r =>
            r.Action == WfpAction.Block && r.Weight == 8 && r.Tag == "V4:00000000/00000000:p53/proto-1");
    }

    [Fact]
    public async Task ResolverPermits_DoNotOpenNonDnsPortsToResolverAddresses()
    {
        const int ProtocolTcp = 6;
        const int ProtocolUdp = 17;

        var fakeNative = new FakeWfpNativeClient();
        using var firewall = new WfpFirewallEngine(fakeNative, new FakeBfeChecker(true), new InMemoryRingLogger(100));

        await firewall.ApplyKillSwitchAsync(
            KillSwitchMode.Dynamic,
            allowLan: false,
            blockOutsideDns: true,
            blockIpv6Leaks: true,
            ["162.159.193.1"],
            [],
            ["1.1.1.1"]);

        // A resolver permit narrowed to port 53 keeps DNS working...
        Assert.True(IsPermitted(fakeNative.CidrRules, 0x01010101U, 53, ProtocolUdp));
        Assert.True(IsPermitted(fakeNative.CidrRules, 0x01010101U, 53, ProtocolTcp));

        // ...but must not become a bypass for 1.1.1.1:443 / 8.8.8.8:443 for blocked apps.
        Assert.False(IsPermitted(fakeNative.CidrRules, 0x01010101U, 443, ProtocolTcp));
        Assert.False(IsPermitted(fakeNative.CidrRules, 0x08080808U, 443, ProtocolTcp));
        Assert.False(IsPermitted(fakeNative.CidrRules, 0x01010101U, 853, ProtocolUdp));
    }

    [Fact]
    public async Task Ipv6LeakProtection_SkipsResolverV6PermitsButKeepsThemWhenDisabled()
    {
        const int ProtocolUdp = 17;
        const int ProtocolTcp = 6;

        var blockedNative = new FakeWfpNativeClient();
        using var blockedFirewall = new WfpFirewallEngine(blockedNative, new FakeBfeChecker(true), new InMemoryRingLogger(100));

        await blockedFirewall.ApplyKillSwitchAsync(
            KillSwitchMode.Dynamic,
            allowLan: false,
            blockOutsideDns: true,
            blockIpv6Leaks: true,
            [],
            [],
            ["2606:4700:4700::1111"]);

        // Blocking IPv6 leaks blocks the whole v6 connect layer at weight 2; a weight-10
        // resolver permit would punch a hole straight through it, so none are added.
        Assert.DoesNotContain(blockedNative.CidrRules, r =>
            r.Action == WfpAction.Permit && r.IsIpv6 && r.Weight == 10);
        Assert.Contains(blockedNative.AddedRules, r =>
            r.Action == WfpAction.Block && r.Tag == "BlockLayer:AppAuthConnectV6");

        var allowedNative = new FakeWfpNativeClient();
        using var allowedFirewall = new WfpFirewallEngine(allowedNative, new FakeBfeChecker(true), new InMemoryRingLogger(100));

        await allowedFirewall.ApplyKillSwitchAsync(
            KillSwitchMode.Dynamic,
            allowLan: false,
            blockOutsideDns: true,
            blockIpv6Leaks: false,
            [],
            [],
            ["2606:4700:4700::1111"]);

        Assert.Contains(allowedNative.CidrRules, r =>
            r.Action == WfpAction.Permit && r.IsIpv6 && r.Weight == 10 && r.Tag == $"V6/128:p53/proto{ProtocolUdp}");
        Assert.Contains(allowedNative.CidrRules, r =>
            r.Action == WfpAction.Permit && r.IsIpv6 && r.Weight == 10 && r.Tag == $"V6/128:p53/proto{ProtocolTcp}");
    }

    /// <summary>
    /// Approximates WFP evaluation for the recorded rules: does any permit rule match this
    /// address/port/protocol tuple? (The catch-all block wins whenever nothing matches.)
    /// </summary>
    private static bool IsPermitted(IReadOnlyList<FakeCidrRule> rules, uint addressHostOrder, ushort port, int protocol)
    {
        const int ProtocolAny = -1;

        foreach (FakeCidrRule rule in rules)
        {
            if (rule.IsIpv6 || rule.Action != WfpAction.Permit || rule.Layer != WfpLayer.AppAuthConnectV4)
            {
                continue;
            }

            if ((rule.AddressHostOrder & rule.MaskHostOrder) != (addressHostOrder & rule.MaskHostOrder))
            {
                continue;
            }

            if (rule.RemotePort != 0 && rule.RemotePort != port)
            {
                continue;
            }

            if (rule.Protocol != ProtocolAny && rule.Protocol != protocol)
            {
                continue;
            }

            return true;
        }

        return false;
    }

    [Fact]
    public async Task UserModeSplitTunnelBackend_RequiresNoKernelDriver_AndSupportsIncludeExclude()
    {
        var fakeNative = new FakeWfpNativeClient();
        using var backend = new UserModeSplitTunnelBackend(fakeNative, new InMemoryRingLogger(100));

        Assert.False(backend.RequiresKernelDriver);

        await backend.ApplyAsync(
            new SplitTunnelPolicy(SplitTunnelMode.Exclude, [@"C:\Games\game.exe"], ["10.20.30.0/24"], ["bank.example"]),
            tunnelInterfaceId: "42");

        Assert.Contains(fakeNative.AddedRules, r => r.Tag == @"App:C:\Games\game.exe" && r.Action == WfpAction.Permit);
        Assert.Contains(fakeNative.AddedRules, r => r.Tag == "V4:0A141E00/FFFFFF00:p0/proto-1" && r.Action == WfpAction.Permit);

        await backend.ApplyAsync(
            new SplitTunnelPolicy(SplitTunnelMode.Include, [@"C:\Apps\browser.exe"], [], []),
            tunnelInterfaceId: "42");

        Assert.Contains(fakeNative.AddedRules, r => r.Tag == "IfLuid:42" && r.Action == WfpAction.Permit);
        Assert.Contains(fakeNative.AddedRules, r => r.Tag == "BlockLayer:AppAuthConnectV4" && r.Action == WfpAction.Block);
    }

    [Fact]
    public async Task NetworkInterfacePolicyLease_RestoresWeakHostOnDispose()
    {
        var fakeUtil = new FakeNetworkUtilClient { CurrentWeakSend = true, CurrentWeakRecv = false };
        var manager = new NetworkInterfaceManager(fakeUtil, new InMemoryRingLogger(50));

        INetworkInterfacePolicyLease lease = await manager.AcquireTunnelPolicyLeaseAsync("123456", disableWeakHost: true);
        Assert.True(lease.WeakHostModified);
        Assert.False(fakeUtil.CurrentWeakSend);
        Assert.False(fakeUtil.CurrentWeakRecv);

        lease.Dispose();
        Assert.True(fakeUtil.CurrentWeakSend);
        Assert.False(fakeUtil.CurrentWeakRecv);
    }
}
