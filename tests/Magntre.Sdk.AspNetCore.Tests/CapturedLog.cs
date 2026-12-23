using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore.Tests;

internal sealed record Line(string Category, LogLevel Level, string Text);

internal sealed class CapturedLog : ILoggerProvider
{
    private readonly ConcurrentQueue<Line> lines = new();

    public IReadOnlyList<Line> Lines => [.. lines];

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(CapturedLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            log.lines.Enqueue(new(category, logLevel, $"{formatter(state, exception)} {exception}"));
    }
}
