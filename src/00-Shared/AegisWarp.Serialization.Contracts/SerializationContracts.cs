using System.Security.Cryptography;

namespace AegisWarp.Serialization.Contracts;

public interface IJsonSerializer
{
    string Serialize<T>(T value);
    T? Deserialize<T>(string json);
}

public interface IProtectedFileStorage
{
    Task WriteProtectedAsync<T>(string path, T value, DataProtectionScope scope, CancellationToken ct = default);
    Task<T?> ReadProtectedAsync<T>(string path, DataProtectionScope scope, CancellationToken ct = default);
}
