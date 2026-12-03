using AegisWarp.ProcessCommunication.Common;
using AegisWarp.ProcessCommunication.Contracts;
using Grpc.Net.Client;
using ProtoBuf.Grpc.Client;

namespace AegisWarp.ProcessCommunication.Client;

public sealed class AegisGrpcClient : IAsyncDisposable
{
    private readonly GrpcChannel _channel;

    public AegisGrpcClient(IPipeNameStore pipeNameStore, TimeSpan? connectTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(pipeNameStore);
        ResponseHandler = new VersionMismatchResponseHandler();
        var factory = new NamedPipesConnectionFactory(pipeNameStore, connectTimeout);
        _channel = factory.CreateChannel(ResponseHandler);
        Control = _channel.CreateGrpcService<IAegisControlService>();
        Streams = _channel.CreateGrpcService<IAegisStreamService>();
    }

    public VersionMismatchResponseHandler ResponseHandler { get; }
    public IAegisControlService Control { get; }
    public IAegisStreamService Streams { get; }

    public Task ShutdownChannelAsync() => _channel.ShutdownAsync();

    public async ValueTask DisposeAsync()
    {
        await _channel.ShutdownAsync();
        _channel.Dispose();
    }
}
