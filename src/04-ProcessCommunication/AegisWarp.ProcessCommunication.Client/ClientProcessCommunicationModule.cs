using AegisWarp.ProcessCommunication.Common;
using Autofac;
using Microsoft.Win32;

namespace AegisWarp.ProcessCommunication.Client;

public sealed class ClientProcessCommunicationModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterInstance(new NamedPipeClientOptions(
            NamedPipeConfiguration.RegistryPath,
            NamedPipeConfiguration.RegistryKey,
            TimeSpan.FromSeconds(10))).SingleInstance();

        builder.Register(_ => new RegistryPipeNameStore(RegistryHive.LocalMachine))
            .As<IPipeNameStore>()
            .SingleInstance();

        builder.RegisterType<VersionMismatchResponseHandler>().AsSelf().InstancePerDependency();
        builder.RegisterType<NamedPipesConnectionFactory>().AsSelf().SingleInstance();
    }
}
