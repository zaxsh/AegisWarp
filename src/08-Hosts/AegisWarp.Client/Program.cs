using System.Runtime.CompilerServices;
using AegisWarp.Client.Modes;
using AegisWarp.Native;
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
