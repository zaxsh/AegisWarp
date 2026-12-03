using System.ServiceProcess;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;
using Microsoft.Win32;

namespace AegisWarp.OperatingSystems;

public sealed class InstalledAppsDiscoverer(IAegisLogger logger) : IInstalledAppsDiscoverer
{
    private static readonly string[] KnownBrowserNames =
    [
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "waterfox", "tor", "floorp", "librewolf"
    ];

    public Task<IReadOnlyList<DiscoveredApplication>> DiscoverInstalledBrowsersAndAppsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var discovered = new Dictionary<string, DiscoveredApplication>(StringComparer.OrdinalIgnoreCase);

        DiscoverStartMenuInternet(RegistryHive.LocalMachine, discovered);
        DiscoverStartMenuInternet(RegistryHive.CurrentUser, discovered);
        DiscoverAppPaths(RegistryHive.LocalMachine, discovered);
        DiscoverAppPaths(RegistryHive.CurrentUser, discovered);

        List<DiscoveredApplication> result = discovered.Values
            .OrderByDescending(a => a.IsBrowser)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        logger.Info("AppDiscovery", $"Discovered {result.Count} installed browsers/applications.");
        return Task.FromResult<IReadOnlyList<DiscoveredApplication>>(result);
    }

    private static void DiscoverStartMenuInternet(RegistryHive hive, Dictionary<string, DiscoveredApplication> results)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using RegistryKey? internetKey = baseKey.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet");
            if (internetKey is null)
            {
                return;
            }

            foreach (string subName in internetKey.GetSubKeyNames())
            {
                using RegistryKey? clientKey = internetKey.OpenSubKey(subName);
                string displayName = clientKey?.GetValue(null) as string ?? subName;
                using RegistryKey? openCmd = clientKey?.OpenSubKey(@"shell\open\command");
                string? rawCmd = openCmd?.GetValue(null) as string;
                string? exePath = ExtractExecutablePath(rawCmd);
                if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                {
                    results[exePath] = new DiscoveredApplication(displayName.Trim(), exePath, IsBrowser: true);
                }
            }
        }
        catch (Exception)
        {
        }
    }

    private static void DiscoverAppPaths(RegistryHive hive, Dictionary<string, DiscoveredApplication> results)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using RegistryKey? appPathsKey = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
            if (appPathsKey is null)
            {
                return;
            }

            foreach (string subName in appPathsKey.GetSubKeyNames())
            {
                if (!subName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using RegistryKey? appKey = appPathsKey.OpenSubKey(subName);
                string? exePath = ExtractExecutablePath(appKey?.GetValue(null) as string);
                if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                {
                    continue;
                }

                string friendly = Path.GetFileNameWithoutExtension(exePath);
                bool isBrowser = KnownBrowserNames.Any(b => friendly.Contains(b, StringComparison.OrdinalIgnoreCase));
                results.TryAdd(exePath, new DiscoveredApplication(friendly, exePath, isBrowser));
            }
        }
        catch (Exception)
        {
        }
    }

    internal static string? ExtractExecutablePath(string? rawCommand)
    {
        if (string.IsNullOrWhiteSpace(rawCommand))
        {
            return null;
        }

        string trimmed = rawCommand.Trim();
        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            return endQuote > 1 ? trimmed[1..endQuote] : null;
        }

        int exeIndex = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exeIndex >= 0 ? trimmed[..(exeIndex + 4)].Trim() : trimmed;
    }
}

public sealed class WindowsServiceController : IWindowsServiceController
{
    public Task<bool> IsRunningAsync(string serviceName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            using var sc = new ServiceController(serviceName);
            return Task.FromResult(sc.Status == ServiceControllerStatus.Running);
        }
        catch (InvalidOperationException)
        {
            return Task.FromResult(false);
        }
    }

    public Task EnsureStartedAsync(string serviceName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var sc = new ServiceController(serviceName);
        if (sc.Status != ServiceControllerStatus.Running && sc.Status != ServiceControllerStatus.StartPending)
        {
            sc.Start();
            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(string serviceName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var sc = new ServiceController(serviceName);
        if (sc.Status == ServiceControllerStatus.Running)
        {
            sc.Stop();
            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
        }
        return Task.CompletedTask;
    }
}
