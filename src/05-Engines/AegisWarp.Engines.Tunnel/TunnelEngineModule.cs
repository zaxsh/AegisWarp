using AegisWarp.Engines.Contracts;
using Autofac;

namespace AegisWarp.Engines.Tunnel;

public static class AnycastEndpointCatalog
{
    public static IReadOnlyList<string> DefaultAnycastCidrs { get; } =
    [
        "162.159.192.0/24",
        "162.159.193.0/24",
        "162.159.195.0/24",
        "188.114.96.0/24",
        "188.114.97.0/24",
        "188.114.98.0/24",
        "188.114.99.0/24",
    ];

    public static IReadOnlyList<int> DefaultWarpPorts { get; } = [2408, 500, 1701, 4500, 443, 894, 987];
}

public sealed class TunnelEngineModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<WarpAnonymousProvisioner>().As<IAnycastProvisioner>().SingleInstance();
        builder.RegisterType<UdpAnycastProbeTransport>().As<IEndpointProbeTransport>().SingleInstance();
        builder.RegisterType<AnycastEndpointProber>().As<IAnycastEndpointProber>().SingleInstance();
        builder.RegisterType<UdpDontFragmentMtuProbeSender>().As<IMtuProbeSender>().SingleInstance();
        builder.RegisterType<PathMtuDiscoverer>().AsSelf().SingleInstance();
        builder.RegisterType<ServerRouteJournal>().AsSelf().SingleInstance();

        builder.RegisterType<WireGuardNtTransport>().As<ITunnelTransport>().SingleInstance();
        builder.RegisterType<ObfuscatedUdpTransport>().As<ITunnelTransport>().SingleInstance();
        builder.RegisterType<MasqueHttp3Transport>().As<ITunnelTransport>().SingleInstance();
        builder.RegisterType<StealthUtlsTransport>().As<ITunnelTransport>().SingleInstance();
        builder.RegisterType<ByoConfigTransport>().As<ITunnelTransport>().SingleInstance();

        builder.RegisterType<TunnelOrchestrator>().As<ITunnelOrchestrator>().SingleInstance();
    }
}
