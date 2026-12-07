using System.Diagnostics;
using Microsoft.Win32;

namespace AegisWarp.Client.Modes;

internal static class NrptWatchdogModeRunner
{
    private const string DefaultNrptRegistryPath = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig";
    private const string RuleKeyPrefix = "AegisWarp_";
    private const string AegisWarpDisplayName = "AegisWarp";

    public static int Run(string[] args)
    {
        bool force = false;
        int? pid = null;
        RegistryHive hive = RegistryHive.LocalMachine;
        string subKeyPath = DefaultNrptRegistryPath;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--force", StringComparison.OrdinalIgnoreCase))
            {
                force = true;
            }
            else if (string.Equals(arg, "--pid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!int.TryParse(args[++i], out int parsedPid) || parsedPid <= 0)
                {
                    return 1;
                }
                pid = parsedPid;
            }
            else if (string.Equals(arg, "--hive", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                string hiveName = args[++i];
                hive = string.Equals(hiveName, "HKCU", StringComparison.OrdinalIgnoreCase)
                    ? RegistryHive.CurrentUser
                    : RegistryHive.LocalMachine;
            }
            else if (string.Equals(arg, "--subkey", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                subKeyPath = args[++i];
            }
            else
            {
                return 1;
            }
        }

        if (force)
        {
            return DeleteRulesOrReportFailure(hive, subKeyPath);
        }

        if (pid.HasValue)
        {
            try
            {
                using var process = Process.GetProcessById(pid.Value);
                process.WaitForExit();
            }
            catch (ArgumentException)
            {
                // Target process already exited before watchdog attached.
            }

            return DeleteRulesOrReportFailure(hive, subKeyPath);
        }

        return 1;
    }

    /// <summary>
    /// Deletes the AegisWarp NRPT rules, converting any access failure into a clean
    /// diagnostic and a stable exit code instead of an unhandled exception. The
    /// scheduled boot task runs as LocalSystem, so the access-denied path is only hit
    /// when an operator runs the watchdog by hand without elevation.
    /// Exit codes: 0 = cleaned, 5 = access denied (elevation required), 3 = other registry failure.
    /// </summary>
    private static int DeleteRulesOrReportFailure(RegistryHive hive, string subKeyPath)
    {
        try
        {
            DeleteAegisWarpNrptRules(hive, subKeyPath);
            return 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(
                $"[Watchdog] Access denied while deleting NRPT rules under {hive}\\{subKeyPath}: {ex.Message} " +
                "Run --watchdog from an elevated prompt (the AegisWarpNrptRecovery boot task runs as LocalSystem).");
            return 5;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine($"[Watchdog] Failed to delete NRPT rules under {hive}\\{subKeyPath}: {ex.Message}");
            return 3;
        }
    }

    internal static int DeleteAegisWarpNrptRules(RegistryHive hive = RegistryHive.LocalMachine, string subKeyPath = DefaultNrptRegistryPath)
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey? root = baseKey.OpenSubKey(subKeyPath, writable: true);
        if (root is null)
        {
            return 0;
        }

        int removed = 0;
        foreach (string subKeyName in root.GetSubKeyNames())
        {
            bool matchesName = subKeyName.StartsWith(RuleKeyPrefix, StringComparison.OrdinalIgnoreCase);
            bool matchesDisplay = false;
            if (!matchesName)
            {
                using RegistryKey? subKey = root.OpenSubKey(subKeyName, writable: false);
                matchesDisplay = string.Equals(subKey?.GetValue("DisplayName") as string, AegisWarpDisplayName, StringComparison.OrdinalIgnoreCase);
            }

            if (matchesName || matchesDisplay)
            {
                root.DeleteSubKeyTree(subKeyName, throwOnMissingSubKey: false);
                removed++;
            }
        }

        return removed;
    }
}
