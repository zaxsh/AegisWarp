using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace AegisWarp.ProcessCommunication.Service;

public sealed class BroadcastStreamHub<T>
{
    private readonly object _sync = new();
    private readonly List<Channel<T>> _subscribers = [];
    private bool _hasLatest;
    private T? _latest;

    public void Publish(T item)
    {
        List<Channel<T>> snapshot;
        lock (_sync)
        {
            _latest = item;
            _hasLatest = true;
            snapshot = [.. _subscribers];
        }

        foreach (Channel<T> channel in snapshot)
        {
            channel.Writer.TryWrite(item);
        }
    }

    public async IAsyncEnumerable<T> SubscribeAsync(bool replayLatest, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var channel = Channel.CreateBounded<T>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

        T? initial = default;
        bool emitInitial = false;

        lock (_sync)
        {
            _subscribers.Add(channel);
            if (replayLatest && _hasLatest)
            {
                initial = _latest;
                emitInitial = true;
            }
        }

        try
        {
            if (emitInitial && initial is not null)
            {
                yield return initial;
            }

            await foreach (T item in channel.Reader.ReadAllAsync(ct))
            {
                yield return item;
            }
        }
        finally
        {
            lock (_sync)
            {
                _subscribers.Remove(channel);
            }

            channel.Writer.TryComplete();
        }
    }
}
