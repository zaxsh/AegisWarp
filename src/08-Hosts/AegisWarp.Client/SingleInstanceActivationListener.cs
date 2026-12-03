using Microsoft.UI.Dispatching;

namespace AegisWarp.Client;

public sealed class SingleInstanceActivationListener : IDisposable
{
    private const string ActivationEventName = @"Local\AegisWarp_ActivateWindow";
    private EventWaitHandle? _waitHandle;
    private RegisteredWaitHandle? _registeredWait;

    public void Start(DispatcherQueue dispatcherQueue, Action activateWindowAction)
    {
        ArgumentNullException.ThrowIfNull(dispatcherQueue);
        ArgumentNullException.ThrowIfNull(activateWindowAction);

        _waitHandle = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ActivationEventName);
        _registeredWait = ThreadPool.RegisterWaitForSingleObject(
            _waitHandle,
            (_, _) => dispatcherQueue.TryEnqueue(() => activateWindowAction()),
            state: null,
            millisecondsTimeOutInterval: -1,
            executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _registeredWait?.Unregister(null);
        _registeredWait = null;
        _waitHandle?.Dispose();
        _waitHandle = null;
    }
}
