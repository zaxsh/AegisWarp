using AegisWarp.Client.Logic.Contracts;
using AegisWarp.ProcessCommunication.Common;
using Autofac;

namespace AegisWarp.Client.Logic;

public sealed class ClientLogicModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<ImmediateUiDispatcher>().As<IUiDispatcher>().SingleInstance();
        builder.RegisterType<DualModePipeNameStore>()
            .As<IPipeNameStore>()
            .SingleInstance();

        builder.RegisterType<LocalServiceSupervisor>().AsSelf().SingleInstance();
        builder.RegisterType<JsonSettingsStore>().As<ISettingsStore>().SingleInstance();
        builder.RegisterType<LocalProfilesManager>().As<IProfilesManager>().SingleInstance();
        builder.RegisterType<ServiceConnectionManager>()
            .As<IServiceConnectionManager>()
            .As<IProtectionServiceGateway>()
            .SingleInstance();
        builder.RegisterType<ProtectionOrchestrator>().As<IProtectionOrchestrator>().SingleInstance();
        builder.RegisterType<ClientSystemProxyCoordinator>().AsSelf().SingleInstance();
        builder.RegisterType<DomainInspectorService>().As<IDomainInspectorService>().SingleInstance();
        builder.RegisterType<UnsecuredWifiGuard>().As<IUnsecuredWifiGuard>().SingleInstance();
    }
}
