using AegisWarp.Common.Core;
using AegisWarp.Configurations.Contracts;
using AegisWarp.EntityMapping.Contracts;
using AegisWarp.ProcessCommunication.Contracts;
using Autofac;

namespace AegisWarp.ProcessCommunication.EntityMapping;

public sealed class OperatingModeToIpcMapper : IMapper<OperatingMode, OperatingModeIpc>
{
    public OperatingModeIpc Map(OperatingMode leftEntity) => (OperatingModeIpc)leftEntity;
}

public sealed class OperatingModeFromIpcMapper : IMapper<OperatingModeIpc, OperatingMode>
{
    public OperatingMode Map(OperatingModeIpc leftEntity) => (OperatingMode)leftEntity;
}

public sealed class TunnelStatusToIpcMapper : IMapper<TunnelStatus, TunnelStatusIpc>
{
    public TunnelStatusIpc Map(TunnelStatus leftEntity) => (TunnelStatusIpc)leftEntity;
}

public sealed class TunnelStatusFromIpcMapper : IMapper<TunnelStatusIpc, TunnelStatus>
{
    public TunnelStatus Map(TunnelStatusIpc leftEntity) => (TunnelStatus)leftEntity;
}

public sealed class TransportProtocolToIpcMapper : IMapper<TransportProtocol, TransportProtocolIpc>
{
    public TransportProtocolIpc Map(TransportProtocol leftEntity) => (TransportProtocolIpc)leftEntity;
}

public sealed class TransportProtocolFromIpcMapper : IMapper<TransportProtocolIpc, TransportProtocol>
{
    public TransportProtocol Map(TransportProtocolIpc leftEntity) => (TransportProtocol)leftEntity;
}

public sealed class KillSwitchModeToIpcMapper : IMapper<KillSwitchMode, KillSwitchModeIpc>
{
    public KillSwitchModeIpc Map(KillSwitchMode leftEntity) => (KillSwitchModeIpc)leftEntity;
}

public sealed class KillSwitchModeFromIpcMapper : IMapper<KillSwitchModeIpc, KillSwitchMode>
{
    public KillSwitchMode Map(KillSwitchModeIpc leftEntity) => (KillSwitchMode)leftEntity;
}

public sealed class SplitTunnelModeToIpcMapper : IMapper<SplitTunnelMode, SplitTunnelModeIpc>
{
    public SplitTunnelModeIpc Map(SplitTunnelMode leftEntity) => (SplitTunnelModeIpc)leftEntity;
}

public sealed class SplitTunnelModeFromIpcMapper : IMapper<SplitTunnelModeIpc, SplitTunnelMode>
{
    public SplitTunnelMode Map(SplitTunnelModeIpc leftEntity) => (SplitTunnelMode)leftEntity;
}

public sealed class RoutingEngineToIpcMapper : IMapper<RoutingEngineKind, RoutingEngineIpc>
{
    public RoutingEngineIpc Map(RoutingEngineKind leftEntity) => (RoutingEngineIpc)leftEntity;
}

public sealed class RoutingEngineFromIpcMapper : IMapper<RoutingEngineIpc, RoutingEngineKind>
{
    public RoutingEngineKind Map(RoutingEngineIpc leftEntity) => (RoutingEngineKind)leftEntity;
}

public sealed class DomainRouteOverrideToIpcMapper : IMapper<DomainRouteOverride, DomainRouteOverrideIpc>
{
    public DomainRouteOverrideIpc Map(DomainRouteOverride leftEntity) => (DomainRouteOverrideIpc)leftEntity;
}

public sealed class DomainRouteOverrideFromIpcMapper : IMapper<DomainRouteOverrideIpc, DomainRouteOverride>
{
    public DomainRouteOverride Map(DomainRouteOverrideIpc leftEntity) => (DomainRouteOverride)leftEntity;
}

