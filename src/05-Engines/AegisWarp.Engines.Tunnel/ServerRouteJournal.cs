using AegisWarp.Serialization.Contracts;

namespace AegisWarp.Engines.Tunnel;

public sealed record PersistedServerRoute(string DestinationIp, string InterfaceId, DateTime AddedAtUtc);

public sealed class ServerRouteJournal(IJsonSerializer jsonSerializer, string? journalPath = null)
{
    private readonly string _journalPath = journalPath
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "AegisWarp",
            "ServerRoutes.json");

    private readonly object _sync = new();

    public void RecordRoute(PersistedServerRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);
        lock (_sync)
        {
            List<PersistedServerRoute> routes = ReadAllInternal();
            routes.RemoveAll(r => string.Equals(r.DestinationIp, route.DestinationIp, StringComparison.OrdinalIgnoreCase));
            routes.Add(route);
            SaveInternal(routes);
        }
    }

    public IReadOnlyList<PersistedServerRoute> ReadAll()
    {
        lock (_sync)
        {
            return ReadAllInternal();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            if (File.Exists(_journalPath))
            {
                File.Delete(_journalPath);
            }
        }
    }

    private List<PersistedServerRoute> ReadAllInternal()
    {
        if (!File.Exists(_journalPath))
        {
            return [];
        }

        string json = File.ReadAllText(_journalPath);
        return jsonSerializer.Deserialize<List<PersistedServerRoute>>(json) ?? [];
    }

    private void SaveInternal(List<PersistedServerRoute> routes)
    {
        string? dir = Path.GetDirectoryName(_journalPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(_journalPath, jsonSerializer.Serialize(routes));
    }
}
