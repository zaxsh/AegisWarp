using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using AegisWarp.Common.Core;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;

namespace AegisWarp.NetworkFilter;

public sealed class WfpFirewallEngine(
    IWfpNativeClient nativeClient,
    IBfeHealthChecker bfeHealthChecker,
    IAegisLogger logger) : IWfpFirewallEngine, IDisposable
{
    private const ushort DnsPort = 53;
    private const int ProtocolAny = -1;
    private const int ProtocolTcp = 6;
    private const int ProtocolUdp = 17;
    private const ulong ResolverPermitWeight = 10;
    private const ulong DnsBlockWeight = 8;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private nint _dynamicSessionHandle;
    private bool _disposed;

    public async Task ApplyKillSwitchAsync(
        KillSwitchMode mode,
        bool allowLan,
        bool blockOutsideDns,
        bool blockIpv6Leaks,
        IReadOnlyList<string> permitEndpoints,
        IReadOnlyList<string> permitApplicationPaths,
        IReadOnlyList<string> permitDnsServers,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(permitEndpoints);
        ArgumentNullException.ThrowIfNull(permitApplicationPaths);
        ArgumentNullException.ThrowIfNull(permitDnsServers);
        ct.ThrowIfCancellationRequested();

        if (mode == KillSwitchMode.Off)
        {
            await RemoveDynamicFiltersAsync(ct);
            await RemovePermanentFiltersAsync(ct);
            return;
        }

        if (!await bfeHealthChecker.IsBaseFilteringEngineRunningAsync(ct))
        {
            throw new InvalidOperationException("Base Filtering Engine (BFE) is not running; refusing to apply WFP rules.");
        }

        await _gate.WaitAsync(ct);
        try
        {
            bool isPermanent = mode == KillSwitchMode.Permanent;
            Guid providerId = isPermanent ? WfpProviderIdentifiers.PermanentProviderId : WfpProviderIdentifiers.DynamicProviderId;
            Guid sublayerId = isPermanent ? WfpProviderIdentifiers.PermanentSublayerId : WfpProviderIdentifiers.DynamicSublayerId;
            ushort sublayerWeight = isPermanent ? WfpProviderIdentifiers.PermanentSublayerWeight : WfpProviderIdentifiers.DynamicSublayerWeight;
            string label = isPermanent ? "AegisWarp Permanent Kill Switch" : "AegisWarp Dynamic Kill Switch";

            nint session = EnsureSession(isPermanent);
            bool inTx = false;
            try
            {
                ThrowIfFailed(nativeClient.BeginTransaction(session), "BeginTransaction");
                inTx = true;

                ThrowIfFailed(nativeClient.CreateProvider(session, providerId, label, label, isPermanent), "CreateProvider");
                ThrowIfFailed(nativeClient.CreateSublayer(session, providerId, sublayerId, label, sublayerWeight, isPermanent), "CreateSublayer");
                ThrowIfFailed(nativeClient.DestroySublayerFilters(session, providerId, sublayerId), "DestroySublayerFilters");

                // 1. Permit loopback & DHCP unconditionally
                ThrowIfFailed(nativeClient.PermitLoopback(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, 15, isPermanent, out _), "PermitLoopbackV4");
                ThrowIfFailed(nativeClient.PermitLoopback(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, 15, isPermanent, out _), "PermitLoopbackV6");
                ThrowIfFailed(nativeClient.PermitDhcp(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, 15, isPermanent, out _), "PermitDhcpV4");
                ThrowIfFailed(nativeClient.PermitDhcp(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, 15, isPermanent, out _), "PermitDhcpV6");

                // 2. Permit LAN RFC1918 + link-local + multicast if AllowLAN enabled
                if (allowLan)
                {
                    AddLanPermitRules(session, providerId, sublayerId, isPermanent);
                }

                // 3. Permit tunnel endpoints (Anycast relays / custom endpoints)
                foreach (string endpoint in permitEndpoints)
                {
                    AddEndpointPermitRule(session, providerId, sublayerId, endpoint, isPermanent);
                }

                // 3b. Permit the tunnel host process (local privacy proxy) so the
                //     only data path that can reach the internet stays usable.
                foreach (string applicationPath in permitApplicationPaths)
                {
                    AddApplicationPermitRule(session, providerId, sublayerId, applicationPath, isPermanent);
                }

                // 4. DNS leak protection: block port 53 outside loopback/tunnel,
                //    but keep the system's own resolvers reachable so that name
                //    resolution (and therefore the privacy proxy) keeps working.
                if (blockOutsideDns)
                {
                    AddSystemResolverPermitRules(session, providerId, sublayerId, isPermanent, permitDnsServers, blockIpv6Leaks);
                    AddBlockOutsideDnsRules(session, providerId, sublayerId, isPermanent);
                }

                // 5. IPv6 leak block or general catch-all block
                if (blockIpv6Leaks)
                {
                    ThrowIfFailed(nativeClient.PermitLoopback(session, providerId, sublayerId, WfpLayer.AppAuthRecvAcceptV6, 15, isPermanent, out _), "PermitLoopbackV6Inbound");
                    ThrowIfFailed(nativeClient.BlockLayer(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, 2, isPermanent, out _), "BlockIpv6Outbound");
                    ThrowIfFailed(nativeClient.BlockLayer(session, providerId, sublayerId, WfpLayer.AppAuthRecvAcceptV6, 2, isPermanent, out _), "BlockIpv6Inbound");
                }

                ThrowIfFailed(nativeClient.BlockLayer(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, 1, isPermanent, out _), "BlockIpv4CatchAll");
                if (!blockIpv6Leaks)
                {
                    ThrowIfFailed(nativeClient.BlockLayer(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, 1, isPermanent, out _), "BlockIpv6CatchAll");
                }

                ThrowIfFailed(nativeClient.CommitTransaction(session), "CommitTransaction");
                inTx = false;

                logger.Info("WFP", $"Applied {mode} WFP kill switch (AllowLan={allowLan}, BlockOutsideDns={blockOutsideDns}, BlockIpv6={blockIpv6Leaks}, Endpoints={permitEndpoints.Count}, Apps={permitApplicationPaths.Count}, DnsServers={permitDnsServers.Count}).");
            }
            catch
            {
                if (inTx)
                {
                    nativeClient.AbortTransaction(session);
                }
                if (isPermanent)
                {
                    nativeClient.DestroySession(session);
                }
                throw;
            }

            if (isPermanent)
            {
                nativeClient.DestroySession(session);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveDynamicFiltersAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await _gate.WaitAsync(ct);
        try
        {
            if (_dynamicSessionHandle != nint.Zero)
            {
                bool inTx = false;
                try
                {
                    if (nativeClient.BeginTransaction(_dynamicSessionHandle) == 0)
                    {
                        inTx = true;
                    }

                    nativeClient.DestroyProvider(_dynamicSessionHandle, WfpProviderIdentifiers.DynamicProviderId, WfpProviderIdentifiers.DynamicSublayerId);

                    if (inTx)
                    {
                        nativeClient.CommitTransaction(_dynamicSessionHandle);
                        inTx = false;
                    }
                }
                catch
                {
                    if (inTx)
                    {
                        nativeClient.AbortTransaction(_dynamicSessionHandle);
                    }
                    throw;
                }
                finally
                {
                    nativeClient.DestroySession(_dynamicSessionHandle);
                    _dynamicSessionHandle = nint.Zero;
                }
            }
            logger.Info("WFP", "Removed dynamic WFP kill switch filters.");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemovePermanentFiltersAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await _gate.WaitAsync(ct);
        try
        {
            uint openStatus = nativeClient.CreateSession(dynamicSession: false, out nint session);
            if (openStatus != 0 || session == nint.Zero)
            {
                return;
            }

            try
            {
                nativeClient.BeginTransaction(session);
                nativeClient.DestroyProvider(session, WfpProviderIdentifiers.PermanentProviderId, WfpProviderIdentifiers.PermanentSublayerId);
                nativeClient.CommitTransaction(session);
            }
            finally
            {
                nativeClient.DestroySession(session);
            }
            logger.Info("WFP", "Removed permanent WFP kill switch filters.");
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        if (_dynamicSessionHandle != nint.Zero)
        {
            nativeClient.DestroySession(_dynamicSessionHandle);
            _dynamicSessionHandle = nint.Zero;
        }
        _gate.Dispose();
    }

    private nint EnsureSession(bool isPermanent)
    {
        if (!isPermanent && _dynamicSessionHandle != nint.Zero)
        {
            return _dynamicSessionHandle;
        }

        ThrowIfFailed(nativeClient.CreateSession(!isPermanent, out nint session), "CreateSession");
        if (!isPermanent)
        {
            _dynamicSessionHandle = session;
        }
        return session;
    }

    private void AddApplicationPermitRule(nint session, Guid providerId, Guid sublayerId, string applicationPath, bool isPermanent)
    {
        if (string.IsNullOrWhiteSpace(applicationPath) || !Path.IsPathFullyQualified(applicationPath))
        {
            return;
        }

        // Weight 16 sits above the DNS block (8) and the catch-all block (1):
        // the tunnel host must keep its egress, everything else stays blocked.
        ThrowIfFailed(nativeClient.AddAppRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, applicationPath, WfpAction.Permit, 16, isPermanent, out _), "PermitAppV4");
        ThrowIfFailed(nativeClient.AddAppRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, applicationPath, WfpAction.Permit, 16, isPermanent, out _), "PermitAppV6");
        logger.Info("WFP", $"Permitted tunnel host application '{applicationPath}' through the kill switch.");
    }

    private void AddSystemResolverPermitRules(
        nint session,
        Guid providerId,
        Guid sublayerId,
        bool isPermanent,
        IReadOnlyList<string> permitDnsServers,
        bool blockIpv6Leaks)
    {
        // Windows performs name resolution in the DNS Client service, not in the
        // tunnel host process, so an application permit alone cannot keep DNS alive.
        // The permits are deliberately narrowed to TCP/UDP 53: a port/protocol-any
        // permit for a well-known resolver (1.1.1.1, 8.8.8.8, 2606:4700:4700::1111)
        // would also hand a blocked application an unrestricted path to that same
        // address on any other port (for example HTTPS 443), defeating the block.
        int permitted = 0;
        Span<byte> addressBytes = stackalloc byte[16];

        // 1. Explicitly configured (custom) DNS servers. NRPT directs the OS
        //    resolver at these addresses, so the DNS block at weight 8 would
        //    otherwise black out every name lookup the user asked for.
        foreach (string server in permitDnsServers)
        {
            if (TryParseIpv4Cidr(server, out uint dnsAddress, out uint dnsMask))
            {
                AddDnsResolverPermitRulesV4(session, providerId, sublayerId, isPermanent, dnsAddress, dnsMask);
                permitted++;
                continue;
            }

            if (IPAddress.TryParse(server.Trim(), out IPAddress? dnsIp)
                && dnsIp.AddressFamily == AddressFamily.InterNetworkV6
                && !dnsIp.IsIPv6LinkLocal
                && !blockIpv6Leaks)
            {
                addressBytes.Clear();
                dnsIp.TryWriteBytes(addressBytes, out _);
                AddDnsResolverPermitRulesV6(session, providerId, sublayerId, isPermanent, addressBytes, 128);
                permitted++;
            }
        }

        // 2. The DNS servers the NICs actually hand out through DHCP. These change
        //    whenever the machine moves between networks, so they are re-enumerated
        //    on every apply (see the NetworkAddressChanged re-apply in the side effects).
        foreach (IPAddress address in EnumerateSystemResolvers())
        {
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] octets = address.GetAddressBytes();
                uint hostOrder = ((uint)octets[0] << 24) | ((uint)octets[1] << 16) | ((uint)octets[2] << 8) | octets[3];
                AddDnsResolverPermitRulesV4(session, providerId, sublayerId, isPermanent, hostOrder, 0xFFFFFFFFU);
                permitted++;
            }
            else if (address.AddressFamily == AddressFamily.InterNetworkV6 && !address.IsIPv6LinkLocal && !blockIpv6Leaks)
            {
                addressBytes.Clear();
                address.TryWriteBytes(addressBytes, out _);
                AddDnsResolverPermitRulesV6(session, providerId, sublayerId, isPermanent, addressBytes, 128);
                permitted++;
            }
        }

        logger.Info("WFP", $"Permitted {permitted} DNS resolver address(es) on TCP/UDP 53 through the kill switch (BlockIpv6={blockIpv6Leaks}).");
    }

    private void AddDnsResolverPermitRulesV4(nint session, Guid providerId, Guid sublayerId, bool isPermanent, uint addressHostOrder, uint maskHostOrder)
    {
        ThrowIfFailed(nativeClient.AddIpv4CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, addressHostOrder, maskHostOrder, DnsPort, ProtocolTcp, WfpAction.Permit, ResolverPermitWeight, isPermanent, out _), "PermitResolverV4Tcp");
        ThrowIfFailed(nativeClient.AddIpv4CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, addressHostOrder, maskHostOrder, DnsPort, ProtocolUdp, WfpAction.Permit, ResolverPermitWeight, isPermanent, out _), "PermitResolverV4Udp");
    }

    private void AddDnsResolverPermitRulesV6(nint session, Guid providerId, Guid sublayerId, bool isPermanent, ReadOnlySpan<byte> addressBytes16, byte prefixLength)
    {
        ThrowIfFailed(nativeClient.AddIpv6CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, addressBytes16, prefixLength, DnsPort, ProtocolTcp, WfpAction.Permit, ResolverPermitWeight, isPermanent, out _), "PermitResolverV6Tcp");
        ThrowIfFailed(nativeClient.AddIpv6CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, addressBytes16, prefixLength, DnsPort, ProtocolUdp, WfpAction.Permit, ResolverPermitWeight, isPermanent, out _), "PermitResolverV6Udp");
    }

    private static IReadOnlyList<IPAddress> EnumerateSystemResolvers()
    {
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            return [];
        }

        HashSet<IPAddress> seen = [];
        List<IPAddress> resolvers = [];
        foreach (NetworkInterface nic in interfaces)
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            IPAddressCollection addresses;
            try
            {
                addresses = nic.GetIPProperties().DnsAddresses;
            }
            catch (NetworkInformationException)
            {
                continue;
            }

            foreach (IPAddress address in addresses)
            {
                if (!IPAddress.IsLoopback(address) && seen.Add(address))
                {
                    resolvers.Add(address);
                }
            }
        }

        return resolvers;
    }

    private void AddBlockOutsideDnsRules(nint session, Guid providerId, Guid sublayerId, bool isPermanent)
    {
        // The block keeps protocol "any" so it covers DNS over UDP and TCP alike;
        // the resolver permits above only open TCP/UDP 53 for specific addresses.
        ThrowIfFailed(nativeClient.AddIpv4CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, 0, 0, DnsPort, ProtocolAny, WfpAction.Block, DnsBlockWeight, isPermanent, out _), "BlockOutsideDnsV4");
        Span<byte> zeroV6 = stackalloc byte[16];
        ThrowIfFailed(nativeClient.AddIpv6CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, zeroV6, 0, DnsPort, ProtocolAny, WfpAction.Block, DnsBlockWeight, isPermanent, out _), "BlockOutsideDnsV6");
    }

    private void AddLanPermitRules(nint session, Guid providerId, Guid sublayerId, bool isPermanent)
    {
        // RFC1918 + APIPA + Multicast/Broadcast
        (uint addr, uint mask)[] v4Lan =
        [
            (0x0A000000U, 0xFF000000U), // 10.0.0.0/8
            (0xAC100000U, 0xFFF00000U), // 172.16.0.0/12
            (0xC0A80000U, 0xFFFF0000U), // 192.168.0.0/16
            (0xA9FE0000U, 0xFFFF0000U), // 169.254.0.0/16
            (0xE0000000U, 0xF0000000U), // 224.0.0.0/4
            (0xFFFFFFFFU, 0xFFFFFFFFU), // 255.255.255.255/32
        ];

        foreach ((uint addr, uint mask) in v4Lan)
        {
            ThrowIfFailed(nativeClient.AddIpv4CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, addr, mask, 0, -1, WfpAction.Permit, 14, isPermanent, out _), "PermitLanV4");
        }

        // Link-local fe80::/10 and ULA fc00::/7
        Span<byte> linkLocal = stackalloc byte[16];
        linkLocal[0] = 0xFE;
        linkLocal[1] = 0x80;
        ThrowIfFailed(nativeClient.AddIpv6CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, linkLocal, 10, 0, -1, WfpAction.Permit, 14, isPermanent, out _), "PermitLanV6LinkLocal");

        Span<byte> ula = stackalloc byte[16];
        ula[0] = 0xFC;
        ThrowIfFailed(nativeClient.AddIpv6CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, ula, 7, 0, -1, WfpAction.Permit, 14, isPermanent, out _), "PermitLanV6Ula");
    }

    private void AddEndpointPermitRule(nint session, Guid providerId, Guid sublayerId, string endpoint, bool isPermanent)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return;
        }

        if (!TryParseIpv4Cidr(endpoint, out uint addr, out uint mask))
        {
            if (IPAddress.TryParse(endpoint.Trim(), out IPAddress? ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                Span<byte> bytes = stackalloc byte[16];
                ip.TryWriteBytes(bytes, out _);
                ThrowIfFailed(nativeClient.AddIpv6CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV6, bytes, 128, 0, -1, WfpAction.Permit, 13, isPermanent, out _), "PermitEndpointV6");
            }
            return;
        }

        ThrowIfFailed(nativeClient.AddIpv4CidrRule(session, providerId, sublayerId, WfpLayer.AppAuthConnectV4, addr, mask, 0, -1, WfpAction.Permit, 13, isPermanent, out _), "PermitEndpointV4");
    }

    internal static bool TryParseIpv4Cidr(string value, out uint addressHostOrder, out uint maskHostOrder)
    {
        addressHostOrder = 0;
        maskHostOrder = 0xFFFFFFFFU;
        string trimmed = value.Trim();
        int slash = trimmed.IndexOf('/');
        string ipPart = slash >= 0 ? trimmed[..slash] : trimmed;

        if (!IPAddress.TryParse(ipPart, out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        byte[] octets = ip.GetAddressBytes();
        addressHostOrder = ((uint)octets[0] << 24) | ((uint)octets[1] << 16) | ((uint)octets[2] << 8) | octets[3];

        if (slash >= 0)
        {
            if (!int.TryParse(trimmed[(slash + 1)..], out int prefix) || prefix < 0 || prefix > 32)
            {
                return false;
            }

            maskHostOrder = prefix == 0 ? 0U : 0xFFFFFFFFU << (32 - prefix);
            addressHostOrder &= maskHostOrder;
        }

        return true;
    }

    private static void ThrowIfFailed(uint status, string operation)
    {
        if (status != 0)
        {
            throw new InvalidOperationException($"WFP operation '{operation}' failed with Win32 status 0x{status:X8}.");
        }
    }
}
