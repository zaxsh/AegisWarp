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
    private const int InternetOptionPerConnectionOption = 75;

    private const uint InternetPerConnFlags = 1;
    private const uint InternetPerConnProxyServer = 2;
    private const uint InternetPerConnProxyBypass = 3;
    private const uint InternetPerConnAutoconfigUrl = 4;

    private const uint ProxyTypeDirect = 0x00000001;
    private const uint ProxyTypeProxy = 0x00000002;
    private const uint ProxyTypeAutoProxyUrl = 0x00000004;
    private const uint ProxyTypeAutoDetect = 0x00000008;

    private sealed record ProxyBackupState(
        int OriginalEnable,
        string? OriginalServer,
        string? OriginalOverride,
        string? OriginalAutoConfigUrl = null);

    [StructLayout(LayoutKind.Explicit)]
    private struct InternetPerConnOptionValue
    {
        [FieldOffset(0)]
        public uint DwValue;

        [FieldOffset(0)]
        public nint PszValue;

        [FieldOffset(0)]
        public long FtValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InternetPerConnOption
    {
        public uint DwOption;
        public InternetPerConnOptionValue Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InternetPerConnOptionList
    {
        public uint DwSize;
        public nint PszConnection;
        public uint DwOptionCount;
        public uint DwOptionError;
        public nint POptions;
    }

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
                ApplyPerConnectionWinInetOptions(
                    flags: ProxyTypeDirect | ProxyTypeProxy,
                    proxyServer: endpoint,
                    proxyBypass: DefaultProxyOverride,
                    autoConfigUrl: string.Empty);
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
                uint flags = ProxyTypeDirect
                    | (restoredEnable == 1 ? ProxyTypeProxy : ProxyTypeAutoDetect)
                    | (!string.IsNullOrWhiteSpace(restoredAutoConfigUrl) ? ProxyTypeAutoProxyUrl : 0u);

                ApplyPerConnectionWinInetOptions(
                    flags: flags,
                    proxyServer: restoredServer ?? string.Empty,
                    proxyBypass: restoredOverride ?? string.Empty,
                    autoConfigUrl: restoredAutoConfigUrl ?? string.Empty);
                NotifyWinInetOptionsChanged();
            }
            _logger.Info("SystemProxy", "Restored original Windows system proxy settings.");
        }

        return Task.CompletedTask;
    }

    private void ApplyPerConnectionWinInetOptions(uint flags, string proxyServer, string proxyBypass, string autoConfigUrl)
    {
        nint proxyServerPtr = nint.Zero;
        nint proxyBypassPtr = nint.Zero;
        nint autoConfigPtr = nint.Zero;
        nint optionsPtr = nint.Zero;
        nint listPtr = nint.Zero;

        try
        {
            proxyServerPtr = Marshal.StringToHGlobalUni(proxyServer);
            proxyBypassPtr = Marshal.StringToHGlobalUni(proxyBypass);
            autoConfigPtr = Marshal.StringToHGlobalUni(autoConfigUrl);

            var options = new InternetPerConnOption[]
            {
                new()
                {
                    DwOption = InternetPerConnFlags,
                    Value = new InternetPerConnOptionValue { DwValue = flags },
                },
                new()
                {
                    DwOption = InternetPerConnProxyServer,
                    Value = new InternetPerConnOptionValue { PszValue = proxyServerPtr },
                },
                new()
                {
                    DwOption = InternetPerConnProxyBypass,
                    Value = new InternetPerConnOptionValue { PszValue = proxyBypassPtr },
                },
                new()
                {
                    DwOption = InternetPerConnAutoconfigUrl,
                    Value = new InternetPerConnOptionValue { PszValue = autoConfigPtr },
                },
            };

            int optionSize = Marshal.SizeOf<InternetPerConnOption>();
            optionsPtr = Marshal.AllocHGlobal(optionSize * options.Length);
            for (int i = 0; i < options.Length; i++)
            {
                Marshal.StructureToPtr(options[i], nint.Add(optionsPtr, i * optionSize), fDeleteOld: false);
            }

            int listSize = Marshal.SizeOf<InternetPerConnOptionList>();
            var list = new InternetPerConnOptionList
            {
                DwSize = (uint)listSize,
                PszConnection = nint.Zero,
                DwOptionCount = (uint)options.Length,
                DwOptionError = 0,
                POptions = optionsPtr,
            };

            listPtr = Marshal.AllocHGlobal(listSize);
            Marshal.StructureToPtr(list, listPtr, fDeleteOld: false);

            if (!InternetSetOption(nint.Zero, InternetOptionPerConnectionOption, listPtr, listSize))
            {
                int err = Marshal.GetLastWin32Error();
                _logger.Warn("SystemProxy", $"InternetSetOptionW(INTERNET_OPTION_PER_CONNECTION_OPTION) returned false (Win32Error={err}).");
            }
        }
        finally
        {
            if (listPtr != nint.Zero) Marshal.FreeHGlobal(listPtr);
            if (optionsPtr != nint.Zero) Marshal.FreeHGlobal(optionsPtr);
            if (autoConfigPtr != nint.Zero) Marshal.FreeHGlobal(autoConfigPtr);
            if (proxyBypassPtr != nint.Zero) Marshal.FreeHGlobal(proxyBypassPtr);
            if (proxyServerPtr != nint.Zero) Marshal.FreeHGlobal(proxyServerPtr);
        }
    }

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
