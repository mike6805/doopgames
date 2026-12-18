namespace DoopGames;

public enum LogLevel { Info, Warning, Error }

public readonly record struct LogEntry(LogLevel Level, string Message, DateTime Time, string? Details = null);

/// <summary>Write messages to the editor console (and standard output).</summary>
public static class Log
{
    private static readonly List<LogEntry> _entries = new();
    private static readonly object _lock = new();
    public const int MaxEntries = 2000;

    public static event Action<LogEntry>? MessageLogged;

    public static IReadOnlyList<LogEntry> Entries
    {
        get { lock (_lock) return _entries.ToArray(); }
    }

    public static void Info(object? message) => Write(LogLevel.Info, message?.ToString() ?? "null");
    public static void Warn(object? message) => Write(LogLevel.Warning, message?.ToString() ?? "null");
    public static void Error(object? message) => Write(LogLevel.Error, message?.ToString() ?? "null");

    public static void Exception(Exception ex, string? context = null)
    {
        var inner = ex is System.Reflection.TargetInvocationException { InnerException: { } ie } ? ie : ex;
        Write(LogLevel.Error, (context != null ? context + ": " : "") + inner.GetType().Name + ": " + inner.Message, inner.StackTrace);
    }

    public static void Write(LogLevel level, string message, string? details = null)
    {
        var entry = new LogEntry(level, message, DateTime.Now, details);
        lock (_lock)
        {
            _entries.Add(entry);
            if (_entries.Count > MaxEntries) _entries.RemoveRange(0, _entries.Count - MaxEntries);
        }
        Console.WriteLine($"[{level}] {message}");
        MessageLogged?.Invoke(entry);
    }

    public static void Clear()
    {
        lock (_lock) _entries.Clear();
    }
}
