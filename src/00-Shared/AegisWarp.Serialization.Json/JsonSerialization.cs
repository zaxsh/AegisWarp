using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AegisWarp.Serialization.Contracts;
using Autofac;

namespace AegisWarp.Serialization.Json;

public sealed class SystemTextJsonSerializer : IJsonSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}

public sealed class DpapiProtectedFileStorage(IJsonSerializer serializer) : IProtectedFileStorage
{
    public async Task WriteProtectedAsync<T>(string path, T value, DataProtectionScope scope, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        byte[] plainBytes = Encoding.UTF8.GetBytes(serializer.Serialize(value));
        byte[] protectedBytes = ProtectedData.Protect(plainBytes, optionalEntropy: null, scope);
        await File.WriteAllBytesAsync(path, protectedBytes, ct);
    }

    public async Task<T?> ReadProtectedAsync<T>(string path, DataProtectionScope scope, CancellationToken ct = default)
    {
        if (!File.Exists(path))
        {
            return default;
        }

        byte[] protectedBytes = await File.ReadAllBytesAsync(path, ct);
        byte[] plainBytes = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, scope);
        string json = Encoding.UTF8.GetString(plainBytes);
        return serializer.Deserialize<T>(json);
    }
}

public sealed class SerializationModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<SystemTextJsonSerializer>().As<IJsonSerializer>().SingleInstance();
        builder.RegisterType<DpapiProtectedFileStorage>().As<IProtectedFileStorage>().SingleInstance();
    }
}
