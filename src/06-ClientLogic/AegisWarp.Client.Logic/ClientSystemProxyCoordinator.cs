using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;

namespace AegisWarp.Client.Logic;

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

        if (connectionManager.IsKernelServiceMode &&
            message.Status is TunnelStatus.Connected or TunnelStatus.Degraded &&
            message.LocalProxyPort > 0)
        {
            int port = message.LocalProxyPort;
            _ = RunSerializedAsync(() => systemProxy.ApplyLocalProxyAsync("127.0.0.1", port));
        }
        else if (message.Status is TunnelStatus.Disconnecting or TunnelStatus.Disconnected &&
                 systemProxy.IsProxyActive)
        {
            _ = RunSerializedAsync(() => systemProxy.RestoreOriginalProxyAsync());
        }
    }

    public void Receive(ServiceConnectionStateChangedMessage message)
    {
        if (systemProxy is null || message.IsConnected || !systemProxy.IsProxyActive)
        {
            return;
        }

        _ = RunSerializedAsync(() => systemProxy.RestoreOriginalProxyAsync());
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
        if (systemProxy is not null && systemProxy.IsProxyActive)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await systemProxy.RestoreOriginalProxyAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
            finally
            {
                _gate.Release();
            }
        }
        _gate.Dispose();
    }
}
