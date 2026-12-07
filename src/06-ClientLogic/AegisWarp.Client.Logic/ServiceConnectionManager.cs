using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Dns.Contracts;
using AegisWarp.Engines.Contracts;
using AegisWarp.EntityMapping.Contracts;
using AegisWarp.Logging.Contracts;
using AegisWarp.ProcessCommunication.Client;
using AegisWarp.ProcessCommunication.Common;
using AegisWarp.ProcessCommunication.Contracts;
using Grpc.Core;

namespace AegisWarp.Client.Logic;

public sealed class ServiceConnectionManager(
    IPipeNameStore pipeNameStore,
    LocalServiceSupervisor supervisor,
    IEntityMapper mapper,
    IEventMessageSender messageSender,
    IAegisLogger logger) : IServiceConnectionManager, IProtectionServiceGateway
{
    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private AegisGrpcClient? _client;
    private CancellationTokenSource? _streamCts;
    private Task? _pumpSupervisorTask;
    private volatile bool _isConnected;
    private volatile bool _isKernelServiceMode;

    public bool IsConnectedToService => _isConnected;
    public bool IsKernelServiceMode => _isKernelServiceMode;

    public Task ReconnectAsync(CancellationToken ct = default)
    {
        _isConnected = false;
        return EnsureConnectedAsync(ct);
    }

    public async Task EnsureConnectedAsync(CancellationToken ct = default)
    {
        if (_isConnected && _client is not null)
        {
            return;
        }

        await _connectGate.WaitAsync(ct);
        try
        {
            if (_isConnected && _client is not null)
            {
                return;
            }

            string? pipeName = pipeNameStore.ReadPipeName();
            bool kernelMode = (pipeNameStore as DualModePipeNameStore)?.IsLastReadKernelMode ?? false;

            if (string.IsNullOrWhiteSpace(pipeName))
            {
                bool started = await supervisor.EnsureUserModeServiceRunningAsync(ct);
                if (started)
                {
                    pipeName = pipeNameStore.ReadPipeName();
                    kernelMode = (pipeNameStore as DualModePipeNameStore)?.IsLastReadKernelMode ?? false;
                }
            }

            if (string.IsNullOrWhiteSpace(pipeName))
            {
                SetDisconnectedState("Protection Engine Offline — click Reconnect or install service");
                return;
            }

            if (_client is not null)
            {
                await _client.DisposeAsync();
                _client = null;
            }

            _client = new AegisGrpcClient(pipeNameStore, TimeSpan.FromSeconds(3));
            _client.ResponseHandler.UnauthorizedResponseReceived += (_, info) =>
            {
                logger.Error("IPC", $"Service binary verification failed (Outdated={info.IsClientOutdated}, Client={info.ClientProcessPath}, ClientVer={info.ClientVersion}, ServiceVer={info.ServiceVersion})");
                SetDisconnectedState(info.IsClientOutdated
                    ? $"Client outdated ({info.ClientVersion} vs {info.ServiceVersion})"
                    : "Service binary authorization failed");
            };

            try
            {
                await _client.Control.RepeatStateAsync(new CallOptions(cancellationToken: ct));
            }
            catch (Exception ex)
            {
                logger.Warn("IPC", $"Primary service pipe failed (KernelMode={kernelMode}): {ex.Message}; falling back to supervised user-mode service.");
                if (pipeNameStore is DualModePipeNameStore dualStore)
                {
                    dualStore.PreferUserModeOnly = true;
                }

                if (await supervisor.EnsureUserModeServiceRunningAsync(ct))
                {
                    await _client.DisposeAsync();
                    pipeName = pipeNameStore.ReadPipeName();
                    kernelMode = false;
                    _client = new AegisGrpcClient(pipeNameStore, TimeSpan.FromSeconds(3));
                    await _client.Control.RepeatStateAsync(new CallOptions(cancellationToken: ct));
                }
                else
                {
                    throw;
                }
            }

            _isConnected = true;
            _isKernelServiceMode = kernelMode;
            string modeLabel = kernelMode ? "Kernel Service (LocalSystem)" : "Standalone User Mode";
            messageSender.Send(new ServiceConnectionStateChangedMessage(true, kernelMode, $"{modeLabel} — Ready"));
            logger.Info("IPC", $"Connected to AegisWarp Service ({modeLabel}) on pipe '{pipeName}'.");

            StartStreamPumps();
        }
        catch (Exception ex)
        {
            logger.Warn("IPC", $"Service connection unavailable: {ex.Message}");
            SetDisconnectedState("Protection Engine Offline — click Connect to retry");
        }
        finally
        {
            _connectGate.Release();
        }
    }

    public async Task ConnectAsync(AegisSettings settings, string? customTunnelConfig = null, CancellationToken ct = default)
    {
        IAegisControlService control = await GetControlOrThrowAsync(ct);
        var req = new ConnectRequestIpcEntity
        {
            RetryId = Guid.NewGuid(),
            Settings = mapper.Map<AegisSettings, MainSettingsIpcEntity>(settings),
            CustomTunnelConfig = customTunnelConfig,
        };
        await control.ConnectAsync(req, new CallOptions(cancellationToken: ct));
    }

    public async Task DisconnectAsync(bool keepPermanentKillSwitch, CancellationToken ct = default)
    {
        IAegisControlService control = await GetControlOrThrowAsync(ct);
        var req = new DisconnectRequestIpcEntity
        {
            RetryId = Guid.NewGuid(),
            KeepPermanentKillSwitch = keepPermanentKillSwitch,
        };
        await control.DisconnectAsync(req, new CallOptions(cancellationToken: ct));
    }

    public async Task SetOperatingModeAsync(OperatingMode mode, CancellationToken ct = default)
    {
        IAegisControlService control = await GetControlOrThrowAsync(ct);
        var req = new SetOperatingModeRequestIpcEntity
        {
            Mode = mapper.Map<OperatingMode, OperatingModeIpc>(mode),
        };
        await control.SetOperatingModeAsync(req, new CallOptions(cancellationToken: ct));
    }

    public async Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct = default)
    {
        IAegisControlService control = await GetControlOrThrowAsync(ct);
        MainSettingsIpcEntity dto = mapper.Map<AegisSettings, MainSettingsIpcEntity>(settings);
        await control.ApplySettingsAsync(dto, new CallOptions(cancellationToken: ct));
    }

    public async Task SetDomainOverrideAsync(string domain, DomainRouteOverride routeOverride, CancellationToken ct = default)
    {
        IAegisControlService control = await GetControlOrThrowAsync(ct);
        var req = new DomainOverrideRequestIpcEntity
        {
            Domain = domain,
            Override = mapper.Map<DomainRouteOverride, DomainRouteOverrideIpc>(routeOverride),
        };
        await control.SetDomainOverrideAsync(req, new CallOptions(cancellationToken: ct));
    }

    public async Task ClearDomainRouteCacheAsync(CancellationToken ct = default)
    {
        IAegisControlService control = await GetControlOrThrowAsync(ct);
        await control.ClearDomainRouteCacheAsync(new CallOptions(cancellationToken: ct));
    }

    public async Task UpdateBlocklistsAsync(CancellationToken ct = default)
    {
        IAegisControlService control = await GetControlOrThrowAsync(ct);
        await control.UpdateBlocklistsAsync(new CallOptions(cancellationToken: ct));
    }

    public async Task<NetworkTraffic> GetNetworkTrafficAsync(CancellationToken ct = default)
    {
        IAegisControlService control = await GetControlOrThrowAsync(ct);
        NetworkTrafficIpcEntity dto = await control.GetNetworkTrafficAsync(new CallOptions(cancellationToken: ct));
        NetworkTraffic mapped = mapper.Map<NetworkTrafficIpcEntity, NetworkTraffic>(dto);
        messageSender.Send(new NetworkTrafficUpdatedMessage(mapped));
        return mapped;
    }

    public async Task RestoreNetworkAsync(bool removePermanentKillSwitch, CancellationToken ct = default)
    {
        IAegisControlService control = await GetControlOrThrowAsync(ct);
        var req = new RestoreNetworkRequestIpcEntity
        {
            RetryId = Guid.NewGuid(),
            RemovePermanentKillSwitch = removePermanentKillSwitch,
        };
        await control.RestoreNetworkAsync(req, new CallOptions(cancellationToken: ct));
    }

    public async ValueTask DisposeAsync()
    {
        _streamCts?.Cancel();
        if (_pumpSupervisorTask is not null)
        {
            try
            {
                await _pumpSupervisorTask.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (Exception)
            {
            }
        }
        _streamCts?.Dispose();
        if (_client is not null)
        {
            await _client.DisposeAsync();
            _client = null;
        }
        await supervisor.DisposeAsync();
        _connectGate.Dispose();
    }

    private async Task<IAegisControlService> GetControlOrThrowAsync(CancellationToken ct)
    {
        await EnsureConnectedAsync(ct);
        if (_client is null || !_isConnected)
        {
            throw new InvalidOperationException("AegisWarp Service is currently unavailable.");
        }
        return _client.Control;
    }

    private void StartStreamPumps()
    {
        _streamCts?.Cancel();
        _streamCts?.Dispose();
        _streamCts = new CancellationTokenSource();

        AegisGrpcClient? client = _client;
        if (client is null)
        {
            return;
        }

        CancellationToken token = _streamCts.Token;
        _pumpSupervisorTask = Task.WhenAll(
            PumpProtectionStateAsync(client, token),
            PumpDomainRoutesAsync(client, token),
            PumpNetShieldStatsAsync(client, token),
            PumpEndpointProbesAsync(client, token),
            PumpTelemetryAsync(client, token),
            PumpNetworkTrafficAsync(client, token));
    }

    private async Task PumpProtectionStateAsync(AegisGrpcClient client, CancellationToken ct)
    {
        try
        {
            await foreach (ProtectionStateIpcEntity item in client.Streams.StreamProtectionStateAsync(new CallOptions(cancellationToken: ct)))
            {
                messageSender.Send(new ProtectionStateChangedMessage(
                    mapper.Map<TunnelStatusIpc, TunnelStatus>(item.Status),
                    mapper.Map<OperatingModeIpc, OperatingMode>(item.Mode),
                    mapper.Map<TransportProtocolIpc, TransportProtocol>(item.ActiveProtocol),
                    item.NetworkBlocked,
                    item.EndpointIp,
                    item.EndpointPort,
                    item.LocalProxyPort,
                    (ProtectionError)item.ErrorCode,
                    item.ErrorMessage,
                    item.ReconnectAttempt,
                    item.ReconnectNextAttemptUtc));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.Warn("IPC", $"Protection state stream ended: {ex.Message}");
            SetDisconnectedState("Disconnected from AegisWarp Service");
        }
    }

    private async Task PumpDomainRoutesAsync(AegisGrpcClient client, CancellationToken ct)
    {
        try
        {
            await foreach (DomainRouteEventIpcEntity item in client.Streams.StreamDomainRouteEventsAsync(new CallOptions(cancellationToken: ct)))
            {
                var decision = new DomainRoutingDecision(
                    item.Domain,
                    mapper.Map<RoutingEngineIpc, RoutingEngineKind>(item.Engine),
                    item.Reason,
                    item.IsUserOverride,
                    item.UtcTimestamp);
                messageSender.Send(new DomainRoutedMessage(decision));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.Warn("IPC", $"Domain route stream ended: {ex.Message}");
        }
    }

    private async Task PumpNetShieldStatsAsync(AegisGrpcClient client, CancellationToken ct)
    {
        try
        {
            await foreach (NetShieldStatsIpcEntity item in client.Streams.StreamNetShieldStatsAsync(new CallOptions(cancellationToken: ct)))
            {
                var stats = new NetShieldStats(
                    item.MalwareBlocked,
                    item.AdsBlocked,
                    item.TrackersBlocked,
                    item.AdultBlocked,
                    item.UtcTimestamp);
                messageSender.Send(new NetShieldStatsUpdatedMessage(stats, item.LastBlockedDomain));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.Warn("IPC", $"NetShield stream ended: {ex.Message}");
        }
    }

    private async Task PumpEndpointProbesAsync(AegisGrpcClient client, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _isConnected)
        {
            try
            {
                await foreach (EndpointProbeSummaryIpcEntity item in client.Streams.StreamEndpointProbeResultsAsync(new CallOptions(cancellationToken: ct)))
                {
                    messageSender.Send(new EndpointProbeUpdatedMessage(
                        item.EndpointIp,
                        item.Port,
                        mapper.Map<TransportProtocolIpc, TransportProtocol>(item.Protocol),
                        item.RttMs,
                        item.PacketLossPercent,
                        item.HandshakeSucceeded));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.Warn("IPC", $"Endpoint probe stream interrupted: {ex.Message}");
            }

            if (ct.IsCancellationRequested || !_isConnected)
            {
                break;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    // NetworkTrafficScheduler polls the service GetNetworkTraffic RPC on a fixed cadence and
    // republishes the counter as an event message, keeping the service counter the single source of truth.
    private async Task PumpNetworkTrafficAsync(AegisGrpcClient client, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        int consecutiveErrors = 0;

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (!_isConnected)
                {
                    continue;
                }

                try
                {
                    using var callCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    callCts.CancelAfter(TimeSpan.FromSeconds(2));
                    NetworkTrafficIpcEntity dto = await client.Control.GetNetworkTrafficAsync(new CallOptions(cancellationToken: callCts.Token));
                    NetworkTraffic mapped = mapper.Map<NetworkTrafficIpcEntity, NetworkTraffic>(dto);
                    messageSender.Send(new NetworkTrafficUpdatedMessage(mapped));
                    consecutiveErrors = 0;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    consecutiveErrors++;
                    if (consecutiveErrors == 1 || consecutiveErrors % 10 == 0)
                    {
                        logger.Warn("IPC", $"Traffic poll transient failure (#{consecutiveErrors}): {ex.Message}");
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task PumpTelemetryAsync(AegisGrpcClient client, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _isConnected)
        {
            try
            {
                await foreach (TelemetryMetricsIpcEntity item in client.Streams.StreamTelemetryMetricsAsync(new CallOptions(cancellationToken: ct)))
                {
                    DateTime utc = item.UtcTimestamp == default
                        ? DateTime.UtcNow
                        : DateTime.SpecifyKind(item.UtcTimestamp, DateTimeKind.Utc);

                    messageSender.Send(new TelemetryMetricsUpdatedMessage(
                        item.RttMs,
                        item.JitterMs,
                        item.PacketLossPercent,
                        item.RxBytesPerSec,
                        item.TxBytesPerSec,
                        utc));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.Warn("IPC", $"Telemetry stream interrupted: {ex.Message}");
            }

            if (ct.IsCancellationRequested || !_isConnected)
            {
                break;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void SetDisconnectedState(string detail)
    {
        _isConnected = false;
        _isKernelServiceMode = false;
        messageSender.Send(new ServiceConnectionStateChangedMessage(false, false, detail));
    }
}
