using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Keeps what the server logs, so that a test can read what someone running it would read there, such as the setup link.
/// </summary>
public sealed class LogRecorder : ILoggerProvider
{
    private readonly ConcurrentQueue<IReadOnlyList<KeyValuePair<string, object?>>> entries = new();

    private readonly ConcurrentQueue<string> messages = new();

    /// <summary>Every line logged, as someone would read it, oldest first.</summary>
    public IReadOnlyCollection<string> Messages => messages;

    /// <summary>The newest value logged under this name, such as <c>SetupLink</c>.</summary>
    public string? Newest(string name) => entries.Reverse()
        .SelectMany(e => e).Where(p => p.Key == name).Select(p => p.Value?.ToString()).FirstOrDefault();

    /// <summary>Whether any value logged holds this text.</summary>
    public bool Holds(string text) => entries.SelectMany(e => e)
        .Any(p => p.Value?.ToString()?.Contains(text, StringComparison.Ordinal) == true);

    public ILogger CreateLogger(string categoryName) => new Logger(this);

    public void Dispose() { }

    private sealed class Logger(LogRecorder recorder) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            recorder.messages.Enqueue(formatter(state, exception));
            if (state is IReadOnlyList<KeyValuePair<string, object?>> values)
            {
                recorder.entries.Enqueue(values);
            }
        }
    }
}
