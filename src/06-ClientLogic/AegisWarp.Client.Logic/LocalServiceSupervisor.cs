using System.Diagnostics;
using AegisWarp.Logging.Contracts;
using AegisWarp.ProcessCommunication.Common;
using Microsoft.Win32;

namespace AegisWarp.Client.Logic;

public sealed class LocalServiceSupervisor(IAegisLogger logger) : IAsyncDisposable
{
    private readonly RegistryPipeNameStore _hkcuStore = new(RegistryHive.CurrentUser);
    private Process? _serviceProcess;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<bool> EnsureUserModeServiceRunningAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_serviceProcess is { HasExited: false } && !string.IsNullOrWhiteSpace(_hkcuStore.ReadPipeName()))
            {
                return true;
            }

            string? serviceExe = FindServiceExecutable();
            if (serviceExe is null)
            {
                logger.Warn("Supervisor", "AegisWarp.exe not found alongside client; standalone auto-launch skipped.");
                return false;
            }

            // Clear any stale HKCU pipe value before spawning fresh supervised service
            try
            {
                _hkcuStore.DeletePipeName();
            }
            catch (Exception)
            {
            }

            string serviceDir = Path.GetDirectoryName(serviceExe)!;
            int currentPid = Environment.ProcessId;
            var psi = new ProcessStartInfo
            {
                FileName = serviceExe,
                Arguments = $"--service --user-mode --parent-pid {currentPid}",
                WorkingDirectory = serviceDir,
                CreateNoWindow = true,
                UseShellExecute = false,
            };

            if (!File.Exists(Path.Combine(serviceDir, "hostfxr.dll")))
            {
                string userDotNet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet");
                if (Directory.Exists(Path.Combine(userDotNet, "shared", "Microsoft.AspNetCore.App")))
                {
                    psi.Environment["DOTNET_ROOT"] = userDotNet;
                    psi.Environment["DOTNET_MULTILEVEL_LOOKUP"] = "0";
                }
            }

            _serviceProcess = Process.Start(psi);
            if (_serviceProcess is null)
            {
                return false;
            }

            logger.Info("Supervisor", $"Started supervised user-mode service (PID={_serviceProcess.Id}) from '{serviceExe}'.");

            for (int i = 0; i < 40; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (_serviceProcess.HasExited)
                {
                    logger.Warn("Supervisor", $"Supervised service exited early with code {_serviceProcess.ExitCode}.");
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(_hkcuStore.ReadPipeName()))
                {
                    return true;
                }

                await Task.Delay(125, ct);
            }

            return !string.IsNullOrWhiteSpace(_hkcuStore.ReadPipeName());
        }
        finally
        {
            _gate.Release();
        }
    }

    public static string? FindServiceExecutable()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) &&
            File.Exists(processPath) &&
            string.Equals(Path.GetFileName(processPath), "AegisWarp.exe", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        string sibling = Path.Combine(AppContext.BaseDirectory, "AegisWarp.exe");
        if (File.Exists(sibling))
        {
            return sibling;
        }

        // Dev fallback: walk up to AegisWarp.sln and check App\AegisWarp.exe
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AegisWarp.sln")))
        {
            dir = dir.Parent;
        }

        if (dir is not null)
        {
            string appPath = Path.Combine(dir.FullName, "App", "AegisWarp.exe");
            if (File.Exists(appPath))
            {
                return appPath;
            }
        }

        return null;
    }

    public async ValueTask DisposeAsync()
    {
        Process? proc = _serviceProcess;
        _serviceProcess = null;
        if (proc is not null)
        {
            try
            {
                if (!proc.HasExited)
                {
                    if (!proc.WaitForExit(1500))
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                proc.Dispose();
            }
        }
        _gate.Dispose();
        await Task.CompletedTask;
    }
}
