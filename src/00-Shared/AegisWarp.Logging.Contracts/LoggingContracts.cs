namespace AegisWarp.Logging.Contracts;

public enum LogLevel
{
    Trace = 0,
    Debug = 1,
    Information = 2,
    Warning = 3,
    Error = 4,
    Critical = 5,
}

public sealed record LogEntry(DateTime UtcTimestamp, LogLevel Level, string Category, string Message);

public interface IAegisLogger
{
    void Log(LogLevel level, string category, string message);
    void Info(string category, string message);
    void Warn(string category, string message);
    void Error(string category, string message, Exception? exception = null);
}

public interface IInMemoryLogBuffer
{
    IReadOnlyList<LogEntry> Snapshot();
    void Clear();
}
