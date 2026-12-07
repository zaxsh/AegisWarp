using System.Diagnostics;
using Xunit;

namespace AegisWarp.Client.Tests;

/// <summary>
/// Process-level regression tests for the unified executable's CLI help handling.
/// `--cli --help` used to print usage but exit with code 2 ("Unknown flag '--help'").
/// </summary>
public sealed class CliHelpExitCodeTests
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

    private static (int ExitCode, string StdOut, string StdErr) RunUnified(params string[] arguments)
    {
        string exe = FindUnifiedExePath();
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = string.Join(" ", arguments),
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;

        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        Assert.True(proc.WaitForExit(10_000), $"Process did not exit for arguments: {string.Join(" ", arguments)}");
        return (proc.ExitCode, stdout, stderr);
    }

    [Fact]
    public void CliDoubleDashHelp_ExitsZeroAndPrintsUsage()
    {
        var (exitCode, stdout, _) = RunUnified("--cli", "--help");

        Assert.Equal(0, exitCode);
        Assert.Contains("status | connect | disconnect", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void CliShortHelp_ExitsZeroAndPrintsUsage()
    {
        var (exitCode, stdout, _) = RunUnified("--cli", "-h");

        Assert.Equal(0, exitCode);
        Assert.Contains("status | connect | disconnect", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void CliCommandWithHelpFlag_ExitsZeroAndPrintsUsage()
    {
        var (exitCode, stdout, _) = RunUnified("--cli", "status", "--help");

        Assert.Equal(0, exitCode);
        Assert.Contains("status | connect | disconnect", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void CliWithoutCommand_ExitsWithCode2()
    {
        var (exitCode, _, stderr) = RunUnified("--cli");

        Assert.Equal(2, exitCode);
        Assert.Contains("No command specified", stderr, StringComparison.Ordinal);
    }
}
