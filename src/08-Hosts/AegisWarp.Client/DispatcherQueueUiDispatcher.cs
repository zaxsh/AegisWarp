using AegisWarp.Client.Logic.Contracts;
using Microsoft.UI.Dispatching;

namespace AegisWarp.Client;

public sealed class DispatcherQueueUiDispatcher(DispatcherQueue queue) : IUiDispatcher
{
    public void Enqueue(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (queue.HasThreadAccess)
        {
            action();
            return;
        }

        if (!queue.TryEnqueue(() => action()))
        {
            action();
        }
    }
}
