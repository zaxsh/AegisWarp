using AegisWarp.Client.Core;
using AegisWarp.Client.EventMessaging;
using AegisWarp.Client.Logic;
using AegisWarp.Client.Logic.Contracts;
using AegisWarp.Common.Installers;
using AegisWarp.Configurations;
using AegisWarp.EntityMapping;
using AegisWarp.Logging;
using AegisWarp.OperatingSystems;
using AegisWarp.ProcessCommunication.Client;
using AegisWarp.ProcessCommunication.EntityMapping;
using AegisWarp.Serialization.Json;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace AegisWarp.Client;

public sealed class AppModule(DispatcherQueue uiQueue) : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder
            .RegisterAssemblyModule<LoggingModule>()
            .RegisterAssemblyModule<SerializationModule>()
            .RegisterAssemblyModule<EntityMappingModule>()
            .RegisterAssemblyModule<OperatingSystemsModule>()
            .RegisterAssemblyModule<ConfigurationModule>()
            .RegisterAssemblyModule<ProcessCommunicationEntityMappingModule>()
            .RegisterAssemblyModule<ClientProcessCommunicationModule>()
            .RegisterAssemblyModule<EventMessagingModule>()
            .RegisterAssemblyModule<ClientLogicModule>()
            .RegisterAssemblyModule<ClientCoreModule>();

        builder.RegisterInstance(new DispatcherQueueUiDispatcher(uiQueue))
            .As<IUiDispatcher>()
            .SingleInstance();
        builder.RegisterType<SingleInstanceActivationListener>().AsSelf().SingleInstance();
        builder.RegisterType<MainWindow>().AsSelf().SingleInstance();
    }
}

public partial class App : Application
{
    private DispatcherQueue _uiQueue = null!;

    public IHost Host { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
    }

    public static T GetService<T>() where T : notnull
        => ((App)Current).Host.Services.GetRequiredService<T>();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _uiQueue = DispatcherQueue.GetForCurrentThread();

            Host = Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
                .UseServiceProviderFactory(new AutofacServiceProviderFactory())
                .ConfigureContainer<ContainerBuilder>(builder => builder.RegisterModule(new AppModule(_uiQueue)))
                .Build();

            await Host.StartAsync();

            ISettingsStore settingsStore = Host.Services.GetRequiredService<ISettingsStore>();
            await settingsStore.LoadAsync();

            MainWindow window = Host.Services.GetRequiredService<MainWindow>();
            SingleInstanceActivationListener activationListener = Host.Services.GetRequiredService<SingleInstanceActivationListener>();
            activationListener.Start(_uiQueue, window.RestoreAndActivate);

            window.Activate();

            _ = Host.Services.GetRequiredService<ClientSystemProxyCoordinator>();
            IServiceConnectionManager connectionManager = Host.Services.GetRequiredService<IServiceConnectionManager>();
            _ = connectionManager.EnsureConnectedAsync();

            IUnsecuredWifiGuard wifiGuard = Host.Services.GetRequiredService<IUnsecuredWifiGuard>();
            _ = wifiGuard.StartMonitoringAsync();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
        }
    }

    public async Task ShutdownApplicationAsync()
    {
        // The user-context proxy must be reverted before the process goes away, otherwise
        // HKCU keeps pointing browsers at a 127.0.0.1 proxy port that no longer listens.
        ClientSystemProxyCoordinator systemProxyCoordinator = Host.Services.GetRequiredService<ClientSystemProxyCoordinator>();
        await systemProxyCoordinator.DisposeAsync();

        IUnsecuredWifiGuard wifiGuard = Host.Services.GetRequiredService<IUnsecuredWifiGuard>();
        await wifiGuard.StopMonitoringAsync();

        SingleInstanceActivationListener activationListener = Host.Services.GetRequiredService<SingleInstanceActivationListener>();
        activationListener.Dispose();

        IServiceConnectionManager connectionManager = Host.Services.GetRequiredService<IServiceConnectionManager>();
        await connectionManager.DisposeAsync();

        await Host.StopAsync();
        Host.Dispose();
        Exit();
    }
}
