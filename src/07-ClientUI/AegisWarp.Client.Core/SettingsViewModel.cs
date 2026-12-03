using System.Collections.ObjectModel;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.OperatingSystems.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegisWarp.Client.Core;

public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly ISettingsStore _settingsStore;
    private readonly ISettingsConflictResolver _conflictResolver;
    private readonly IProtectionOrchestrator _orchestrator;
    private readonly IInstalledAppsDiscoverer _appsDiscoverer;
    private readonly IStartupRegistrationManager _startupManager;
    private readonly ILocalFilterCaManager? _caManager;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _isYoutubeFilterTrusted;

    [ObservableProperty]
    private int _selectedModeIndex;

    [ObservableProperty]
    private int _selectedProtocolIndex;

    [ObservableProperty]
    private int _selectedNetShieldIndex = (int)NetShieldLevel.MalwareAdsAndTrackers;

    [ObservableProperty]
    private int _selectedKillSwitchIndex = (int)KillSwitchMode.Dynamic;

    [ObservableProperty]
    private int _selectedSplitTunnelIndex = (int)SplitTunnelMode.Disabled;

    [ObservableProperty]
    private bool _allowLanAccess = true;

    [ObservableProperty]
    private bool _ipv6LeakProtection = true;

    [ObservableProperty]
    private bool _moderateNat = true;

    [ObservableProperty]
    private bool _autoConnectOnLaunch;

    [ObservableProperty]
    private bool _autoProtectUnsecuredWifi = true;

    [ObservableProperty]
    private bool _disableWeakHostSetting = true;

    [ObservableProperty]
    private bool _enableDpiBypass = true;

    [ObservableProperty]
    private string _customDnsText = string.Empty;

    [ObservableProperty]
    private string _splitTunnelAppsText = string.Empty;

    [ObservableProperty]
    private string _splitTunnelIpsText = string.Empty;

    [ObservableProperty]
    private string _splitTunnelDomainsText = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public ObservableCollection<SettingsConflict> ActiveConflicts { get; } = [];
    public ObservableCollection<DiscoveredApplication> DiscoveredApps { get; } = [];

    public IReadOnlyList<string> OperatingModeOptions { get; } =
    [
        "Smart Hybrid",
        "Accelerator (Native IP)",
        "Full Tunnel",
    ];

    public IReadOnlyList<string> ProtocolOptions { get; } =
    [
        "Auto",
        "DPI-Bypass Only",
        "WireGuardNT",
        "AmneziaWG",
        "MASQUE (QUIC)",
        "Stealth TLS (443)",
        "Custom Config",
    ];

    public IReadOnlyList<string> NetShieldOptions { get; } =
    [
        "Off",
        "Malware",
        "Malware & Ads",
        "Strict (+ Adult)",
    ];

    public IReadOnlyList<string> KillSwitchOptions { get; } =
    [
        "Off",
        "Dynamic",
        "Permanent",
    ];

    public IReadOnlyList<string> SplitTunnelOptions { get; } =
    [
        "Off",
        "Exclude apps/IPs",
        "Include apps/IPs only",
    ];

    public SettingsViewModel(
        ISettingsStore settingsStore,
        ISettingsConflictResolver conflictResolver,
        IProtectionOrchestrator orchestrator,
        IInstalledAppsDiscoverer appsDiscoverer,
        IStartupRegistrationManager startupManager,
        ILocalFilterCaManager? caManager = null)
    {
        _settingsStore = settingsStore;
        _conflictResolver = conflictResolver;
        _orchestrator = orchestrator;
        _appsDiscoverer = appsDiscoverer;
        _startupManager = startupManager;
        _caManager = caManager;
        StartWithWindows = startupManager.IsEnabled();
        IsYoutubeFilterTrusted = caManager?.IsTrustedInCurrentUserRoot() ?? false;
        LoadFromSettings(settingsStore.Current);
    }

    public bool HasConflicts => ActiveConflicts.Count > 0;
    public string YoutubeFilterStatusText => IsYoutubeFilterTrusted ? "Active" : "Off";
    public string YoutubeFilterActionText => IsYoutubeFilterTrusted ? "Disable" : "Enable";

    partial void OnIsYoutubeFilterTrustedChanged(bool value)
    {
        OnPropertyChanged(nameof(YoutubeFilterStatusText));
        OnPropertyChanged(nameof(YoutubeFilterActionText));
    }

    [RelayCommand]
    public void ToggleYoutubeFilter()
    {
        if (_caManager is null)
        {
            StatusMessage = "Local Filter CA manager unavailable.";
            return;
        }

        if (IsYoutubeFilterTrusted)
        {
            _caManager.Uninstall();
            IsYoutubeFilterTrusted = false;
            StatusMessage = "YouTube Ad Filter disabled and local CA removed.";
        }
        else
        {
            bool trusted = _caManager.InstallOrEnsureTrusted();
            IsYoutubeFilterTrusted = trusted;
            StatusMessage = trusted
                ? "YouTube Ad Filter enabled (scoped to youtube.com)."
                : "Local CA installation was cancelled.";
        }
    }

    partial void OnSelectedModeIndexChanged(int value) => RecomputeConflicts();
    partial void OnSelectedNetShieldIndexChanged(int value) => RecomputeConflicts();
    partial void OnSelectedKillSwitchIndexChanged(int value) => RecomputeConflicts();
    partial void OnCustomDnsTextChanged(string value) => RecomputeConflicts();

    public void LoadFromSettings(AegisSettings settings)
    {
        SelectedModeIndex = (int)settings.Mode;
        SelectedProtocolIndex = (int)settings.PreferredProtocol;
        SelectedNetShieldIndex = (int)settings.NetShield;
        SelectedKillSwitchIndex = (int)settings.KillSwitch;
        SelectedSplitTunnelIndex = (int)settings.SplitTunnel;
        AllowLanAccess = settings.AllowLanAccess;
        Ipv6LeakProtection = settings.Ipv6LeakProtection;
        ModerateNat = settings.ModerateNat;
        AutoConnectOnLaunch = settings.AutoConnectOnLaunch;
        AutoProtectUnsecuredWifi = settings.AutoProtectUnsecuredWifi;
        DisableWeakHostSetting = settings.DisableWeakHostSetting;
        EnableDpiBypass = settings.EnableDpiBypass;
        CustomDnsText = string.Join(", ", settings.CustomDnsServers);
        SplitTunnelAppsText = string.Join(Environment.NewLine, settings.SplitTunnelAppPaths);
        SplitTunnelIpsText = string.Join(", ", settings.SplitTunnelIps);
        SplitTunnelDomainsText = string.Join(", ", settings.SplitTunnelDomains);
        RecomputeConflicts();
    }

    public AegisSettings BuildDraftSettings() => new()
    {
        Mode = (OperatingMode)Math.Clamp(SelectedModeIndex, 0, 2),
        PreferredProtocol = (TransportProtocol)Math.Clamp(SelectedProtocolIndex, 0, 6),
        NetShield = (NetShieldLevel)Math.Clamp(SelectedNetShieldIndex, 0, 3),
        KillSwitch = (KillSwitchMode)Math.Clamp(SelectedKillSwitchIndex, 0, 2),
        SplitTunnel = (SplitTunnelMode)Math.Clamp(SelectedSplitTunnelIndex, 0, 2),
        AllowLanAccess = AllowLanAccess,
        Ipv6LeakProtection = Ipv6LeakProtection,
        ModerateNat = ModerateNat,
        AutoConnectOnLaunch = AutoConnectOnLaunch,
        AutoProtectUnsecuredWifi = AutoProtectUnsecuredWifi,
        DisableWeakHostSetting = DisableWeakHostSetting,
        EnableDpiBypass = EnableDpiBypass,
        CustomDnsServers = ParseTokens(CustomDnsText),
        SplitTunnelAppPaths = ParseLines(SplitTunnelAppsText),
        SplitTunnelIps = ParseTokens(SplitTunnelIpsText),
        SplitTunnelDomains = ParseTokens(SplitTunnelDomainsText),
    };

    [RelayCommand]
    public async Task SaveSettingsAsync()
    {
        _startupManager.SetEnabled(StartWithWindows, Environment.ProcessPath ?? string.Empty);
        AegisSettings draft = BuildDraftSettings();
        try
        {
            await _orchestrator.ApplySettingsAsync(draft);
            LoadFromSettings(_settingsStore.Current);
            StatusMessage = "Settings saved and applied cleanly.";
        }
        catch (Exception ex)
        {
            await _settingsStore.SaveAsync(draft);
            LoadFromSettings(_settingsStore.Current);
            StatusMessage = $"Saved locally (service offline: {ex.Message}).";
        }
    }

    [RelayCommand]
    public async Task DiscoverAppsAsync()
    {
        IReadOnlyList<DiscoveredApplication> apps = await _appsDiscoverer.DiscoverInstalledBrowsersAndAppsAsync();
        DiscoveredApps.Clear();
        foreach (DiscoveredApplication app in apps)
        {
            DiscoveredApps.Add(app);
        }
        StatusMessage = $"Discovered {apps.Count} installed browsers/apps.";
    }

    [RelayCommand]
    public void AddDiscoveredAppToSplitTunnel(DiscoveredApplication? app)
    {
        if (app is null || string.IsNullOrWhiteSpace(app.ExecutablePath))
        {
            return;
        }

        IReadOnlyList<string> existing = ParseLines(SplitTunnelAppsText);
        if (!existing.Contains(app.ExecutablePath, StringComparer.OrdinalIgnoreCase))
        {
            SplitTunnelAppsText = string.Join(Environment.NewLine, existing.Append(app.ExecutablePath));
        }
        if (SelectedSplitTunnelIndex == (int)SplitTunnelMode.Disabled)
        {
            SelectedSplitTunnelIndex = (int)SplitTunnelMode.Exclude;
        }
        StatusMessage = $"Added '{app.Name}' to Split Tunnel app list.";
    }

    [RelayCommand]
    public async Task RefreshBlocklistsAsync()
    {
        try
        {
            await _orchestrator.UpdateBlocklistsAsync();
            StatusMessage = "NetShield blocklists refreshed.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private void RecomputeConflicts()
    {
        ActiveConflicts.Clear();
        IReadOnlyList<SettingsConflict> detected = _conflictResolver.DetectConflicts(BuildDraftSettings());
        foreach (SettingsConflict conflict in detected)
        {
            ActiveConflicts.Add(conflict);
        }
        OnPropertyChanged(nameof(HasConflicts));
    }

    private static string[] ParseTokens(string raw)
        => raw.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string[] ParseLines(string raw)
        => raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
