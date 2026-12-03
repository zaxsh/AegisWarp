using Autofac;

namespace AegisWarp.NetworkFilter;

public sealed class NetworkFilterModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<NativeWfpClient>().As<IWfpNativeClient>().SingleInstance();
        builder.RegisterType<WfpFirewallEngine>().As<IWfpFirewallEngine>().SingleInstance();
        builder.RegisterType<UserModeSplitTunnelBackend>().As<ISplitTunnelBackend>().SingleInstance();
    }
}
