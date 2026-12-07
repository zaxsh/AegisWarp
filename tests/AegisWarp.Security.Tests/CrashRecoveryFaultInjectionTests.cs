using System.Diagnostics;
using AegisWarp.Logging;
using AegisWarp.OperatingSystems;
using Microsoft.Win32;
using Xunit;

namespace AegisWarp.Security.Tests;

public sealed class CrashRecoveryFaultInjectionTests
{
    private static string FindUnifiedExePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AegisWarp.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        string path = Path.Combine(dir!.FullName, "App", "AegisWarp.exe");
        Assert.True(File.Exists(path), $"Expected unified binary at '{path}'.");
        return path;
    }

    [Fact]
    public async Task NrptWatchdog_DeletesNrptRules_WhenWatchedProcessIsTerminatedWithTaskkillF()
    {
        string subKey = $@"Software\AegisWarpTest_{Guid.NewGuid():N}";
        var logger = new InMemoryRingLogger(100);
        var nrpt = new NrptRegistryManager(RegistryHive.CurrentUser, subKey, logger);

        try
        {
            await nrpt.ApplyDnsLockAsync(["127.0.0.1"]);

            using (RegistryKey? verifyCreated = Registry.CurrentUser.OpenSubKey($@"{subKey}\AegisWarp_CatchAll"))
            {
                Assert.NotNull(verifyCreated);
                Assert.Equal("AegisWarp", verifyCreated!.GetValue("DisplayName") as string);
            }

            // Spawn dummy long-running target process
            using var dummy = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 30 127.0.0.1 >nul",
                CreateNoWindow = true,
                UseShellExecute = false,
            })!;

            string watchdogExe = FindUnifiedExePath();
            using var watchdog = Process.Start(new ProcessStartInfo
            {
                FileName = watchdogExe,
                Arguments = $"--watchdog --pid {dummy.Id} --hive HKCU --subkey \"{subKey}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
            })!;

            // Give watchdog a brief moment to attach to WaitForExit
            await Task.Delay(250);

            // Hard-kill simulated service crash with taskkill /F
            using (Process killer = Process.Start(new ProcessStartInfo
            {
                FileName = "taskkill.exe",
                Arguments = $"/F /PID {dummy.Id}",
                CreateNoWindow = true,
                UseShellExecute = false,
            })!)
            {
                killer.WaitForExit(5000);
            }

            Assert.True(watchdog.WaitForExit(10_000), "NrptWatchdog did not exit after target termination.");
            Assert.Equal(0, watchdog.ExitCode);

            using RegistryKey? verifyRemoved = Registry.CurrentUser.OpenSubKey($@"{subKey}\AegisWarp_CatchAll");
            Assert.Null(verifyRemoved);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void NrptWatchdog_WhenRunWithoutArguments_ExitsWithCode1()
    {
        string exe = FindUnifiedExePath();
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = "--watchdog",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
        })!;

        string stderr = proc.StandardError.ReadToEnd();
        Assert.True(proc.WaitForExit(10_000), "watchdog without arguments did not exit.");
        Assert.Equal(1, proc.ExitCode);
        Assert.DoesNotContain("Unhandled exception", stderr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NrptWatchdog_ForceWithoutElevation_ExitsCleanlyInsteadOfCrashing()
    {
        // Regression (#025): running `--watchdog --force` without elevation used to throw an
        // unhandled SecurityException from the writable HKLM OpenSubKey call. The runner now
        // reports access denied with a stable exit code (5) or a generic registry failure (3),
        // and never crashes. On an elevated test runner the HKLM key is writable and the
        // command legitimately succeeds with 0; both outcomes are acceptable, a crash is not.
        string exe = FindUnifiedExePath();
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = "--watchdog --force",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
        })!;

        string stderr = proc.StandardError.ReadToEnd();
        Assert.True(proc.WaitForExit(10_000), "watchdog --force did not exit.");
        Assert.Contains(proc.ExitCode, new[] { 0, 3, 5 });
        Assert.DoesNotContain("Unhandled exception", stderr, StringComparison.OrdinalIgnoreCase);
        if (proc.ExitCode == 5)
        {
            Assert.Contains("Access denied", stderr, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task RestoreInternetExecutable_CleansStaleNrptAndRouteJournal()
    {
        string subKey = $@"Software\AegisWarpTest_{Guid.NewGuid():N}";
        string tempRoutes = Path.Combine(Path.GetTempPath(), $"aegis_routes_{Guid.NewGuid():N}.json");
        var logger = new InMemoryRingLogger(100);
        var nrpt = new NrptRegistryManager(RegistryHive.CurrentUser, subKey, logger);

        try
        {
            await nrpt.ApplyDnsLockAsync(["1.1.1.1"]);
            await File.WriteAllTextAsync(tempRoutes, "{\"routes\":[\"162.159.193.1/32\"]}");

            string restoreExe = FindUnifiedExePath();
            using var restoreProc = Process.Start(new ProcessStartInfo
            {
                FileName = restoreExe,
                Arguments = $"--restore-internet --skip-wfp --nrpt-hive HKCU --nrpt-subkey \"{subKey}\" --routes-file \"{tempRoutes}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;

            string stdout = await restoreProc.StandardOutput.ReadToEndAsync();
            Assert.True(restoreProc.WaitForExit(10_000));
            Assert.Equal(0, restoreProc.ExitCode);
            Assert.Contains("Removed 1 AegisWarp DNS policy rule", stdout);

            using RegistryKey? verifyRemoved = Registry.CurrentUser.OpenSubKey($@"{subKey}\AegisWarp_CatchAll");
            Assert.Null(verifyRemoved);
            Assert.False(File.Exists(tempRoutes));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
            if (File.Exists(tempRoutes))
            {
                File.Delete(tempRoutes);
            }
        }
    }
}
