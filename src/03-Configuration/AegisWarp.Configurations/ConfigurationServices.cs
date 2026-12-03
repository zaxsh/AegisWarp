using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using Autofac;

namespace AegisWarp.Configurations;

public sealed class DefaultAegisConfiguration : IAegisConfiguration
{
    public TunnelTuningConfig TunnelTuning { get; } = new();
    public int LocalDnsProxyPort => 5354;
    public int LocalSmartProxyPort => 10808;
    public int MaxInMemoryLogEntries => 1024;
}

public static class BuiltInProfilesProvider
{
    public static IReadOnlyList<ConnectionProfile> GetBuiltInProfiles() =>
    [
        new(
            Id: "smart-everyday",
            Name: "Smart Everyday (Zero VPN Warnings)",
            Description: "Keeps native residential IP for banking, streaming, and anti-cheat while escalating blocked routes automatically.",
            IsBuiltIn: true,
            Settings: new AegisSettings
            {
                Mode = OperatingMode.SmartHybrid,
                PreferredProtocol = TransportProtocol.Auto,
                NetShield = NetShieldLevel.MalwareAdsAndTrackers,
                KillSwitch = KillSwitchMode.Dynamic,
                AllowLanAccess = true,
                Ipv6LeakProtection = true,
                ModerateNat = true,
                AutoProtectUnsecuredWifi = true,
                EnableDpiBypass = true,
            }),
        new(
            Id: "ultra-low-ping-gaming",
            Name: "Ultra-Low Ping Gaming",
            Description: "Zero-VPN-IP accelerator with Moderate NAT, encrypted DNS, and DPI bypass for minimal jitter.",
            IsBuiltIn: true,
            Settings: new AegisSettings
            {
                Mode = OperatingMode.ZeroVpnIpAccelerator,
                PreferredProtocol = TransportProtocol.DpiBypass,
                NetShield = NetShieldLevel.MalwareAndPhishing,
                KillSwitch = KillSwitchMode.Off,
                AllowLanAccess = true,
                Ipv6LeakProtection = false,
                ModerateNat = true,
                AutoProtectUnsecuredWifi = true,
                EnableDpiBypass = true,
            }),
        new(
            Id: "maximum-privacy",
            Name: "Maximum Privacy (Full Tunnel + Kill Switch)",
            Description: "Routes all traffic over nearest Anycast WireGuardNT edge with Kill Switch, NRPT DNS Lock, and IPv6 protection.",
            IsBuiltIn: true,
            Settings: new AegisSettings
            {
                Mode = OperatingMode.FullAnycastPrivacy,
                PreferredProtocol = TransportProtocol.WireGuardUdp,
                NetShield = NetShieldLevel.MalwareAdsAndTrackers,
                KillSwitch = KillSwitchMode.Dynamic,
                AllowLanAccess = true,
                Ipv6LeakProtection = true,
                ModerateNat = false,
                AutoProtectUnsecuredWifi = true,
                EnableDpiBypass = true,
            }),
        new(
            Id: "heavy-censorship-breakthrough",
            Name: "Heavy Censorship Breakthrough (Stealth + DPI)",
            Description: "Combines local TLS/QUIC DPI desync with Obfuscated UDP, MASQUE, and Stealth uTLS TCP/443 fallback.",
            IsBuiltIn: true,
            Settings: new AegisSettings
            {
                Mode = OperatingMode.SmartHybrid,
                PreferredProtocol = TransportProtocol.StealthTls,
                NetShield = NetShieldLevel.MalwareAdsAndTrackers,
                KillSwitch = KillSwitchMode.Dynamic,
                AllowLanAccess = true,
                Ipv6LeakProtection = true,
                ModerateNat = false,
                AutoProtectUnsecuredWifi = true,
                EnableDpiBypass = true,
            }),
    ];
}

public sealed class SettingsConflictResolver : ISettingsConflictResolver
{
    public const string CustomDnsVsNetShieldCode = "CUSTOM_DNS_NETSHIELD_BYPASS";
    public const string PermanentKillSwitchWithoutTunnelCode = "PERMANENT_KS_REQUIRES_FULL_TUNNEL";

    public IReadOnlyList<SettingsConflict> DetectConflicts(AegisSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var conflicts = new List<SettingsConflict>();

        if (settings.CustomDnsServers.Count > 0 && settings.NetShield != NetShieldLevel.Off)
        {
            conflicts.Add(new SettingsConflict(
                CustomDnsVsNetShieldCode,
                "Custom DNS overrides Local NetShield",
                "Local NetShield filters queries inside AegisWarp's local DNS proxy; disabling Local NetShield or keeping local DNS proxy active avoids conflicting expectations."));
        }

        if (settings.KillSwitch == KillSwitchMode.Permanent && settings.Mode == OperatingMode.ZeroVpnIpAccelerator)
        {
            conflicts.Add(new SettingsConflict(
                PermanentKillSwitchWithoutTunnelCode,
                "Permanent Kill Switch incompatible with Zero-VPN-IP Accelerator",
                "Permanent Kill Switch blocks non-tunnel traffic when disconnected; switch Kill Switch to Off/Dynamic or use Full Anycast Privacy mode."));
        }

        return conflicts;
    }

    public AegisSettings ResolveConflicts(AegisSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var resolved = settings;

        if (resolved.CustomDnsServers.Count > 0 && resolved.NetShield != NetShieldLevel.Off)
        {
            resolved = resolved with { NetShield = NetShieldLevel.Off };
        }

        if (resolved.KillSwitch == KillSwitchMode.Permanent && resolved.Mode == OperatingMode.ZeroVpnIpAccelerator)
        {
            resolved = resolved with { KillSwitch = KillSwitchMode.Off };
        }

        return resolved;
    }
}

public sealed class ConfigurationModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<DefaultAegisConfiguration>().As<IAegisConfiguration>().SingleInstance();
        builder.RegisterType<SettingsConflictResolver>().As<ISettingsConflictResolver>().SingleInstance();
    }
}
