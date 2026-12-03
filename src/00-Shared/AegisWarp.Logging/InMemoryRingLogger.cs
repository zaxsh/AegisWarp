using System.Text.RegularExpressions;
using AegisWarp.Logging.Contracts;
using Autofac;

namespace AegisWarp.Logging;

public sealed partial class InMemoryRingLogger : IAegisLogger, IInMemoryLogBuffer
{
    private readonly int _capacity;
    private readonly Queue<LogEntry> _entries;
    private readonly object _sync = new();

    public InMemoryRingLogger(int capacity = 1024)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
        _entries = new Queue<LogEntry>(capacity);
    }

    public void Log(LogLevel level, string category, string message)
    {
        string sanitized = RedactSensitiveData(message);
        var entry = new LogEntry(DateTime.UtcNow, level, category, sanitized);

        lock (_sync)
        {
            if (_entries.Count >= _capacity)
            {
                _entries.Dequeue();
            }

            _entries.Enqueue(entry);
        }
    }

    public void Info(string category, string message) => Log(LogLevel.Information, category, message);

    public void Warn(string category, string message) => Log(LogLevel.Warning, category, message);

    public void Error(string category, string message, Exception? exception = null)
    {
        string combined = exception is null ? message : $"{message} ({exception.GetType().Name}: {exception.Message})";
        Log(LogLevel.Error, category, combined);
    }

    public IReadOnlyList<LogEntry> Snapshot()
    {
        lock (_sync)
        {
            return _entries.ToArray();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
        }
    }

    public static string RedactSensitiveData(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        string redacted = BearerTokenRegex().Replace(input, "$1[REDACTED]");
        redacted = Ipv4Regex().Replace(redacted, "[REDACTED-IP]");
        return redacted;
    }

    [GeneratedRegex(@"(Bearer\s+|token[=:]\s*|key[=:]\s*)([^\s,;]+)", RegexOptions.IgnoreCase)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b")]
    private static partial Regex Ipv4Regex();
}

public sealed class LoggingModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<InMemoryRingLogger>()
            .As<IAegisLogger>()
            .As<IInMemoryLogBuffer>()
            .SingleInstance();
    }
}
