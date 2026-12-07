using System.Runtime.CompilerServices;
using AegisWarp.Client.Modes;
using AegisWarp.Native;
using AegisWarp.OperatingSystems;
using AegisWarp.Service;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.DynamicDependency;
using WinRT;

namespace AegisWarp.Client;

public static class Program
{
    private const string ActivationEventName = @"Local\AegisWarp_ActivateWindow";
    private static Mutex? _singleInstanceMutex;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            string modeFlag = args[0];
            string[] modeArgs = args[1..];

            if (string.Equals(modeFlag, "--help", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(modeFlag, "-h", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(modeFlag, "/?", StringComparison.OrdinalIgnoreCase))
            {
                PrintUsage();
                return 0;
            }

            if (string.Equals(modeFlag, "--service", StringComparison.OrdinalIgnoreCase))
            {
                ServiceEntryPoint.RunAsync(modeArgs).GetAwaiter().GetResult();
                return 0;
            }

            if (string.Equals(modeFlag, "--cli", StringComparison.OrdinalIgnoreCase))
            {
                return CliModeRunner.RunAsync(modeArgs).GetAwaiter().GetResult();
            }

            if (string.Equals(modeFlag, "--watchdog", StringComparison.OrdinalIgnoreCase))
            {
                return NrptWatchdogModeRunner.Run(modeArgs);
            }

            if (string.Equals(modeFlag, "--restore-internet", StringComparison.OrdinalIgnoreCase))
            {
                return RestoreInternetModeRunner.Run(modeArgs);
            }

            if (string.Equals(modeFlag, "--tunnel-worker", StringComparison.OrdinalIgnoreCase))
            {
                TunnelWorkerModeRunner.RunAsync(modeArgs).GetAwaiter().GetResult();
                return 0;
            }
        }

        return RunGui();
    }

    private static void PrintUsage()
    {
        ConsoleAttachHelper.AttachParentConsoleIfInteractive();
        Console.WriteLine("AegisWarp.exe [mode]");
        Console.WriteLine("  (no arguments)          WinUI 3 desktop client + tray");
        Console.WriteLine("  --service               LocalSystem SCM service mode (named-pipe gRPC, WFP, DNS, tunnel)");
        Console.WriteLine("  --cli <command>         Headless control/diagnostics harness (--cli --help for commands)");
        Console.WriteLine("  --watchdog [--pid <pid>] [--force]  Crash recovery for the NRPT DNS lock");
        Console.WriteLine("  --restore-internet      Purge AegisWarp WFP filters, NRPT rules, routes and the user proxy");
        Console.WriteLine("  --tunnel-worker         Reserved empty worker host (scaffold only; no data plane)");
        Console.WriteLine("  --help                  This message");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunGui()
    {
        NativeBootstrap.Initialize(typeof(NativeBootstrap).Assembly);

        var minVersion = new PackageVersion(Microsoft.WindowsAppSDK.Runtime.Version.UInt64);
        if (!Bootstrap.TryInitialize(
            Microsoft.WindowsAppSDK.Release.MajorMinor,
            Microsoft.WindowsAppSDK.Release.VersionTag,
            minVersion,
            Bootstrap.InitializeOptions.OnNoMatch_ShowUI,
            out int hr))
        {
            return hr;
        }

        ComWrappersSupport.InitializeComWrappers();

        _singleInstanceMutex = new Mutex(initiallyOwned: true, @"Local\AegisWarp_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            nint activationEvent = Kernel32Native.CreateEvent(nint.Zero, manualReset: false, initialState: false, ActivationEventName);
            if (activationEvent != nint.Zero)
            {
                Kernel32Native.SetEvent(activationEvent);
                Kernel32Native.CloseHandle(activationEvent);
            }

            return 0;
        }

        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            var app = new App();
            GC.KeepAlive(app);
        });

        GC.KeepAlive(_singleInstanceMutex);
        return 0;
    }
}
