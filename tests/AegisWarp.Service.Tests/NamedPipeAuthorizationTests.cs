using System.Diagnostics;
using System.Net;
using System.Net.Http;
using AegisWarp.ProcessCommunication.Client;
using AegisWarp.ProcessCommunication.Common;
using AegisWarp.ProcessCommunication.Contracts;
using AegisWarp.ProcessCommunication.Service;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using ProtoBuf.Grpc;
using Xunit;

namespace AegisWarp.Service.Tests;

public sealed class NamedPipeAuthorizationTests
{
    private static string GetCurrentProcessVersion() =>
        FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FileVersion ?? "0.1.0.0";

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
    public async Task UnauthorizedDirectory_Returns401WithDiagnosticHeadersAndRejectsGrpc()
    {
        string pipeName = PipeNameGenerator.Generate();
        var pipeStore = new InMemoryPipeNameStore(pipeName);
        var policy = new NamedPipeAuthorizationPolicy(
            ExpectedDirectory: @"C:\NonExistent\AegisWarp\v9.9.9",
            ExpectedVersion: GetCurrentProcessVersion(),
            AllowSameDirectoryExecutables: true,
            EnforceVersionParity: true,
            ServiceExecutablePath: Environment.ProcessPath,
            InstalledServicePath: @"C:\Program Files\AegisWarp\AegisWarp.Service.exe",
            InstalledServiceVersion: "9.9.9.0");

        await using WebApplication host = AegisServiceHostFactory.CreateHost([], new AegisServiceHostOptions
        {
            ExplicitPipeName = pipeName,
            PipeNameStore = pipeStore,
            AuthorizationPolicy = policy,
            RunAsWindowsService = false,
        });

        await host.StartAsync();

        try
        {
            // 1. Raw HTTP/2 request over Named Pipe verifies exact HTTP 401 and diagnostic headers.
            var factory = new NamedPipesConnectionFactory(pipeStore);
            using var sockets = new SocketsHttpHandler { ConnectCallback = factory.ConnectAsync };
            using var http = new HttpClient(sockets) { DefaultRequestVersion = HttpVersion.Version20, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact };

            using HttpResponseMessage response = await http.PostAsync("http://localhost/AegisWarp.ProcessCommunication.Contracts.IAegisControlService/RepeatState", new ByteArrayContent([]));
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.True(response.Headers.TryGetValues(HttpConfiguration.ClientProcessPath, out var clientPaths));
            Assert.Equal(Path.GetFullPath(Environment.ProcessPath!), clientPaths.Single(), StringComparer.OrdinalIgnoreCase);
            Assert.True(response.Headers.Contains(HttpConfiguration.ServiceProcessPath));
            Assert.True(response.Headers.Contains(HttpConfiguration.InstalledServicePath));
            Assert.True(response.Headers.Contains(HttpConfiguration.ClientProcessVersion));
            Assert.True(response.Headers.Contains(HttpConfiguration.ServiceProcessVersion));
            Assert.True(response.Headers.Contains(HttpConfiguration.InstalledServiceVersion));

            // 2. gRPC client observes RpcException(Unauthenticated) and raises UnauthorizedResponseReceived.
            await using var grpcClient = new AegisGrpcClient(pipeStore);
            PeerAuthorizationFailureInfo? capturedFailure = null;
            grpcClient.ResponseHandler.UnauthorizedResponseReceived += (_, info) => capturedFailure = info;

            RpcException ex = await Assert.ThrowsAsync<RpcException>(() => grpcClient.Control.RepeatStateAsync(new CallContext()));
            Assert.Equal(StatusCode.Unauthenticated, ex.StatusCode);
            Assert.NotNull(capturedFailure);
            Assert.Equal(Path.GetFullPath(Environment.ProcessPath!), capturedFailure!.ClientProcessPath, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task DisallowedExecutableFileNameInSameDirectory_Returns401Unauthorized()
    {
        string pipeName = PipeNameGenerator.Generate();
        var pipeStore = new InMemoryPipeNameStore(pipeName);
        var policy = new NamedPipeAuthorizationPolicy(
            ExpectedDirectory: Path.GetDirectoryName(Environment.ProcessPath!)!,
            ExpectedVersion: GetCurrentProcessVersion(),
            AllowSameDirectoryExecutables: true,
            EnforceVersionParity: true,
            AllowedExecutableFileNames: ["OnlyAllowedBinary.exe"]);

        await using WebApplication host = AegisServiceHostFactory.CreateHost([], new AegisServiceHostOptions
        {
            ExplicitPipeName = pipeName,
            PipeNameStore = pipeStore,
            AuthorizationPolicy = policy,
            RunAsWindowsService = false,
        });

        await host.StartAsync();

        try
        {
            await using var grpcClient = new AegisGrpcClient(pipeStore);
            RpcException ex = await Assert.ThrowsAsync<RpcException>(() => grpcClient.Control.RepeatStateAsync(new CallContext()));
            Assert.Equal(StatusCode.Unauthenticated, ex.StatusCode);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task VersionMismatch_TriggersClientVersionMismatchEvent()
    {
        string pipeName = PipeNameGenerator.Generate();
        var pipeStore = new InMemoryPipeNameStore(pipeName);
        var policy = new NamedPipeAuthorizationPolicy(
            ExpectedDirectory: Path.GetDirectoryName(Environment.ProcessPath!)!,
            ExpectedVersion: "99.0.0.0",
            AllowSameDirectoryExecutables: true,
            EnforceVersionParity: true);

        await using WebApplication host = AegisServiceHostFactory.CreateHost([], new AegisServiceHostOptions
        {
            ExplicitPipeName = pipeName,
            PipeNameStore = pipeStore,
            AuthorizationPolicy = policy,
            RunAsWindowsService = false,
        });

        await host.StartAsync();

        try
        {
            await using var grpcClient = new AegisGrpcClient(pipeStore);
            PeerAuthorizationFailureInfo? mismatch = null;
            grpcClient.ResponseHandler.ClientVersionMismatchDetected += (_, info) => mismatch = info;

            RpcException ex = await Assert.ThrowsAsync<RpcException>(() => grpcClient.Control.RepeatStateAsync(new CallContext()));
            Assert.Equal(StatusCode.Unauthenticated, ex.StatusCode);
            Assert.NotNull(mismatch);
            Assert.True(mismatch!.IsClientOutdated);
            Assert.Equal("99.0.0.0", mismatch.ServiceVersion);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task UnauthorizedCliBinary_ExitsWithCode4()
    {
        string pipeName = PipeNameGenerator.Generate();
        var pipeStore = new InMemoryPipeNameStore(pipeName);
        var policy = new NamedPipeAuthorizationPolicy(
            ExpectedDirectory: @"C:\NonExistent\AuthorizedFolder",
            ExpectedVersion: "0.1.0.0",
            AllowSameDirectoryExecutables: true,
            EnforceVersionParity: false);

        await using WebApplication host = AegisServiceHostFactory.CreateHost([], new AegisServiceHostOptions
        {
            ExplicitPipeName = pipeName,
            PipeNameStore = pipeStore,
            AuthorizationPolicy = policy,
            RunAsWindowsService = false,
        });

        await host.StartAsync();

        try
        {
            string cliPath = FindUnifiedExecutablePath();
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = cliPath,
                Arguments = $"--cli status --pipe {pipeName} --timeout 5",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;

            string stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            Assert.Equal(4, process.ExitCode);
            Assert.Contains("401 Unauthorized", stderr, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
