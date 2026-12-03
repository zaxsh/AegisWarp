using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Engines.Contracts;
using AegisWarp.Logging.Contracts;

namespace AegisWarp.Client.Logic;

public sealed class DomainInspectorService(
    IProtectionServiceGateway gateway,
    IEventMessageSender messageSender,
    IAegisLogger logger) : IDomainInspectorService, IEventMessageReceiver<DomainRoutedMessage>
{
    private const int MaxEntries = 200;
    private readonly LinkedList<DomainRoutingDecision> _recent = new();
    private readonly object _sync = new();

    public IReadOnlyList<DomainRoutingDecision> RecentDecisions
    {
        get
        {
            lock (_sync)
            {
                return _recent.ToArray();
            }
        }
    }

    public void Receive(DomainRoutedMessage message)
    {
        lock (_sync)
        {
            _recent.AddFirst(message.Decision);
            while (_recent.Count > MaxEntries)
            {
                _recent.RemoveLast();
            }
        }
    }

    public async Task OverrideDomainAsync(string domain, DomainRouteOverride routeOverride, CancellationToken ct = default)
    {
        string normalized = NormalizeDomain(domain);
        if (string.IsNullOrEmpty(normalized))
        {
            return;
        }

        await gateway.SetDomainOverrideAsync(normalized, routeOverride, ct);

        RoutingEngineKind engine = routeOverride switch
        {
            DomainRouteOverride.Direct => RoutingEngineKind.Direct,
            DomainRouteOverride.DpiBypass => RoutingEngineKind.DpiBypass,
            DomainRouteOverride.AnycastTunnel => RoutingEngineKind.AnycastTunnel,
            _ => RoutingEngineKind.Direct,
        };

        var decision = new DomainRoutingDecision(
            normalized,
            engine,
            routeOverride == DomainRouteOverride.Auto ? "Reset to Auto" : $"User override: {routeOverride}",
            routeOverride != DomainRouteOverride.Auto,
            DateTime.UtcNow);
        messageSender.Send(new DomainRoutedMessage(decision));
        logger.Info("Inspector", $"Domain override set: '{normalized}' -> {routeOverride}.");
    }

    public Task ReportSiteBlockedVpnAsync(string domain, CancellationToken ct = default)
    {
        logger.Info("Inspector", $"1-click VPN block rescue invoked for '{domain}' -> pinning Direct + DPI-Bypass.");
        return OverrideDomainAsync(domain, DomainRouteOverride.DpiBypass, ct);
    }

    public async Task ClearCacheAsync(CancellationToken ct = default)
    {
        await gateway.ClearDomainRouteCacheAsync(ct);
        lock (_sync)
        {
            _recent.Clear();
        }
        logger.Info("Inspector", "Cleared domain inspector history and service override cache.");
    }

    private static string NormalizeDomain(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            return string.Empty;
        }

        string candidate = domain.Trim();
        if (Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            candidate = uri.Host;
        }

        return candidate.Trim('.').ToLowerInvariant();
    }
}
