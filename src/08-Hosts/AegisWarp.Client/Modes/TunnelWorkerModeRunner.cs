using AegisWarp.Native;
using AegisWarp.OperatingSystems;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AegisWarp.Client.Modes;

/// <summary>
/// Reserved host for the <c>--tunnel-worker</c> mode.
/// </summary>
/// <remarks>
/// This mode is intentionally a scaffold: it starts an empty generic host and carries no traffic.
/// It does not create a Wintun adapter, read WireGuard key material, expose IPC, or register with
/// the SCM, and no installer or scheduled task registers it.
/// The production data plane (WireGuardNT/MASQUE/Stealth transports, kill switch, DNS) runs inside
/// <c>AegisWarp.exe --service</c>.
/// Follow-up: either implement the isolated worker (adapter ownership, key hand-off over the
/// authenticated pipe, supervisor restart policy) or remove the mode.
/// </remarks>
internal static class TunnelWorkerModeRunner
{
    public static async Task RunAsync(string[] args)
    {
        ConsoleAttachHelper.AttachParentConsoleIfInteractive();

        if (Array.Exists(args, arg => string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase) || string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase)))
        {
            PrintUsage();
            return;
        }

        Console.Error.WriteLine("AegisWarp --tunnel-worker: reserved worker scaffold only; it hosts no tunnel or WireGuard/Wintun data plane.");
        Console.Error.WriteLine("The production data plane runs inside AegisWarp.exe --service.");

        NativeBootstrap.Initialize(typeof(NativeBootstrap).Assembly);

        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWindowsService(options => options.ServiceName = "AegisWarp TunnelWorker");

        using IHost host = builder.Build();
        await host.RunAsync();
    }

    private static void PrintUsage()
    {
        Console.WriteLine("AegisWarp --tunnel-worker [--help]");
        Console.WriteLine("  Reserved worker-host scaffold: starts an empty generic host and carries no traffic.");
        Console.WriteLine("  It does not create a Wintun adapter, load WireGuard keys, expose IPC, or register a service.");
        Console.WriteLine("  Use 'AegisWarp.exe --service' for the real tunnel and data plane.");
    }
}
