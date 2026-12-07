using System.Runtime.InteropServices;
using System.Security.Principal;
using AegisWarp.Logging.Contracts;
using AegisWarp.OperatingSystems.Contracts;
using AegisWarp.Serialization.Contracts;
using Microsoft.Win32;

namespace AegisWarp.OperatingSystems;

public sealed partial class WindowsSystemProxyManager : ISystemProxyManager
{
    public const string DefaultInternetSettingsSubKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private const string DefaultProxyOverride = "localhost;127.*;10.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;192.168.*;<local>";

    private const int InternetOptionRefresh = 37;
    private const int InternetOptionSettingsChanged = 39;

    private sealed record ProxyBackupState(
        int OriginalEnable,
        string? OriginalServer,
        string? OriginalOverride,
        string? OriginalAutoConfigUrl = null);

    private readonly RegistryHive _hive;
    private readonly string _subKeyPath;
    private readonly string _backupFilePath;
    private readonly IJsonSerializer _serializer;
    private readonly IAegisLogger _logger;
    private readonly bool _notifyWinInet;
    private readonly object _sync = new();

    public WindowsSystemProxyManager(
        IJsonSerializer serializer,
        IAegisLogger logger)
        : this(
            RegistryHive.CurrentUser,
            DefaultInternetSettingsSubKey,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AegisWarp", "proxy_backup.json"),
            serializer,
            logger,
            notifyWinInet: true)
    {
    }

    public WindowsSystemProxyManager(
        RegistryHive hive,
        string subKeyPath,
        string backupFilePath,
        IJsonSerializer serializer,
        IAegisLogger logger,
        bool notifyWinInet = false)
    {
        _hive = hive;
        _subKeyPath = subKeyPath;
        _backupFilePath = backupFilePath;
        _serializer = serializer;
        _logger = logger;
        _notifyWinInet = notifyWinInet;
    }

    public bool IsProxyActive { get; private set; }

