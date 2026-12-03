using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;

namespace AegisWarp.Service.StateMachine;

public sealed record EngineProbeOutcome(
    bool Succeeded,
    string EndpointIp,
    int EndpointPort,
    TransportProtocol SelectedProtocol,
    ProtectionError Error = ProtectionError.None,
    string? ErrorMessage = null);

public sealed record EngineConnectOutcome(
    bool Succeeded,
    bool TransportBlocked,
    TransportProtocol ActiveProtocol,
    int NegotiatedMtu,
    ProtectionError Error = ProtectionError.None,
    string? ErrorMessage = null,
    int LocalProxyPort = 0);

public interface IProtectionEngineDriver
{
    Task<EngineProbeOutcome> ProbeAsync(AegisSettings settings, CancellationToken ct);
    Task<EngineConnectOutcome> ConnectAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct);
    Task<EngineConnectOutcome> FailoverAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct);
    Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct);
    Task DisconnectAsync(CancellationToken ct);
    NetworkTraffic GetCurrentTraffic();
}

public sealed class Phase1SimulatedEngineDriver : IProtectionEngineDriver
{
    private ulong _bytesDown;
    private ulong _bytesUp;

    public TimeSpan StepDelay { get; init; } = TimeSpan.FromMilliseconds(15);
    public bool SimulateProbeFailure { get; set; }
    public bool SimulatePrimaryTransportBlocked { get; set; }
    public bool SimulateFailoverFailure { get; set; }

    public async Task<EngineProbeOutcome> ProbeAsync(AegisSettings settings, CancellationToken ct)
    {
        if (StepDelay > TimeSpan.Zero)
        {
            await Task.Delay(StepDelay, ct);
        }

        if (SimulateProbeFailure)
        {
            return new EngineProbeOutcome(
                Succeeded: false,
                EndpointIp: string.Empty,
                EndpointPort: 0,
                SelectedProtocol: settings.PreferredProtocol,
                Error: ProtectionError.EndpointProbeFailed,
                ErrorMessage: "Simulated probe failure.");
        }

        TransportProtocol protocol = settings.Mode == OperatingMode.ZeroVpnIpAccelerator
            ? TransportProtocol.DpiBypass
            : settings.PreferredProtocol == TransportProtocol.Auto
                ? TransportProtocol.WireGuardUdp
                : settings.PreferredProtocol;

        return new EngineProbeOutcome(
            Succeeded: true,
            EndpointIp: protocol == TransportProtocol.DpiBypass ? "127.0.0.1" : "162.159.192.1",
            EndpointPort: protocol == TransportProtocol.DpiBypass ? 5354 : 2408,
            SelectedProtocol: protocol);
    }

    public async Task<EngineConnectOutcome> ConnectAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
    {
        if (StepDelay > TimeSpan.Zero)
        {
            await Task.Delay(StepDelay, ct);
        }

        if (SimulatePrimaryTransportBlocked)
        {
            return new EngineConnectOutcome(
                Succeeded: false,
                TransportBlocked: true,
                ActiveProtocol: probe.SelectedProtocol,
                NegotiatedMtu: 0,
                Error: ProtectionError.TransportBlocked,
                ErrorMessage: "Simulated primary transport block.");
        }

        _bytesDown += 4096;
        _bytesUp += 1024;
        return new EngineConnectOutcome(
            Succeeded: true,
            TransportBlocked: false,
            ActiveProtocol: probe.SelectedProtocol,
            NegotiatedMtu: 1420);
    }

    public async Task<EngineConnectOutcome> FailoverAsync(AegisSettings settings, EngineProbeOutcome probe, CancellationToken ct)
    {
        if (StepDelay > TimeSpan.Zero)
        {
            await Task.Delay(StepDelay, ct);
        }

        if (SimulateFailoverFailure)
        {
            return new EngineConnectOutcome(
                Succeeded: false,
                TransportBlocked: true,
                ActiveProtocol: TransportProtocol.StealthTls,
                NegotiatedMtu: 0,
                Error: ProtectionError.TransportBlocked,
                ErrorMessage: "Simulated failover failure.");
        }

        _bytesDown += 2048;
        _bytesUp += 512;
        return new EngineConnectOutcome(
            Succeeded: true,
            TransportBlocked: false,
            ActiveProtocol: TransportProtocol.StealthTls,
            NegotiatedMtu: 1280);
    }

    public Task ApplySettingsAsync(AegisSettings settings, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public NetworkTraffic GetCurrentTraffic() => new(_bytesDown, _bytesUp, DateTime.UtcNow);
}
