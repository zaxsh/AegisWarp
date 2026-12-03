using System.Diagnostics;
using AegisWarp.ProcessCommunication.Client;
using AegisWarp.ProcessCommunication.Common;
using AegisWarp.ProcessCommunication.Contracts;
using AegisWarp.ProcessCommunication.Service;
using AegisWarp.Service.StateMachine;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace AegisWarp.Service.Tests;

public sealed class NamedPipeGrpcIntegrationTests
{
    private static string FindUnifiedExecutablePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AegisWarp.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        string appPath = Path.Combine(dir!.FullName, "App", "AegisWarp.exe");
        Assert.True(File.Exists(appPath), $"Expected unified executable at '{appPath}'.");
        return appPath;
    }

    [Fact]
    public async Task AuthorizedClient_StreamsLiveFsmTransitionsAndHandlesIdempotentRetries()
    {
        string pipeName = PipeNameGenerator.Generate();
        var pipeStore = new InMemoryPipeNameStore(pipeName);
        string currentExe = Path.GetFullPath(Environment.ProcessPath!);
        string currentVersion = FileVersionInfo.GetVersionInfo(currentExe).FileVersion ?? "0.1.0.0";

        var policy = new NamedPipeAuthorizationPolicy(
            ExpectedDirectory: Path.GetDirectoryName(currentExe)!,
            ExpectedVersion: currentVersion,
            AllowSameDirectoryExecutables: true,
            EnforceVersionParity: true,
            AllowedExactExecutablePaths: [currentExe]);

        await using WebApplication host = AegisServiceHostFactory.CreateHost([], new AegisServiceHostOptions
        {
            ExplicitPipeName = pipeName,
            PipeNameStore = pipeStore,
            AuthorizationPolicy = policy,
            EngineDriver = new Phase1SimulatedEngineDriver { StepDelay = TimeSpan.FromMilliseconds(10) },
            RunAsWindowsService = false,
        });

        await host.StartAsync();

        try
        {
            await using var client = new AegisGrpcClient(pipeStore);
            using var streamCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            var observedStates = new List<TunnelStatusIpc>();
            var initialReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var connectedReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var disconnectedAfterConnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool sawConnected = false;

            Task stateStreamTask = Task.Run(async () =>
            {
                try
                {
                    await foreach (ProtectionStateIpcEntity state in client.Streams.StreamProtectionStateAsync(new CallOptions(cancellationToken: streamCts.Token)))
                    {
                        observedStates.Add(state.Status);
                        if (state.Status == TunnelStatusIpc.Disconnected && !sawConnected)
                        {
                            initialReceived.TrySetResult();
                        }

                        if (state.Status == TunnelStatusIpc.Connected)
                        {
                            sawConnected = true;
                            connectedReceived.TrySetResult();
                        }

                        if (sawConnected && state.Status == TunnelStatusIpc.Disconnected)
                        {
                            disconnectedAfterConnect.TrySetResult();
                            break;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
            }, CancellationToken.None);

            await initialReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var observedDomainEvents = new List<DomainRouteEventIpcEntity>();
            var domainEventReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task domainStreamTask = Task.Run(async () =>
            {
                try
                {
                    await foreach (DomainRouteEventIpcEntity ev in client.Streams.StreamDomainRouteEventsAsync(new CallOptions(cancellationToken: streamCts.Token)))
                    {
                        observedDomainEvents.Add(ev);
                        domainEventReceived.TrySetResult();
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                }
            }, CancellationToken.None);

            await Task.Delay(50);

            Guid retryId = Guid.NewGuid();
            var connectReq = new ConnectRequestIpcEntity
            {
                RetryId = retryId,
                Settings = new MainSettingsIpcEntity
                {
                    Mode = OperatingModeIpc.SmartHybrid,
                    PreferredProtocol = TransportProtocolIpc.Auto,
                },
            };

            await client.Control.ConnectAsync(connectReq);
            await connectedReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Duplicate RetryId must be ignored idempotently without re-triggering Probing/Connecting.
            await client.Control.ConnectAsync(connectReq);

            await client.Control.SetDomainOverrideAsync(new DomainOverrideRequestIpcEntity
            {
                Domain = "bank.example.com",
                Override = DomainRouteOverrideIpc.Direct,
            });
            await domainEventReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));

            NetworkTrafficIpcEntity traffic = await client.Control.GetNetworkTrafficAsync();
            Assert.True(traffic.BytesDownloaded > 0);

            await client.Control.DisconnectAsync(new DisconnectRequestIpcEntity { RetryId = Guid.NewGuid() });
            await disconnectedAfterConnect.Task.WaitAsync(TimeSpan.FromSeconds(5));

            streamCts.Cancel();
            await Task.WhenAll(stateStreamTask, domainStreamTask);

            Assert.Equal(
                [
                    TunnelStatusIpc.Disconnected,
                    TunnelStatusIpc.Probing,
                    TunnelStatusIpc.Connecting,
                    TunnelStatusIpc.Connected,
                    TunnelStatusIpc.Disconnecting,
                    TunnelStatusIpc.Disconnected,
                ],
                observedStates);

            Assert.Single(observedDomainEvents);
            Assert.Equal("bank.example.com", observedDomainEvents[0].Domain);
            Assert.Equal(RoutingEngineIpc.Direct, observedDomainEvents[0].Engine);
            Assert.True(observedDomainEvents[0].IsUserOverride);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task AuthorizedCliProcess_DrivesConnectTrafficAndDisconnectEndToEnd()
    {
        string cliPath = FindUnifiedExecutablePath();
        string pipeName = PipeNameGenerator.Generate();
        var pipeStore = new InMemoryPipeNameStore(pipeName);

        var policy = new NamedPipeAuthorizationPolicy(
            ExpectedDirectory: Path.GetDirectoryName(cliPath)!,
            ExpectedVersion: FileVersionInfo.GetVersionInfo(cliPath).FileVersion ?? "0.1.0.0",
            AllowSameDirectoryExecutables: true,
            EnforceVersionParity: true,
            AllowedExecutableFileNames: ["AegisWarp.exe"]);

        await using WebApplication host = AegisServiceHostFactory.CreateHost([], new AegisServiceHostOptions
        {
            ExplicitPipeName = pipeName,
            PipeNameStore = pipeStore,
            AuthorizationPolicy = policy,
            EngineDriver = new Phase1SimulatedEngineDriver { StepDelay = TimeSpan.FromMilliseconds(10) },
            RunAsWindowsService = false,
        });

        await host.StartAsync();

        try
        {
            (int code1, string out1) = await RunCliAsync(cliPath, $"--cli connect --pipe {pipeName} --mode SmartHybrid");
            Assert.Equal(0, code1);
            Assert.Contains("State=Connected", out1, StringComparison.Ordinal);

            (int code2, string out2) = await RunCliAsync(cliPath, $"--cli traffic --pipe {pipeName}");
            Assert.Equal(0, code2);
            Assert.Contains("Traffic: Rx=", out2, StringComparison.Ordinal);

            (int code3, string out3) = await RunCliAsync(cliPath, $"--cli disconnect --pipe {pipeName}");
            Assert.Equal(0, code3);
            Assert.Contains("Disconnected.", out3, StringComparison.Ordinal);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    private static async Task<(int ExitCode, string Output)> RunCliAsync(string cliPath, string args)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = cliPath,
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;

        string stdout = await process.StandardOutput.ReadToEndAsync();
        string stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, stdout + stderr);
    }
}
