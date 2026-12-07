using AegisWarp.Client.Logic;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Logging;
using AegisWarp.OperatingSystems.Contracts;
using Xunit;

namespace AegisWarp.Client.Tests;

public sealed class ClientSystemProxyCoordinatorTests
{
    private sealed class FakeSystemProxyManager : ISystemProxyManager
    {
        public bool IsProxyActive { get; private set; }
        public List<(string Host, int Port)> Applied { get; } = [];
        public int RestoreCalls { get; private set; }

        public Task ApplyLocalProxyAsync(string host, int port, CancellationToken ct = default)
        {
            Applied.Add((host, port));
            IsProxyActive = true;
            return Task.CompletedTask;
        }

        public Task RestoreOriginalProxyAsync(CancellationToken ct = default)
        {
            RestoreCalls++;
            IsProxyActive = false;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeConnectionManager : IServiceConnectionManager
    {
        public bool IsConnectedToService { get; set; } = true;
        public bool IsKernelServiceMode => true;

        public Task EnsureConnectedAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task ReconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static ProtectionStateChangedMessage State(
        TunnelStatus status,
        int localProxyPort = 0,
        OperatingMode mode = OperatingMode.FullAnycastPrivacy)
        => new(status, mode, TransportProtocol.WireGuardUdp, NetworkBlocked: true, EndpointIp: "162.159.192.1", EndpointPort: 2408, LocalProxyPort: localProxyPort);

    private static async Task WaitForAsync(Func<bool> condition, string because)
    {
        for (int i = 0; i < 400; i++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(5);
        }

        Assert.Fail($"Timed out waiting for: {because}");
    }

    private static ClientSystemProxyCoordinator Create(
        FakeConnectionManager connectionManager,
        FakeSystemProxyManager systemProxy)
        => new(connectionManager, new InMemoryRingLogger(64), systemProxy);

    [Fact]
    public async Task ConnectedWithLocalProxyPort_AppliesLoopbackProxy()
    {
        var connectionManager = new FakeConnectionManager();
        var systemProxy = new FakeSystemProxyManager();
        await using ClientSystemProxyCoordinator coordinator = Create(connectionManager, systemProxy);

        coordinator.Receive(State(TunnelStatus.Connected, localProxyPort: 10808));

        await WaitForAsync(() => systemProxy.Applied.Count == 1, "the loopback proxy to be applied");
        Assert.Equal(("127.0.0.1", 10808), systemProxy.Applied[0]);
        Assert.True(systemProxy.IsProxyActive);
    }

    [Fact]
    public async Task DegradedSessionWithLocalProxyPort_KeepsUserProxyApplied()
    {
        var connectionManager = new FakeConnectionManager();
        var systemProxy = new FakeSystemProxyManager();
        await using ClientSystemProxyCoordinator coordinator = Create(connectionManager, systemProxy);

        coordinator.Receive(State(TunnelStatus.Degraded, localProxyPort: 10808));

        await WaitForAsync(() => systemProxy.Applied.Count == 1, "the loopback proxy to be applied");
        Assert.Equal(0, systemProxy.RestoreCalls);
        Assert.True(systemProxy.IsProxyActive);
    }

    [Fact]
    public async Task ConnectedWithoutServiceConnection_DoesNotApplyProxy()
    {
        var connectionManager = new FakeConnectionManager { IsConnectedToService = false };
        var systemProxy = new FakeSystemProxyManager();
        await using ClientSystemProxyCoordinator coordinator = Create(connectionManager, systemProxy);

        coordinator.Receive(State(TunnelStatus.Connected, localProxyPort: 10808));

        await Task.Delay(50);
        Assert.Empty(systemProxy.Applied);
        Assert.False(systemProxy.IsProxyActive);
    }

    [Fact]
    public async Task Disconnect_RevertsUserProxy()
    {
        var connectionManager = new FakeConnectionManager();
        var systemProxy = new FakeSystemProxyManager();
        await using ClientSystemProxyCoordinator coordinator = Create(connectionManager, systemProxy);

        coordinator.Receive(State(TunnelStatus.Connected, localProxyPort: 10808));
        await WaitForAsync(() => systemProxy.IsProxyActive, "the proxy to be applied");

        coordinator.Receive(State(TunnelStatus.Disconnecting));
        await WaitForAsync(() => systemProxy.RestoreCalls == 1, "the proxy to be reverted while disconnecting");

        Assert.False(systemProxy.IsProxyActive);
    }

    [Fact]
    public async Task RecoveryRequired_RevertsUserProxy()
    {
        var connectionManager = new FakeConnectionManager();
        var systemProxy = new FakeSystemProxyManager();
        await using ClientSystemProxyCoordinator coordinator = Create(connectionManager, systemProxy);

        coordinator.Receive(State(TunnelStatus.Connected, localProxyPort: 10808));
        await WaitForAsync(() => systemProxy.IsProxyActive, "the proxy to be applied");

        coordinator.Receive(State(TunnelStatus.RecoveryRequired));
        await WaitForAsync(() => systemProxy.RestoreCalls == 1, "the proxy to be reverted when protection is lost");
        Assert.False(systemProxy.IsProxyActive);
    }

    [Fact]
    public async Task ProbingDuringReconnect_RevertsStaleProxy()
    {
        var connectionManager = new FakeConnectionManager();
        var systemProxy = new FakeSystemProxyManager();
        await using ClientSystemProxyCoordinator coordinator = Create(connectionManager, systemProxy);

        coordinator.Receive(State(TunnelStatus.Connected, localProxyPort: 10808));
        await WaitForAsync(() => systemProxy.IsProxyActive, "the proxy to be applied");

        // A mode switch tears the session down; the old local listener is no longer
        // guaranteed to exist, so browsers must not keep pointing at it.
        coordinator.Receive(State(TunnelStatus.Probing));
        await WaitForAsync(() => systemProxy.RestoreCalls == 1, "the stale proxy to be reverted");
        Assert.False(systemProxy.IsProxyActive);
    }

    [Fact]
    public async Task ConnectedWithoutProxyPortBucket_RevertsStaleProxy()
    {
        var connectionManager = new FakeConnectionManager();
        var systemProxy = new FakeSystemProxyManager();
        await using ClientSystemProxyCoordinator coordinator = Create(connectionManager, systemProxy);

        coordinator.Receive(State(TunnelStatus.Connected, localProxyPort: 10808));
        await WaitForAsync(() => systemProxy.IsProxyActive, "the proxy to be applied");

        coordinator.Receive(State(TunnelStatus.Connected, localProxyPort: 0));
        await WaitForAsync(() => systemProxy.RestoreCalls == 1, "the proxy to be reverted when no local proxy port is reported");
        Assert.False(systemProxy.IsProxyActive);
    }

    [Fact]
    public async Task ServiceConnectionLoss_RevertsUserProxy()
    {
        var connectionManager = new FakeConnectionManager();
        var systemProxy = new FakeSystemProxyManager();
        await using ClientSystemProxyCoordinator coordinator = Create(connectionManager, systemProxy);

        coordinator.Receive(State(TunnelStatus.Connected, localProxyPort: 10808));
        await WaitForAsync(() => systemProxy.IsProxyActive, "the proxy to be applied");

        coordinator.Receive(new ServiceConnectionStateChangedMessage(IsConnected: false, IsKernelServiceMode: true, StatusDetail: "pipe closed"));
        await WaitForAsync(() => systemProxy.RestoreCalls == 1, "the proxy to be reverted on service loss");
        Assert.False(systemProxy.IsProxyActive);
    }

    [Fact]
    public async Task DisposeAsync_RevertsUserProxy()
    {
        var connectionManager = new FakeConnectionManager();
        var systemProxy = new FakeSystemProxyManager();
        ClientSystemProxyCoordinator coordinator = Create(connectionManager, systemProxy);

        coordinator.Receive(State(TunnelStatus.Connected, localProxyPort: 10808));
        await WaitForAsync(() => systemProxy.IsProxyActive, "the proxy to be applied");

        await coordinator.DisposeAsync();
        Assert.False(systemProxy.IsProxyActive);
        Assert.Equal(1, systemProxy.RestoreCalls);
    }
}
