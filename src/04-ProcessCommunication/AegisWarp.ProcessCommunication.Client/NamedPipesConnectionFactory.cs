using System.IO.Pipes;
using System.Net.Http;
using System.Security.Principal;
using AegisWarp.ProcessCommunication.Common;
using Grpc.Net.Client;

namespace AegisWarp.ProcessCommunication.Client;

public sealed record NamedPipeClientOptions(
    string RegistryPath,
    string RegistryValueName,
    TimeSpan ConnectTimeout);

public sealed class NamedPipesConnectionFactory(IPipeNameStore pipeNameStore, TimeSpan? connectTimeout = null)
{
    private readonly TimeSpan _connectTimeout = connectTimeout ?? TimeSpan.FromSeconds(10);

    public string GetPipeName()
    {
        string? pipeName = pipeNameStore.ReadPipeName();
        return string.IsNullOrWhiteSpace(pipeName)
            ? throw new InvalidOperationException("Service IPC PipeName was not found in the configured pipe store.")
            : pipeName;
    }

    public async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext _, CancellationToken ct)
    {
        string pipeName = GetPipeName();
        var pipe = new NamedPipeClientStream(
            serverName: ".",
            pipeName: pipeName,
            direction: PipeDirection.InOut,
            options: PipeOptions.Asynchronous,
            impersonationLevel: TokenImpersonationLevel.Identification);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_connectTimeout);

        try
        {
            await pipe.ConnectAsync(timeoutCts.Token);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }

    public GrpcChannel CreateChannel(DelegatingHandler responseHandler)
    {
        ArgumentNullException.ThrowIfNull(responseHandler);

        var socketsHandler = new SocketsHttpHandler
        {
            ConnectCallback = ConnectAsync,
        };

        responseHandler.InnerHandler = socketsHandler;

        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions
        {
            HttpHandler = responseHandler,
        });
    }
}
