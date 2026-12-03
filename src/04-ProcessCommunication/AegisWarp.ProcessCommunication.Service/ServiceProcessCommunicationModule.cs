using AegisWarp.ProcessCommunication.Contracts;
using Autofac;

namespace AegisWarp.ProcessCommunication.Service;

public sealed class ServiceProcessCommunicationModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<ControllerRetryManager>().As<IControllerRetryManager>().SingleInstance();
        builder.RegisterType<BroadcastStreamHub<ProtectionStateIpcEntity>>().AsSelf().SingleInstance();
        builder.RegisterType<BroadcastStreamHub<TelemetryMetricsIpcEntity>>().AsSelf().SingleInstance();
        builder.RegisterType<BroadcastStreamHub<NetShieldStatsIpcEntity>>().AsSelf().SingleInstance();
        builder.RegisterType<BroadcastStreamHub<DomainRouteEventIpcEntity>>().AsSelf().SingleInstance();
        builder.RegisterType<BroadcastStreamHub<EndpointProbeSummaryIpcEntity>>().AsSelf().SingleInstance();
        builder.RegisterType<AegisControlGrpcService>().AsSelf().SingleInstance();
        builder.RegisterType<AegisStreamGrpcService>().AsSelf().SingleInstance();
    }
}
