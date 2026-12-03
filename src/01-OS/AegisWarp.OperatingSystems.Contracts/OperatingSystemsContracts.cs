using System.Security.Cryptography.X509Certificates;

namespace AegisWarp.OperatingSystems.Contracts;

public sealed record WifiSecuritySnapshot(bool IsConnected, string Ssid, string AuthAlgorithm, string CipherAlgorithm, bool IsUnsecured);

public sealed record DiscoveredApplication(string Name, string ExecutablePath, bool IsBrowser);

public interface INetworkInterfacePolicyLease : IDisposable
{
    string InterfaceId { get; }
    bool WeakHostModified { get; }
}

public interface INetworkInterfaceManager
{
    string? GetBestInterfaceId(string? excludedHardwareId = null);
    Task<INetworkInterfacePolicyLease> AcquireTunnelPolicyLeaseAsync(string interfaceId, bool disableWeakHost, CancellationToken ct = default);
    Task SetLowestMetricAsync(string interfaceId, CancellationToken ct = default);
    Task RestoreDefaultMetricAsync(string interfaceId, CancellationToken ct = default);
}

public interface IRoutingTableManager
{
    Task AddHostRouteAsync(string destinationIp, string nextHopIp, string interfaceId, CancellationToken ct = default);
    Task RemoveHostRouteAsync(string destinationIp, CancellationToken ct = default);
    Task CleanupPersistedRoutesAsync(CancellationToken ct = default);
}

public interface INrptManager
{
    Task ApplyDnsLockAsync(IReadOnlyList<string> dnsServers, CancellationToken ct = default);
    Task RemoveDnsLockAsync(CancellationToken ct = default);
}

public interface IPipeClientProcessIdentifier
{
    bool TryGetClientProcessInfo(nint pipeHandle, out int processId, out string? executablePath);
}

public interface IWindowsServiceController
{
    Task<bool> IsRunningAsync(string serviceName, CancellationToken ct = default);
    Task EnsureStartedAsync(string serviceName, CancellationToken ct = default);
    Task StopAsync(string serviceName, CancellationToken ct = default);
}

public interface IBfeHealthChecker
{
    Task<bool> IsBaseFilteringEngineRunningAsync(CancellationToken ct = default);
}

public interface IWifiSecurityMonitor
{
    WifiSecuritySnapshot GetCurrentStatus();
    event EventHandler<WifiSecuritySnapshot>? WifiSecurityChanged;
}

public interface ITaskSchedulerManager
{
    Task EnsureBootRecoveryTaskAsync(string watchdogExecutablePath, CancellationToken ct = default);
    Task RemoveBootRecoveryTaskAsync(CancellationToken ct = default);
}

public interface IInstalledAppsDiscoverer
{
    Task<IReadOnlyList<DiscoveredApplication>> DiscoverInstalledBrowsersAndAppsAsync(CancellationToken ct = default);
}

public interface ISystemProxyManager
{
    bool IsProxyActive { get; }
    Task ApplyLocalProxyAsync(string host, int port, CancellationToken ct = default);
    Task RestoreOriginalProxyAsync(CancellationToken ct = default);
}

public interface IStartupRegistrationManager
{
    bool IsEnabled();
    void SetEnabled(bool enabled, string executablePath);
}

public interface ILocalFilterCaManager
{
    bool IsTrustedInCurrentUserRoot();
    bool InstallOrEnsureTrusted();
    void Uninstall();
    X509Certificate2? IssueLeafCertificate(string host);
}