    public static bool IsRunningAsLocalSystem()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return identity.IsSystem;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public Task ApplyLocalProxyAsync(string host, int port, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (port <= 0 || port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port));
        }
        ct.ThrowIfCancellationRequested();

        if (_notifyWinInet && IsRunningAsLocalSystem())
        {
            _logger.Info("SystemProxy", "Running in Session 0 LocalSystem; delegating interactive browser proxy configuration to the user-session client.");
            IsProxyActive = false;
            return Task.CompletedTask;
        }

        lock (_sync)
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(_hive, RegistryView.Registry64);
            using RegistryKey settingsKey = baseKey.CreateSubKey(_subKeyPath, writable: true);

            if (!File.Exists(_backupFilePath))
            {
                int origEnable = settingsKey.GetValue("ProxyEnable") is int e ? e : 0;
                string? origServer = settingsKey.GetValue("ProxyServer") as string;
                string? origOverride = settingsKey.GetValue("ProxyOverride") as string;
                string? origAutoConfigUrl = settingsKey.GetValue("AutoConfigURL") as string;

                // Do not overwrite backup if an AegisWarp proxy is already active from an ungraceful exit
                if (!(origEnable == 1 && origServer is not null && origServer.StartsWith("127.0.0.1:", StringComparison.OrdinalIgnoreCase)))
                {
                    string? dir = Path.GetDirectoryName(_backupFilePath);
                    if (!string.IsNullOrWhiteSpace(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    string json = _serializer.Serialize(new ProxyBackupState(origEnable, origServer, origOverride, origAutoConfigUrl));
                    File.WriteAllText(_backupFilePath, json);
                }
            }

            string endpoint = $"{host.Trim()}:{port}";
            settingsKey.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
            settingsKey.SetValue("ProxyServer", endpoint, RegistryValueKind.String);
            settingsKey.SetValue("ProxyOverride", DefaultProxyOverride, RegistryValueKind.String);
            settingsKey.DeleteValue("AutoConfigURL", throwOnMissingValue: false);
            IsProxyActive = true;

            if (_notifyWinInet)
            {
                NotifyWinInetOptionsChanged();
            }

            _logger.Info("SystemProxy", $"Configured Windows system proxy -> {endpoint}");
        }

        return Task.CompletedTask;
    }

    public Task RestoreOriginalProxyAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (_notifyWinInet && IsRunningAsLocalSystem())
        {
            IsProxyActive = false;
            return Task.CompletedTask;
        }

        lock (_sync)
        {
            int restoredEnable = 0;
            string? restoredServer = null;
            string? restoredOverride = null;
            string? restoredAutoConfigUrl = null;

            using RegistryKey baseKey = RegistryKey.OpenBaseKey(_hive, RegistryView.Registry64);
            using RegistryKey? settingsKey = baseKey.OpenSubKey(_subKeyPath, writable: true);
            if (settingsKey is not null)
            {
                if (File.Exists(_backupFilePath))
                {
                    try
                    {
                        string json = File.ReadAllText(_backupFilePath);
                        ProxyBackupState? backup = _serializer.Deserialize<ProxyBackupState>(json);
                        if (backup is not null)
                        {
                            restoredEnable = backup.OriginalEnable;
                            restoredServer = backup.OriginalServer;
                            restoredOverride = backup.OriginalOverride;
                            restoredAutoConfigUrl = backup.OriginalAutoConfigUrl;

                            settingsKey.SetValue("ProxyEnable", backup.OriginalEnable, RegistryValueKind.DWord);
                            if (backup.OriginalServer is not null)
                                settingsKey.SetValue("ProxyServer", backup.OriginalServer, RegistryValueKind.String);
                            else
                                settingsKey.DeleteValue("ProxyServer", throwOnMissingValue: false);

                            if (backup.OriginalOverride is not null)
                                settingsKey.SetValue("ProxyOverride", backup.OriginalOverride, RegistryValueKind.String);
                            else
                                settingsKey.DeleteValue("ProxyOverride", throwOnMissingValue: false);

                            if (backup.OriginalAutoConfigUrl is not null)
                                settingsKey.SetValue("AutoConfigURL", backup.OriginalAutoConfigUrl, RegistryValueKind.String);
                            else
                                settingsKey.DeleteValue("AutoConfigURL", throwOnMissingValue: false);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn("SystemProxy", $"Backup restore fallback to direct: {ex.Message}");
                        settingsKey.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                    }
                    File.Delete(_backupFilePath);
                }
                else
                {
                    string? currentServer = settingsKey.GetValue("ProxyServer") as string;
                    if (currentServer is not null && currentServer.StartsWith("127.0.0.1:", StringComparison.OrdinalIgnoreCase))
                    {
                        settingsKey.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                    }
                    restoredEnable = settingsKey.GetValue("ProxyEnable") is int e ? e : 0;
                    restoredServer = settingsKey.GetValue("ProxyServer") as string;
                    restoredOverride = settingsKey.GetValue("ProxyOverride") as string;
                    restoredAutoConfigUrl = settingsKey.GetValue("AutoConfigURL") as string;
                }
            }

            IsProxyActive = false;
            if (_notifyWinInet)
            {
                NotifyWinInetOptionsChanged();
            }

            _logger.Info(
                "SystemProxy",
                $"Restored original Windows system proxy settings (ProxyEnable={restoredEnable}, ProxyServer='{restoredServer ?? string.Empty}').");
        }

        return Task.CompletedTask;
    }

    // INTERNET_OPTION_PER_CONNECTION_OPTION is deliberately not used here. The
    // InternetSetOptionW(NULL, ...) form requires INTERNET_PER_CONN_OPTION_LIST,
    // whose field width is not representable by Marshal.StructureToPtr: the list
    // carries 32-bit DWORD members laid out with 8-byte alignment, so it is 40
    // bytes on x64, while the option array mixes a DWORD union with pointers.
    // Passing a mismatched buffer makes WinINet dereference garbage (access
    // violation, or ERROR_INVALID_PARAMETER 87) and the user proxy is never
    // applied even though the registry already says ProxyEnable=1.
    // WinINet already reads HKCU\...\Internet Settings directly (access type 3
    // = PROXY_TYPE_DIRECT | PROXY_TYPE_PROXY), so writing the registry and
    // broadcasting INTERNET_OPTION_SETTINGS_CHANGED is the supported path.
    private static void NotifyWinInetOptionsChanged()
    {
        _ = InternetSetOption(nint.Zero, InternetOptionSettingsChanged, nint.Zero, 0);
        _ = InternetSetOption(nint.Zero, InternetOptionRefresh, nint.Zero, 0);
    }

    [LibraryImport("wininet.dll", EntryPoint = "InternetSetOptionW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InternetSetOption(nint hInternet, int dwOption, nint lpBuffer, int dwBufferLength);
}

public sealed class WindowsStartupRegistrationManager : IStartupRegistrationManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "AegisWarp";

    public bool IsEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(AppValueName) is string value && !string.IsNullOrWhiteSpace(value);
    }

    public void SetEnabled(bool enabled, string executablePath)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (enabled && !string.IsNullOrWhiteSpace(executablePath))
        {
            key.SetValue(AppValueName, $"\"{executablePath.Trim()}\"", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(AppValueName, throwOnMissingValue: false);
        }
    }
}