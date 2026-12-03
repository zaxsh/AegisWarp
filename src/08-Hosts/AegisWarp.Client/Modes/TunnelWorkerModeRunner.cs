using AegisWarp.Native;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AegisWarp.Client.Modes;

internal static class TunnelWorkerModeRunner
{
    public static async Task RunAsync(string[] args)
    {
        NativeBootstrap.Initialize(typeof(NativeBootstrap).Assembly);

        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWindowsService(options => options.ServiceName = "AegisWarp TunnelWorker");

        using IHost host = builder.Build();
        await host.RunAsync();
    }
}
