using AegisWarp.Client.Logic.Contracts;

namespace AegisWarp.Client.Logic;

public sealed class ImmediateUiDispatcher : IUiDispatcher
{
    public void Enqueue(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
    }
}
