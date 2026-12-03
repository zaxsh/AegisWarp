using System.Collections.Concurrent;
using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Dns;
using AegisWarp.Dns.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.EntityMapping.Contracts;
using AegisWarp.Logging.Contracts;
using AegisWarp.ProcessCommunication.Contracts;
using AegisWarp.ProcessCommunication.Service;
using AegisWarp.Service.StateMachine;

namespace AegisWarp.Service.Control;

public sealed class ServiceControlHandler(
    IProtectionStateMachine stateMachine,
    IProtectionEngineDriver driver,
    IDomainRouteCache routeCache,
    ISettingsConflictResolver conflictResolver,
    INetShieldBlocklistUpdater blocklistUpdater,
    RadixNetShieldFilterEngine netShieldEngine,
    IEntityMapper mapper,
    BroadcastStreamHub<DomainRouteEventIpcEntity> domainEventsHub,
    BroadcastStreamHub<NetShieldStatsIpcEntity> netShieldHub,
    IAegisLogger logger) : IAegisControlHandler
{
    private readonly ConcurrentDictionary<string, DomainRouteOverride> _domainOverrides =
        new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, DomainRouteOverride> DomainOverrides => _domainOverrides;

    public async Task ConnectAsync(ConnectRequestIpcEntity request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        AegisSettings rawSettings = mapper.Map<MainSettingsIpcEntity, AegisSettings>(request.Settings);
        AegisSettings settings = ResolveAndLogConflicts(rawSettings);
        logger.Info("ServiceControl", $"Connect requested (Mode={settings.Mode}, Protocol={settings.PreferredProtocol}).");
        await stateMachine.RequestConnectAsync(settings, ct);
    }

    public async Task DisconnectAsync(DisconnectRequestIpcEntity request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        logger.Info("ServiceControl", $"Disconnect requested (KeepPermanentKS={request.KeepPermanentKillSwitch}).");
        await stateMachine.RequestDisconnectAsync(request.KeepPermanentKillSwitch, ct);
    }

    public Task SetOperatingModeAsync(SetOperatingModeRequestIpcEntity request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        OperatingMode mode = mapper.Map<OperatingModeIpc, OperatingMode>(request.Mode);
        logger.Info("ServiceControl", $"Operating mode updated to {mode}.");
        return stateMachine.SetOperatingModeAsync(mode, ct);
    }

    public Task ApplySettingsAsync(MainSettingsIpcEntity settings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AegisSettings rawSettings = mapper.Map<MainSettingsIpcEntity, AegisSettings>(settings);
        AegisSettings resolved = ResolveAndLogConflicts(rawSettings);
        return stateMachine.ApplySettingsAsync(resolved, ct);
    }

    public async Task SetDomainOverrideAsync(DomainOverrideRequestIpcEntity request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        string normalizedDomain = request.Domain.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedDomain))
        {
            return;
        }

        DomainRouteOverride routeOverride = mapper.Map<DomainRouteOverrideIpc, DomainRouteOverride>(request.Override);
        await routeCache.SetUserOverrideAsync(normalizedDomain, routeOverride, ct);

        if (routeOverride == DomainRouteOverride.Auto)
        {
            _domainOverrides.TryRemove(normalizedDomain, out _);
        }
        else
        {
            _domainOverrides[normalizedDomain] = routeOverride;
        }

        RoutingEngineKind effectiveEngine = routeOverride switch
        {
            DomainRouteOverride.Direct => RoutingEngineKind.Direct,
            DomainRouteOverride.DpiBypass => RoutingEngineKind.DpiBypass,
            DomainRouteOverride.AnycastTunnel => RoutingEngineKind.AnycastTunnel,
            _ => RoutingEngineKind.Direct,
        };

        domainEventsHub.Publish(new DomainRouteEventIpcEntity
        {
            Domain = normalizedDomain,
            Engine = mapper.Map<RoutingEngineKind, RoutingEngineIpc>(effectiveEngine),
            Reason = routeOverride == DomainRouteOverride.Auto ? "Reset to Auto" : $"User override: {routeOverride}",
            IsUserOverride = routeOverride != DomainRouteOverride.Auto,
            UtcTimestamp = DateTime.UtcNow,
        });
    }

    public async Task ClearDomainRouteCacheAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _domainOverrides.Clear();
        await routeCache.ClearAsync(ct);
        logger.Info("ServiceControl", "Cleared domain override and SQLite route cache.");
    }

    public async Task UpdateBlocklistsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        int loaded = await blocklistUpdater.RefreshListsAsync(ct);
        NetShieldStats stats = netShieldEngine.GetStats();
        netShieldHub.Publish(new NetShieldStatsIpcEntity
        {
            MalwareBlocked = stats.MalwareBlocked,
            AdsBlocked = stats.AdsBlocked,
            TrackersBlocked = stats.TrackersBlocked,
            AdultBlocked = stats.AdultBlocked,
            LastBlockedDomain = netShieldEngine.LastBlockedDomain,
            UtcTimestamp = stats.UtcTimestamp,
        });
        logger.Info("ServiceControl", $"Blocklist refresh completed ({loaded} domains active).");
    }

    public Task<NetworkTrafficIpcEntity> GetNetworkTrafficAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        NetworkTraffic traffic = driver.GetCurrentTraffic();
        return Task.FromResult(mapper.Map<NetworkTraffic, NetworkTrafficIpcEntity>(traffic));
    }

    public Task RepeatStateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        stateMachine.PublishCurrentState();
        return Task.CompletedTask;
    }

    public Task RestoreNetworkAsync(RestoreNetworkRequestIpcEntity request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        logger.Info("ServiceControl", $"Restore network requested (RemovePermanentKS={request.RemovePermanentKillSwitch}).");
        return stateMachine.RestoreNetworkAsync(request.RemovePermanentKillSwitch, ct);
    }

    private AegisSettings ResolveAndLogConflicts(AegisSettings settings)
    {
        IReadOnlyList<SettingsConflict> conflicts = conflictResolver.DetectConflicts(settings);
        foreach (SettingsConflict conflict in conflicts)
        {
            logger.Warn("SettingsConflict", $"{conflict.Code}: {conflict.Title} — {conflict.Description}");
        }
        return conflicts.Count > 0 ? conflictResolver.ResolveConflicts(settings) : settings;
    }
}
