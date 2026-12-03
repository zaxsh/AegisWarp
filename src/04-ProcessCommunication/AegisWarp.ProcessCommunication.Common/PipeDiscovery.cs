using System.Security.Cryptography;
using Microsoft.Win32;

namespace AegisWarp.ProcessCommunication.Common;

public interface IPipeNameStore
{
    void PublishPipeName(string pipeName);
    string? ReadPipeName();
    void DeletePipeName();
}

public static class PipeNameGenerator
{
    public static string Generate() =>
        NamedPipeConfiguration.PipePrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
}

public sealed class RegistryPipeNameStore(
    RegistryHive hive = RegistryHive.LocalMachine,
    string subKeyPath = NamedPipeConfiguration.RegistryPath,
    string valueName = NamedPipeConfiguration.RegistryKey) : IPipeNameStore
{
    public void PublishPipeName(string pipeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey subKey = baseKey.CreateSubKey(subKeyPath, writable: true);
        subKey.SetValue(valueName, pipeName, RegistryValueKind.String);
    }

    public string? ReadPipeName()
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey? subKey = baseKey.OpenSubKey(subKeyPath, writable: false);
        return subKey?.GetValue(valueName) as string;
    }

    public void DeletePipeName()
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey? subKey = baseKey.OpenSubKey(subKeyPath, writable: true);
        subKey?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}

public sealed class InMemoryPipeNameStore(string? initialPipeName = null) : IPipeNameStore
{
    private readonly object _sync = new();
    private string? _pipeName = initialPipeName;

    public void PublishPipeName(string pipeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        lock (_sync)
        {
            _pipeName = pipeName;
        }
    }

    public string? ReadPipeName()
    {
        lock (_sync)
        {
            return _pipeName;
        }
    }

    public void DeletePipeName()
    {
        lock (_sync)
        {
            _pipeName = null;
        }
    }
}
