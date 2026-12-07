using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;

namespace AegisWarp.Client.Logic;

/// <summary>
/// Keeps the interactive user's WinINET proxy setting in sync with the protection session.
///
/// The kernel service runs as <c>LocalSystem</c>, so it cannot write the browser proxy into
/// the signed-on user's <c>HKCU\...\Internet Settings</c> hive — <c>ProxyEnable</c> stayed 0
/// and browsers never picked up <c>127.0.0.1:<proxyPort></c>. This coordinator runs in
/// the user-context GUI/tray process, applies the proxy when a session reports a local proxy
/// port, and reverts it on disconnect, on service loss and on shutdown.
/// </summary>
public sealed class ClientSystemProxyCoordinator(
    IServiceConnectionManager connectionManager,
    IAegisLogger logger,
    ISystemProxyManager? systemProxy = null) :
    IEventMessageReceiver<ProtectionStateChangedMessage>,
    IEventMessageReceiver<ServiceConnectionStateChangedMessage>,
    IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public void Receive(ProtectionStateChangedMessage message)
    {
        if (systemProxy is null)
        {
            return;
        }

        // The proxy is only meaningful while an active session owns a local listener.
        // Every other transition (Probing/Connecting after a mode switch, Disconnecting,
        // Disconnected, RecoveryRequired, or a Connected report without a proxy port) must
        // revert it: leaving HKCU pointing at a port nobody listens on breaks the user's
        // browsers instead of protecting them.
        bool applyProxy = message.LocalProxyPort > 0 &&
            connectionManager.IsConnectedToService &&
            message.Status is TunnelStatus.Connected or TunnelStatus.Degraded or TunnelStatus.Failover;

        if (applyProxy)
        {
            int port = message.LocalProxyPort;
            _ = RunSerializedAsync(() => systemProxy.ApplyLocalProxyAsync("127.0.0.1", port));
        }
        else
        {
            _ = RunSerializedAsync(RestoreProxyAsync);
        }
    }

    public void Receive(ServiceConnectionStateChangedMessage message)
    {
        if (systemProxy is null || message.IsConnected)
        {
            return;
        }

        // Losing the service means the local proxy is gone; revert the user's proxy immediately.
        _ = RunSerializedAsync(RestoreProxyAsync);
    }

    private async Task RestoreProxyAsync()
    {
        if (systemProxy is null || !systemProxy.IsProxyActive)
        {
            return;
        }

        await systemProxy.RestoreOriginalProxyAsync();
    }

    private async Task RunSerializedAsync(Func<Task> action)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.Warn("SystemProxy", $"Client system proxy sync failed: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (systemProxy is not null && systemProxy.IsProxyActive)
            {
                await systemProxy.RestoreOriginalProxyAsync().ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Shutdown must never fail on proxy cleanup.
        }
        finally
        {
            _gate.Release();
        }
        _gate.Dispose();
    }
}