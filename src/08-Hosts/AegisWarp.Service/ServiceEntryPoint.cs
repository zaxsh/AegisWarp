using System.Diagnostics;
using AegisWarp.Native;
using AegisWarp.ProcessCommunication.Common;
using AegisWarp.ProcessCommunication.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Win32;

namespace AegisWarp.Service;

public static class ServiceEntryPoint
{
    public static async Task RunAsync(string[] args)
    {
        NativeBootstrap.Initialize(typeof(NativeBootstrap).Assembly);

        string? explicitPipe = null;
        bool devMode = false;
        bool userMode = false;
        int? parentPid = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--pipe" && i + 1 < args.Length)
            {
                explicitPipe = args[++i];
            }
            else if (args[i] == "--dev")
            {
                devMode = true;
            }
            else if (args[i] == "--user-mode")
            {
                userMode = true;
            }
            else if (args[i] == "--parent-pid" && i + 1 < args.Length && int.TryParse(args[++i], out int parsedPid) && parsedPid > 0)
            {
                parentPid = parsedPid;
            }
        }

        NamedPipeAuthorizationPolicy defaultPolicy = AegisServiceHostFactory.CreateDefaultAuthorizationPolicy();
        NamedPipeAuthorizationPolicy policy = devMode
            ? defaultPolicy with { AllowedExecutableFileNames = null, EnforceVersionParity = false }
            : defaultPolicy;

        IPipeNameStore? pipeNameStore = !string.IsNullOrWhiteSpace(explicitPipe) || devMode
            ? new InMemoryPipeNameStore(explicitPipe)
            : userMode
                ? new RegistryPipeNameStore(RegistryHive.CurrentUser)
                : null;

        var options = new AegisServiceHostOptions
        {
            ExplicitPipeName = explicitPipe,
            PipeNameStore = pipeNameStore,
            AuthorizationPolicy = policy,
            RunAsWindowsService = !devMode && !userMode && string.IsNullOrWhiteSpace(explicitPipe),
        };

        await using WebApplication app = AegisServiceHostFactory.CreateHost(args, options);

        if (parentPid.HasValue)
        {
            IHostApplicationLifetime lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
            _ = Task.Run(() =>
            {
                try
                {
                    using var parent = Process.GetProcessById(parentPid.Value);
                    parent.WaitForExit();
                }
                catch (ArgumentException)
                {
                }
                lifetime.StopApplication();
            });
        }

        await app.RunAsync();
    }
}
