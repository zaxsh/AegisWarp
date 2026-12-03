namespace AegisWarp.ProcessCommunication.Service;

public interface IControllerRetryManager
{
    bool TryClaim(Guid retryId);
}

public sealed class ControllerRetryManager : IControllerRetryManager
{
    private readonly int _capacity;
    private readonly Queue<Guid> _order = new();
    private readonly HashSet<Guid> _seen = [];
    private readonly object _sync = new();

    public ControllerRetryManager(int capacity = 256)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
    }

    public bool TryClaim(Guid retryId)
    {
        if (retryId == Guid.Empty)
        {
            return true;
        }

        lock (_sync)
        {
            if (!_seen.Add(retryId))
            {
                return false;
            }

            _order.Enqueue(retryId);
            while (_order.Count > _capacity)
            {
                Guid oldest = _order.Dequeue();
                _seen.Remove(oldest);
            }

            return true;
        }
    }
}
