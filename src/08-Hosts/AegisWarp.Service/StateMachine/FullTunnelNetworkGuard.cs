using System.Net.NetworkInformation;
using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.Logging.Contracts;
using Microsoft.Extensions.Hosting;

namespace AegisWarp.Service.StateMachine;

/// <summary>
/// Re-applies the protection side effects when the machine's network addresses change.
///
/// The Full Tunnel kill switch permits only resolvers it enumerated at apply time (the NIC
/// DNS servers plus any custom DNS servers). Moving between Wi-Fi and Ethernet, or renewing
/// a DHCP lease, hands out a different set of resolvers; without this re-apply the WFP DNS
/// block keeps dropping queries to the new resolver and name resolution dies.
/// </summary>
public sealed class FullTunnelNetworkGuard : IHostedService
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(2);

    private readonly IProtectionStateMachine _stateMachine;
    private readonly IAegisLogger _logger;
    private readonly object _sync = new();
    private CancellationTokenSource? _debounceCts;

    public FullTunnelNetworkGuard(IProtectionStateMachine stateMachine, IAegisLogger logger)
    {
        _stateMachine = stateMachine;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken ct)
    {
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        _debounceCts?.Cancel();
        return Task.CompletedTask;
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e)
    {
        // Roaming / DHCP renewals fire several events in a row; collapse them into one re-apply.
        CancellationToken token;
        lock (_sync)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            token = _debounceCts.Token;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(Debounce, token);

                if (!NeedsReapply())
                {
                    return;
                }

                _logger.Info("SideEffects", "Network address changed; re-applying the Full Tunnel lock so the updated DNS servers stay permitted.");
                await _stateMachine.ReapplySideEffectsAsync(token);
            }
            catch (OperationCanceledException)
            {
                // A newer network event superseded this one.
            }
            catch (Exception ex)
            {
                _logger.Warn("SideEffects", $"Re-applying protection after a network change failed: {ex.Message}");
            }
        }, CancellationToken.None);
    }

    private bool NeedsReapply()
    {
        AegisSettings settings = _stateMachine.CurrentSettings;
        TunnelStatus status = _stateMachine.CurrentSnapshot.Status;

        return settings.Mode == OperatingMode.FullAnycastPrivacy
            && settings.KillSwitch != KillSwitchMode.Off
            && status is TunnelStatus.Connected or TunnelStatus.Degraded;
    }
}