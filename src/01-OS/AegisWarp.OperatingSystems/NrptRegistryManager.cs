using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;
using Microsoft.Win32;

namespace AegisWarp.OperatingSystems;

public sealed class NrptRegistryManager : INrptManager
{
    public const string DefaultNrptSubKey = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig";
    public const string RuleKeyPrefix = "AegisWarp_";
    public const string AegisDisplayName = "AegisWarp";

    private readonly RegistryHive _hive;
    private readonly string _nrptSubKeyPath;
    private readonly IAegisLogger _logger;

    public NrptRegistryManager(IAegisLogger logger)
        : this(RegistryHive.LocalMachine, DefaultNrptSubKey, logger)
    {
    }

    public NrptRegistryManager(RegistryHive hive, string nrptSubKeyPath, IAegisLogger logger)
    {
        _hive = hive;
        _nrptSubKeyPath = nrptSubKeyPath;
        _logger = logger;
    }

    public Task ApplyDnsLockAsync(IReadOnlyList<string> dnsServers, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dnsServers);
        ct.ThrowIfCancellationRequested();

        string effectiveDns = dnsServers.Count > 0
            ? string.Join(';', dnsServers.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()))
            : "127.0.0.1";

        using RegistryKey baseKey = RegistryKey.OpenBaseKey(_hive, RegistryView.Registry64);
        using RegistryKey policyRoot = baseKey.CreateSubKey(_nrptSubKeyPath, writable: true);

        CleanupExistingRules(policyRoot);

        string ruleName = $"{RuleKeyPrefix}CatchAll";
        using RegistryKey ruleKey = policyRoot.CreateSubKey(ruleName, writable: true);
        ruleKey.SetValue("Version", 2, RegistryValueKind.DWord);
        ruleKey.SetValue("Name", new[] { "." }, RegistryValueKind.MultiString);
        ruleKey.SetValue("GenericDNSServers", effectiveDns, RegistryValueKind.String);
        ruleKey.SetValue("ConfigOptions", 8, RegistryValueKind.DWord);
        ruleKey.SetValue("DisplayName", AegisDisplayName, RegistryValueKind.String);
        ruleKey.SetValue("Comment", "AegisWarp NRPT DNS Leak Lock", RegistryValueKind.String);

        _logger.Info("NRPT", $"Applied NRPT catch-all DNS lock -> [{effectiveDns}] in {_hive}\\{_nrptSubKeyPath}.");
        return Task.CompletedTask;
    }

    public Task RemoveDnsLockAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        using RegistryKey baseKey = RegistryKey.OpenBaseKey(_hive, RegistryView.Registry64);
        using (RegistryKey? readOnlyRoot = baseKey.OpenSubKey(_nrptSubKeyPath, writable: false))
        {
            if (readOnlyRoot is null || !HasAegisRules(readOnlyRoot))
            {
                return Task.CompletedTask;
            }
        }

        using RegistryKey? policyRoot = baseKey.OpenSubKey(_nrptSubKeyPath, writable: true);
        if (policyRoot is null)
        {
            return Task.CompletedTask;
        }

        int removed = CleanupExistingRules(policyRoot);
        if (removed > 0)
        {
            _logger.Info("NRPT", $"Removed {removed} AegisWarp NRPT rule(s) from {_hive}\\{_nrptSubKeyPath}.");
        }
        return Task.CompletedTask;
    }

    private static bool HasAegisRules(RegistryKey policyRoot)
    {
        foreach (string subKeyName in policyRoot.GetSubKeyNames())
        {
            if (subKeyName.StartsWith(RuleKeyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            using RegistryKey? sub = policyRoot.OpenSubKey(subKeyName, writable: false);
            if (string.Equals(sub?.GetValue("DisplayName") as string, AegisDisplayName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static int CleanupExistingRules(RegistryKey policyRoot)
    {
        int removed = 0;
        foreach (string subKeyName in policyRoot.GetSubKeyNames())
        {
            bool matchByName = subKeyName.StartsWith(RuleKeyPrefix, StringComparison.OrdinalIgnoreCase);
            bool matchByDisplay = false;
            if (!matchByName)
            {
                using RegistryKey? sub = policyRoot.OpenSubKey(subKeyName, writable: false);
                string? display = sub?.GetValue("DisplayName") as string;
                matchByDisplay = string.Equals(display, AegisDisplayName, StringComparison.OrdinalIgnoreCase);
            }

            if (matchByName || matchByDisplay)
            {
                policyRoot.DeleteSubKeyTree(subKeyName, throwOnMissingSubKey: false);
                removed++;
            }
        }
        return removed;
    }
}
