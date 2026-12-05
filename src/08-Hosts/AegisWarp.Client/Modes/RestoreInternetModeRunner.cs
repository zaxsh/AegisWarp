using AegisWarp.Native;
using AegisWarp.NetworkFilter;
using Microsoft.Win32;

namespace AegisWarp.Client.Modes;

internal static class RestoreInternetModeRunner
{
    private const string DefaultNrptRegistryPath = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig";
    private const string RuleKeyPrefix = "AegisWarp_";
    private const string AegisWarpDisplayName = "AegisWarp";

    public static int Run(string[] args)
    {
        ConsoleAttachHelper.AttachParentConsoleIfInteractive();
        NativeBootstrap.Initialize(typeof(NativeBootstrap).Assembly);
        NativeBootstrap.Initialize(typeof(IpFilterNative).Assembly);

        try
        {
            bool skipWfp = false;
            bool skipProxy = false;
            RegistryHive nrptHive = RegistryHive.LocalMachine;
            string nrptSubKey = DefaultNrptRegistryPath;
            string routesFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "AegisWarp",
                "ServerRoutes.json");

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "--skip-wfp", StringComparison.OrdinalIgnoreCase))
                {
                    skipWfp = true;
                }
                else if (string.Equals(arg, "--skip-proxy", StringComparison.OrdinalIgnoreCase))
                {
                    skipProxy = true;
                }
                else if (string.Equals(arg, "--nrpt-hive", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string val = args[++i];
                    nrptHive = string.Equals(val, "HKCU", StringComparison.OrdinalIgnoreCase)
                        ? RegistryHive.CurrentUser
                        : RegistryHive.LocalMachine;
                }
                else if (string.Equals(arg, "--nrpt-subkey", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    nrptSubKey = args[++i];
                }
                else if (string.Equals(arg, "--routes-file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    routesFile = args[++i];
                }
            }

            int exitCode = 0;

            // 1. Remove all AegisWarp WFP providers, sublayers, and filters (Dynamic, Permanent, SplitTunnel)
            if (!skipWfp)
            {
                try
                {
                    uint status = IpFilterNative.AegisIpFilterRemoveAllObjects(
                        in WfpProviderIdentifiers.DynamicProviderId,
                        in WfpProviderIdentifiers.DynamicSublayerId,
                        in WfpProviderIdentifiers.PermanentProviderId,
                        in WfpProviderIdentifiers.PermanentSublayerId,
                        in WfpProviderIdentifiers.SplitTunnelProviderId,
                        in WfpProviderIdentifiers.SplitTunnelSublayerId);

                    if (status != 0)
                    {
                        Console.Error.WriteLine($"[WFP] Cleanup returned Win32 status 0x{status:X8} (administrator elevation may be required).");
                        exitCode = 2;
                    }
                    else
                    {
                        Console.WriteLine("[WFP] Removed all AegisWarp WFP providers, sublayers, and filters.");
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[WFP] Cleanup failed: {ex.Message}");
                    exitCode = 2;
                }
            }

            // 2. Remove all AegisWarp NRPT DNS rules
            try
            {
                int removedNrpt = RemoveNrptRules(nrptHive, nrptSubKey);
                Console.WriteLine($"[NRPT] Removed {removedNrpt} AegisWarp DNS policy rule(s) from {nrptHive}\\{nrptSubKey}.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[NRPT] Cleanup failed: {ex.Message}");
                exitCode = 3;
            }

            // 3. Remove persisted route journal file
            try
            {
                if (File.Exists(routesFile))
                {
                    File.Delete(routesFile);
                    Console.WriteLine($"[Routes] Deleted persisted route journal '{routesFile}'.");
                }
                else
                {
                    Console.WriteLine("[Routes] No persisted route journal found.");
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Routes] Failed deleting route journal '{routesFile}': {ex.Message}");
                exitCode = 4;
            }

            // 4. Reset local Windows system proxy if left pointing to 127.0.0.1
            if (!skipProxy)
            {
                try
                {
                    using RegistryKey? inetKey = Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true);
                    string? proxyServer = inetKey?.GetValue("ProxyServer") as string;
                    if (inetKey is not null && proxyServer is not null &&
                        proxyServer.StartsWith("127.0.0.1:", StringComparison.OrdinalIgnoreCase))
                    {
                        inetKey.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                        inetKey.DeleteValue("ProxyServer", throwOnMissingValue: false);
                        Console.WriteLine("[Proxy] Cleared stale local system proxy (127.0.0.1).");
                    }

                    // The user-context proxy owner keeps its restore backup next to the app data.
                    // A run that applied the proxy and died before reverting leaves it behind, which
                    // would make the next restore read a stale backup; drop it here too.
                    string backupFile = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "AegisWarp",
                        "proxy_backup.json");
                    if (File.Exists(backupFile))
                    {
                        File.Delete(backupFile);
                        Console.WriteLine("[Proxy] Deleted stale user-context proxy backup.");
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[Proxy] Cleanup failed: {ex.Message}");
                }
            }

            return exitCode;
        }
        finally
        {
            Console.Out.Flush();
            Console.Error.Flush();
        }
    }

    internal static int RemoveNrptRules(RegistryHive hive, string subKeyPath)
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using (RegistryKey? readRoot = baseKey.OpenSubKey(subKeyPath, writable: false))
        {
            if (readRoot is null)
            {
                return 0;
            }

            bool any = false;
            foreach (string name in readRoot.GetSubKeyNames())
            {
                if (name.StartsWith(RuleKeyPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    any = true;
                    break;
                }
                using RegistryKey? sub = readRoot.OpenSubKey(name, writable: false);
                if (string.Equals(sub?.GetValue("DisplayName") as string, AegisWarpDisplayName, StringComparison.OrdinalIgnoreCase))
                {
                    any = true;
                    break;
                }
            }

            if (!any)
            {
                return 0;
            }
        }

        using RegistryKey? root = baseKey.OpenSubKey(subKeyPath, writable: true);
        if (root is null)
        {
            return 0;
        }

        int removed = 0;
        foreach (string name in root.GetSubKeyNames())
        {
            bool matchName = name.StartsWith(RuleKeyPrefix, StringComparison.OrdinalIgnoreCase);
            bool matchDisplay = false;
            if (!matchName)
            {
                using RegistryKey? sub = root.OpenSubKey(name, writable: false);
                matchDisplay = string.Equals(sub?.GetValue("DisplayName") as string, AegisWarpDisplayName, StringComparison.OrdinalIgnoreCase);
            }

            if (matchName || matchDisplay)
            {
                root.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
                removed++;
            }
        }

        return removed;
    }
}
