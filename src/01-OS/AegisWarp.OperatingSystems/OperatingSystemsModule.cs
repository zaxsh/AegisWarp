using System.ServiceProcess;
using AegisWarp.OperatingSystems.Contracts;
using Autofac;

namespace AegisWarp.OperatingSystems;

public sealed class BfeHealthChecker : IBfeHealthChecker
{
    public Task<bool> IsBaseFilteringEngineRunningAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            using var sc = new ServiceController("BFE");
            return Task.FromResult(sc.Status == ServiceControllerStatus.Running);
        }
        catch (InvalidOperationException)
        {
            return Task.FromResult(false);
        }
    }
}

public sealed class OperatingSystemsModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<BfeHealthChecker>().As<IBfeHealthChecker>().SingleInstance();
        builder.RegisterType<PipeClientProcessIdentifier>().As<IPipeClientProcessIdentifier>().SingleInstance();
        builder.RegisterType<NativeNetworkUtilClient>().As<INetworkUtilNativeClient>().SingleInstance();
        builder.RegisterType<NetworkInterfaceManager>().As<INetworkInterfaceManager>().SingleInstance();
        builder.RegisterType<NrptRegistryManager>().As<INrptManager>().SingleInstance();
        builder.RegisterType<WlanWifiSecurityMonitor>().As<IWifiSecurityMonitor>().SingleInstance();
        builder.RegisterType<InstalledAppsDiscoverer>().As<IInstalledAppsDiscoverer>().SingleInstance();
        builder.RegisterType<WindowsServiceController>().As<IWindowsServiceController>().SingleInstance();
        builder.RegisterType<WindowsSystemProxyManager>().As<ISystemProxyManager>().SingleInstance();
        builder.RegisterType<WindowsStartupRegistrationManager>().As<IStartupRegistrationManager>().SingleInstance();
        builder.RegisterType<WindowsLocalFilterCaManager>().As<ILocalFilterCaManager>().SingleInstance();
    }
}
