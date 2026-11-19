using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Cue.Infrastructure.Logging;

/// <summary>Appends log lines to a daily file. Any I/O failure is swallowed: logging never takes the process down.</summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string directory;
    private readonly object writeLock = new();

    public FileLoggerProvider(string directory) => this.directory = directory;

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void Append(string line)
    {
        try
        {
            lock (writeLock)
            {
                Directory.CreateDirectory(directory);
                var name = $"cue-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log";
                File.AppendAllText(Path.Combine(directory, name), line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch (Exception)
        {
            // Logging must never throw.
        }
    }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider provider;
        private readonly string category;

        public FileLogger(FileLoggerProvider provider, string category)
        {
            this.provider = provider;
            this.category = category;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var time = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            var line = $"{time} [{logLevel}] {category}: {formatter(state, exception)}";
            if (exception is not null)
            {
                line += Environment.NewLine + exception;
            }

            provider.Append(line);
        }
    }
}