public sealed class NetworkTrafficToIpcMapper : IMapper<NetworkTraffic, NetworkTrafficIpcEntity>
{
    public NetworkTrafficIpcEntity Map(NetworkTraffic leftEntity) => new()
    {
        BytesDownloaded = leftEntity.BytesDownloaded,
        BytesUploaded = leftEntity.BytesUploaded,
        UtcTimestamp = leftEntity.UtcTimestamp,
    };
}

public sealed class NetworkTrafficFromIpcMapper : IMapper<NetworkTrafficIpcEntity, NetworkTraffic>
{
    public NetworkTraffic Map(NetworkTrafficIpcEntity leftEntity)
    {
        ArgumentNullException.ThrowIfNull(leftEntity);
        DateTime utc = leftEntity.UtcTimestamp == default
            ? DateTime.UtcNow
            : DateTime.SpecifyKind(leftEntity.UtcTimestamp, DateTimeKind.Utc);
        return new NetworkTraffic(leftEntity.BytesDownloaded, leftEntity.BytesUploaded, utc);
    }
}

public sealed class AegisSettingsToIpcMapper : IMapper<AegisSettings, MainSettingsIpcEntity>
{
    public MainSettingsIpcEntity Map(AegisSettings leftEntity)
    {
        ArgumentNullException.ThrowIfNull(leftEntity);
        return new MainSettingsIpcEntity
        {
            Mode = (OperatingModeIpc)leftEntity.Mode,
            PreferredProtocol = (TransportProtocolIpc)leftEntity.PreferredProtocol,
            NetShieldLevel = (int)leftEntity.NetShield,
            KillSwitchMode = (KillSwitchModeIpc)leftEntity.KillSwitch,
            SplitTunnelMode = (SplitTunnelModeIpc)leftEntity.SplitTunnel,
            SplitTunnelAppPaths = [.. leftEntity.SplitTunnelAppPaths],
            SplitTunnelIps = [.. leftEntity.SplitTunnelIps],
            SplitTunnelDomains = [.. leftEntity.SplitTunnelDomains],
            CustomDnsServers = [.. leftEntity.CustomDnsServers],
            AllowLanAccess = leftEntity.AllowLanAccess,
            Ipv6LeakProtection = leftEntity.Ipv6LeakProtection,
            ModerateNat = leftEntity.ModerateNat,
            DisableWeakHostSetting = leftEntity.DisableWeakHostSetting,
            EnableDpiBypass = leftEntity.EnableDpiBypass,
            AutoReconnect = leftEntity.AutoReconnect,
            AutoReconnectMaxAttempts = leftEntity.AutoReconnectMaxAttempts,
            AutoReconnectDelaySeconds = leftEntity.AutoReconnectDelaySeconds,
        };
    }
}

public sealed class AegisSettingsFromIpcMapper : IMapper<MainSettingsIpcEntity, AegisSettings>
{
    public AegisSettings Map(MainSettingsIpcEntity leftEntity)
    {
        ArgumentNullException.ThrowIfNull(leftEntity);
        return new AegisSettings
        {
            Mode = (OperatingMode)leftEntity.Mode,
            PreferredProtocol = (TransportProtocol)leftEntity.PreferredProtocol,
            NetShield = Enum.IsDefined(typeof(NetShieldLevel), leftEntity.NetShieldLevel)
                ? (NetShieldLevel)leftEntity.NetShieldLevel
                : NetShieldLevel.Off,
            KillSwitch = (KillSwitchMode)leftEntity.KillSwitchMode,
            SplitTunnel = (SplitTunnelMode)leftEntity.SplitTunnelMode,
            SplitTunnelAppPaths = leftEntity.SplitTunnelAppPaths ?? [],
            SplitTunnelIps = leftEntity.SplitTunnelIps ?? [],
            SplitTunnelDomains = leftEntity.SplitTunnelDomains ?? [],
            CustomDnsServers = leftEntity.CustomDnsServers ?? [],
            AllowLanAccess = leftEntity.AllowLanAccess,
            Ipv6LeakProtection = leftEntity.Ipv6LeakProtection,
            ModerateNat = leftEntity.ModerateNat,
            DisableWeakHostSetting = leftEntity.DisableWeakHostSetting,
            EnableDpiBypass = leftEntity.EnableDpiBypass,
            // Older clients do not send the reconnect fields (ProtoMember 15-17 is additive);
            // clamp them to the documented ranges. 0 attempts means unlimited retries, so a
            // zero-filled default from an old client is safe (unlimited, not disabled).
            AutoReconnect = leftEntity.AutoReconnect,
            AutoReconnectMaxAttempts = Math.Clamp(leftEntity.AutoReconnectMaxAttempts, 0, 20),
            AutoReconnectDelaySeconds = Math.Clamp(leftEntity.AutoReconnectDelaySeconds, 0, 60),
        };
    }
}

public sealed class ProcessCommunicationEntityMappingModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<OperatingModeToIpcMapper>().As<IMapper<OperatingMode, OperatingModeIpc>>().SingleInstance();
        builder.RegisterType<OperatingModeFromIpcMapper>().As<IMapper<OperatingModeIpc, OperatingMode>>().SingleInstance();
        builder.RegisterType<TunnelStatusToIpcMapper>().As<IMapper<TunnelStatus, TunnelStatusIpc>>().SingleInstance();
        builder.RegisterType<TunnelStatusFromIpcMapper>().As<IMapper<TunnelStatusIpc, TunnelStatus>>().SingleInstance();
        builder.RegisterType<TransportProtocolToIpcMapper>().As<IMapper<TransportProtocol, TransportProtocolIpc>>().SingleInstance();
        builder.RegisterType<TransportProtocolFromIpcMapper>().As<IMapper<TransportProtocolIpc, TransportProtocol>>().SingleInstance();
        builder.RegisterType<KillSwitchModeToIpcMapper>().As<IMapper<KillSwitchMode, KillSwitchModeIpc>>().SingleInstance();
        builder.RegisterType<KillSwitchModeFromIpcMapper>().As<IMapper<KillSwitchModeIpc, KillSwitchMode>>().SingleInstance();
        builder.RegisterType<SplitTunnelModeToIpcMapper>().As<IMapper<SplitTunnelMode, SplitTunnelModeIpc>>().SingleInstance();
        builder.RegisterType<SplitTunnelModeFromIpcMapper>().As<IMapper<SplitTunnelModeIpc, SplitTunnelMode>>().SingleInstance();
        builder.RegisterType<RoutingEngineToIpcMapper>().As<IMapper<RoutingEngineKind, RoutingEngineIpc>>().SingleInstance();
        builder.RegisterType<RoutingEngineFromIpcMapper>().As<IMapper<RoutingEngineIpc, RoutingEngineKind>>().SingleInstance();
        builder.RegisterType<DomainRouteOverrideToIpcMapper>().As<IMapper<DomainRouteOverride, DomainRouteOverrideIpc>>().SingleInstance();
        builder.RegisterType<DomainRouteOverrideFromIpcMapper>().As<IMapper<DomainRouteOverrideIpc, DomainRouteOverride>>().SingleInstance();
        builder.RegisterType<NetworkTrafficToIpcMapper>().As<IMapper<NetworkTraffic, NetworkTrafficIpcEntity>>().SingleInstance();
        builder.RegisterType<NetworkTrafficFromIpcMapper>().As<IMapper<NetworkTrafficIpcEntity, NetworkTraffic>>().SingleInstance();
        builder.RegisterType<AegisSettingsToIpcMapper>().As<IMapper<AegisSettings, MainSettingsIpcEntity>>().SingleInstance();
        builder.RegisterType<AegisSettingsFromIpcMapper>().As<IMapper<MainSettingsIpcEntity, AegisSettings>>().SingleInstance();
    }
}
