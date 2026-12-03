using AegisWarp.Common.Core;
using AegisWarp.Engines.Contracts;
using AegisWarp.Engines.SmartRouter;
using AegisWarp.Logging;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AegisWarp.Engines.Tests;

public sealed class EngineCSmartRouterTests
{
    [Fact]
    public async Task SmartHybrid_PreservesNativeResidentialIpForSensitiveSites()
    {
        using var cache = new SqliteDomainRouteCache(":memory:");
        var router = new SmartRoutingEngine(cache, new InMemoryRingLogger());

        foreach (string domain in new[]
        {
            "www.turkiye.gov.tr",
            "online.garantibbva.com.tr",
            "auth.riotgames.com",
            "www.netflix.com",
            "checkout.paypal.com",
        })
        {
            DomainRoutingDecision decision = await router.EvaluateDomainAsync(domain, OperatingMode.SmartHybrid);
            Assert.Equal(RoutingEngineKind.Direct, decision.Engine);
        }
    }

    [Fact]
    public async Task SelfHealingRouter_EscalatesDpiBlackholeAndAntiVpnBlocks()
    {
        using var cache = new SqliteDomainRouteCache(":memory:");
        var router = new SmartRoutingEngine(cache, new InMemoryRingLogger());

        // 1. Direct -> DPI-Bypass on DPI RST
        DomainRoutingDecision d1 = await router.ReportAnomalyAsync(
            new ConnectionAnomalySignal("dpi-site.example", ConnectionAnomalyKind.TcpResetInjected, RoutingEngineKind.Direct, DateTime.UtcNow),
            OperatingMode.SmartHybrid);
        Assert.Equal(RoutingEngineKind.DpiBypass, d1.Engine);

        // Verify cached decision is returned on next evaluation
        DomainRoutingDecision eval1 = await router.EvaluateDomainAsync("dpi-site.example", OperatingMode.SmartHybrid);
        Assert.Equal(RoutingEngineKind.DpiBypass, eval1.Engine);

        // 2. Direct/DPI-Bypass -> AnycastTunnel on IP-level SYN blackhole
        DomainRoutingDecision d2 = await router.ReportAnomalyAsync(
            new ConnectionAnomalySignal("blackholed.example", ConnectionAnomalyKind.SynBlackhole, RoutingEngineKind.Direct, DateTime.UtcNow),
            OperatingMode.SmartHybrid);
        Assert.Equal(RoutingEngineKind.AnycastTunnel, d2.Engine);

        // 3. Zero-VPN-IP Accelerator mode NEVER escalates to AnycastTunnel
        DomainRoutingDecision d3 = await router.ReportAnomalyAsync(
            new ConnectionAnomalySignal("zero-vpn.example", ConnectionAnomalyKind.SynBlackhole, RoutingEngineKind.Direct, DateTime.UtcNow),
            OperatingMode.ZeroVpnIpAccelerator);
        Assert.Equal(RoutingEngineKind.DpiBypass, d3.Engine);

        // 4. Anti-VPN block on AnycastTunnel -> pins back to residential IP + DPI-Bypass
        DomainRoutingDecision d4 = await router.ReportAnomalyAsync(
            new ConnectionAnomalySignal("bank.example", ConnectionAnomalyKind.AntiVpnBlockDetected, RoutingEngineKind.AnycastTunnel, DateTime.UtcNow),
            OperatingMode.SmartHybrid);
        Assert.Equal(RoutingEngineKind.DpiBypass, d4.Engine);
    }

    [Fact]
    public async Task SqliteDomainRouteCache_PersistsAcrossReopenRespectsTtlAndOverrides()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"aegis_routes_{Guid.NewGuid():N}.db");
        try
        {
            using (var cache1 = new SqliteDomainRouteCache(dbPath))
            {
                await cache1.SetUserOverrideAsync("portal.example", DomainRouteOverride.AnycastTunnel);
                await cache1.UpsertAsync(new DomainRoutingDecision(
                    "expired.example",
                    RoutingEngineKind.DpiBypass,
                    "Old entry",
                    IsUserOverride: false,
                    DateTime.UtcNow.AddHours(-25),
                    DateTime.UtcNow.AddHours(-1)));
            }

            using (var cache2 = new SqliteDomainRouteCache(dbPath))
            {
                DomainRoutingDecision? pinned = await cache2.GetAsync("portal.example");
                Assert.NotNull(pinned);
                Assert.True(pinned!.IsUserOverride);
                Assert.Equal(RoutingEngineKind.AnycastTunnel, pinned.Engine);

                DomainRoutingDecision? expired = await cache2.GetAsync("expired.example");
                Assert.Null(expired);

                await cache2.ClearAsync();
                Assert.Null(await cache2.GetAsync("portal.example"));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }
        }
    }
}
