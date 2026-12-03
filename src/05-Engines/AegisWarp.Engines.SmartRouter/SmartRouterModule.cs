using AegisWarp.Common.Core;
using AegisWarp.Engines.Contracts;
using AegisWarp.Logging.Contracts;
using Autofac;

namespace AegisWarp.Engines.SmartRouter;

public sealed class SmartRoutingEngine(
    IDomainRouteCache cache,
    IAegisLogger logger) : ISmartRoutingEngine
{
    private static readonly TimeSpan LearnedDecisionTtl = TimeSpan.FromHours(24);

    public async Task<DomainRoutingDecision> EvaluateDomainAsync(
        string domain,
        OperatingMode mode,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        string normalized = domain.Trim().TrimEnd('.').ToLowerInvariant();

        DomainRoutingDecision? cached = await cache.GetAsync(normalized, ct);
        if (cached is not null)
        {
            if (mode == OperatingMode.ZeroVpnIpAccelerator && cached.Engine == RoutingEngineKind.AnycastTunnel)
            {
                return cached with
                {
                    Engine = RoutingEngineKind.DpiBypass,
                    Reason = "Clamped to DPI-Bypass (Zero-VPN-IP Accelerator mode)",
                };
            }

            return cached;
        }

        if (mode == OperatingMode.FullAnycastPrivacy)
        {
            return new DomainRoutingDecision(
                normalized,
                RoutingEngineKind.AnycastTunnel,
                "Full Anycast Privacy mode",
                IsUserOverride: false,
                DateTime.UtcNow);
        }

        if (ResidentialIpAllowlistCatalog.TryMatchSensitiveCategory(normalized, out string? category))
        {
            return new DomainRoutingDecision(
                normalized,
                RoutingEngineKind.Direct,
                $"Residential IP preserved ({category})",
                IsUserOverride: false,
                DateTime.UtcNow);
        }

        return new DomainRoutingDecision(
            normalized,
            RoutingEngineKind.Direct,
            "Default clean direct path",
            IsUserOverride: false,
            DateTime.UtcNow);
    }

    public async Task<DomainRoutingDecision> ReportAnomalyAsync(
        ConnectionAnomalySignal signal,
        OperatingMode mode,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        string normalized = signal.Domain.Trim().TrimEnd('.').ToLowerInvariant();

        RoutingEngineKind nextEngine;
        string reason;

        switch (signal.Kind)
        {
            case ConnectionAnomalyKind.AntiVpnBlockDetected:
                nextEngine = RoutingEngineKind.DpiBypass;
                reason = "Anti-VPN block detected; pinned to residential IP + DPI-Bypass";
                break;

            case ConnectionAnomalyKind.SynBlackhole:
                nextEngine = mode == OperatingMode.ZeroVpnIpAccelerator
                    ? RoutingEngineKind.DpiBypass
                    : RoutingEngineKind.AnycastTunnel;
                reason = mode == OperatingMode.ZeroVpnIpAccelerator
                    ? "IP blackhole detected (Zero-VPN-IP mode kept on DPI-Bypass)"
                    : "IP-level blackhole detected; escalated to Engine B Anycast tunnel";
                break;

            case ConnectionAnomalyKind.TcpResetInjected:
            case ConnectionAnomalyKind.TlsHandshakeTimeout:
            case ConnectionAnomalyKind.DnsPoisonedOrNxDomain:
                if (signal.CurrentEngine == RoutingEngineKind.Direct)
                {
                    nextEngine = RoutingEngineKind.DpiBypass;
                    reason = $"DPI/DNS anomaly ({signal.Kind}) on Direct; escalated to Engine A DPI-Bypass";
                }
                else if (signal.CurrentEngine == RoutingEngineKind.DpiBypass)
                {
                    nextEngine = mode == OperatingMode.ZeroVpnIpAccelerator
                        ? RoutingEngineKind.DpiBypass
                        : RoutingEngineKind.AnycastTunnel;
                    reason = mode == OperatingMode.ZeroVpnIpAccelerator
                        ? $"Anomaly ({signal.Kind}) in Zero-VPN-IP mode"
                        : $"Persistent block ({signal.Kind}) after DPI-Bypass; escalated to Engine B Anycast tunnel";
                }
                else
                {
                    nextEngine = RoutingEngineKind.AnycastTunnel;
                    reason = $"Maintain Anycast tunnel ({signal.Kind})";
                }
                break;

            default:
                nextEngine = signal.CurrentEngine;
                reason = "No escalation required";
                break;
        }

        var decision = new DomainRoutingDecision(
            normalized,
            nextEngine,
            reason,
            IsUserOverride: false,
            DateTime.UtcNow,
            DateTime.UtcNow.Add(LearnedDecisionTtl));

        await cache.UpsertAsync(decision, ct);
        logger.Info("EngineC.SmartRouter", $"{normalized}: {signal.CurrentEngine} -> {nextEngine} ({reason})");
        return decision;
    }
}

public sealed class SmartRouterModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<SqliteDomainRouteCache>().As<IDomainRouteCache>().SingleInstance();
        builder.RegisterType<SmartRoutingEngine>().As<ISmartRoutingEngine>().SingleInstance();
    }
}
