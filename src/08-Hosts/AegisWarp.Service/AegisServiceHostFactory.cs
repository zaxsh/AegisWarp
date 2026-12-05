using System.Diagnostics;
using System.IO.Pipes;
using AegisWarp.Common.Installers;
using AegisWarp.Configurations;
using AegisWarp.Crypto;
using AegisWarp.Dns;
using AegisWarp.Engines.DpiBypass;
using AegisWarp.Engines.SmartRouter;
using AegisWarp.Engines.Tunnel;
using AegisWarp.EntityMapping;
using AegisWarp.Logging;
using AegisWarp.NetworkFilter;
using AegisWarp.OperatingSystems;
using AegisWarp.OperatingSystems.Contracts;
using AegisWarp.ProcessCommunication.Common;
using AegisWarp.ProcessCommunication.EntityMapping;
using AegisWarp.ProcessCommunication.Service;
using AegisWarp.Serialization.Json;
using AegisWarp.Service.Control;
using AegisWarp.Service.StateMachine;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using ProtoBuf.Grpc.Server;

namespace AegisWarp.Service;

public sealed class ServiceModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder
            .RegisterAssemblyModule<LoggingModule>()
            .RegisterAssemblyModule<SerializationModule>()
            .RegisterAssemblyModule<EntityMappingModule>()
            .RegisterAssemblyModule<OperatingSystemsModule>()
            .RegisterAssemblyModule<NetworkFilterModule>()
            .RegisterAssemblyModule<CryptoModule>()
            .RegisterAssemblyModule<DnsModule>()
            .RegisterAssemblyModule<ConfigurationModule>()
            .RegisterAssemblyModule<ProcessCommunicationEntityMappingModule>()
            .RegisterAssemblyModule<ServiceProcessCommunicationModule>()
            .RegisterAssemblyModule<DpiBypassModule>()
            .RegisterAssemblyModule<TunnelEngineModule>()
            .RegisterAssemblyModule<SmartRouterModule>();

        builder.RegisterType<HybridEngineDriver>().As<IProtectionEngineDriver>().SingleInstance();
        builder.RegisterType<ProtectionStateSideEffects>().As<IProtectionStateSideEffects>().SingleInstance();
        builder.RegisterType<ProtectionStateMachine>().As<IProtectionStateMachine>().SingleInstance();
        builder.RegisterType<ServiceControlHandler>().As<IAegisControlHandler>().SingleInstance();
        builder.RegisterType<FullTunnelNetworkGuard>().As<IHostedService>().SingleInstance();
    }
}

public sealed class AegisServiceHostOptions
{
    public string? ExplicitPipeName { get; init; }
    public IPipeNameStore? PipeNameStore { get; init; }
    public PipeSecurity? PipeSecurity { get; init; }
    public NamedPipeAuthorizationPolicy? AuthorizationPolicy { get; init; }
    public IProtectionEngineDriver? EngineDriver { get; init; }
    public IProtectionStateSideEffects? SideEffects { get; init; }
    public bool RunAsWindowsService { get; init; } = true;
}

public static class AegisServiceHostFactory
{
    public static WebApplication CreateHost(string[] args, AegisServiceHostOptions? options = null)
    {
        options ??= new AegisServiceHostOptions();

        string pipeName = string.IsNullOrWhiteSpace(options.ExplicitPipeName)
            ? PipeNameGenerator.Generate()
            : options.ExplicitPipeName;

        IPipeNameStore pipeNameStore = options.PipeNameStore ?? new RegistryPipeNameStore(RegistryHive.LocalMachine);
        NamedPipeAuthorizationPolicy authPolicy = options.AuthorizationPolicy ?? CreateDefaultAuthorizationPolicy();

        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders();

        if (options.RunAsWindowsService)
        {
            builder.Services.AddWindowsService(svc => svc.ServiceName = "AegisWarp Service");
        }

        builder.Services.AddCodeFirstGrpc();
        builder.WebHost.ConfigureAegisNamedPipeKestrel(pipeName, options.PipeSecurity);

        builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
        builder.Host.ConfigureContainer<ContainerBuilder>(container =>
        {
            container.RegisterModule<ServiceModule>();
            container.RegisterInstance(authPolicy).AsSelf().SingleInstance();
            container.RegisterInstance(pipeNameStore).As<IPipeNameStore>().SingleInstance();

            if (options.EngineDriver is not null)
            {
                container.RegisterInstance(options.EngineDriver).As<IProtectionEngineDriver>().SingleInstance();
            }

            if (options.SideEffects is not null)
            {
                container.RegisterInstance(options.SideEffects).As<IProtectionStateSideEffects>().SingleInstance();
            }
        });

        WebApplication app = builder.Build();
        app.MapAegisGrpcEndpoints();

        // Ensure the FSM singleton is constructed immediately so initial state is available.
        _ = app.Services.GetRequiredService<IProtectionStateMachine>();

        IHostApplicationLifetime lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
        lifetime.ApplicationStarted.Register(() => pipeNameStore.PublishPipeName(pipeName));
        lifetime.ApplicationStopping.Register(() =>
        {
            try
            {
                pipeNameStore.DeletePipeName();
            }
            catch
            {
                // Ignore cleanup errors on shutdown.
            }
        });

        return app;
    }

    public static NamedPipeAuthorizationPolicy CreateDefaultAuthorizationPolicy()
    {
        string exePath = Environment.ProcessPath ?? AppContext.BaseDirectory;
        string expectedDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
        string expectedVersion = File.Exists(exePath)
            ? FileVersionInfo.GetVersionInfo(exePath).FileVersion ?? "0.1.0.0"
            : "0.1.0.0";

        string[]? exactAllowed = File.Exists(exePath) ? [Path.GetFullPath(exePath)] : null;

        return new NamedPipeAuthorizationPolicy(
            ExpectedDirectory: expectedDir,
            ExpectedVersion: expectedVersion,
            AllowSameDirectoryExecutables: true,
            EnforceVersionParity: true,
            AllowedExecutableFileNames: ["AegisWarp.exe"],
            AllowedExactExecutablePaths: exactAllowed,
            ServiceExecutablePath: exePath,
            InstalledServicePath: exePath,
            InstalledServiceVersion: expectedVersion);
    }
}
