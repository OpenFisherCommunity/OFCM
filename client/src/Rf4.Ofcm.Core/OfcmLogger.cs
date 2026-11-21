using System.Text;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class OfcmLogger : IOfcmLogger, IDisposable
{
    private readonly object _gate = new();
    private readonly TextWriter _console;
    private readonly StreamWriter? _file;
    private readonly OfcmLogLevel _minimumLevel;
    private bool _disposed;

    public OfcmLogger(TextWriter console, string? logFile = null, OfcmLogLevel minimumLevel = OfcmLogLevel.Debug)
    {
        _console = console ?? throw new ArgumentNullException(nameof(console));
        _minimumLevel = minimumLevel;

        if (!string.IsNullOrWhiteSpace(logFile))
        {
            var fullPath = Path.GetFullPath(logFile);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            _file = new StreamWriter(fullPath, append: true, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true
            };
        }
    }

    public void Log(OfcmLogLevel level, string message, Exception? exception = null)
    {
        if (level < _minimumLevel)
        {
            return;
        }

        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} [{FormatLevel(level)}] {message}";
        lock (_gate)
        {
            ThrowIfDisposed();
            _console.WriteLine(line);
            _file?.WriteLine(line);

            if (exception is not null)
            {
                _console.WriteLine(exception);
                _file?.WriteLine(exception);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _file?.Dispose();
        }
    }

    private static string FormatLevel(OfcmLogLevel level) => level switch
    {
        OfcmLogLevel.Debug => "DBG",
        OfcmLogLevel.Information => "INF",
        OfcmLogLevel.Warning => "WRN",
        OfcmLogLevel.Error => "ERR",
        _ => "???"
    };

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(OfcmLogger));
        }
    }
}

public sealed class NullOfcmLogger : IOfcmLogger
{
    public static NullOfcmLogger Instance { get; } = new();

    private NullOfcmLogger()
    {
    }

    public void Log(OfcmLogLevel level, string message, Exception? exception = null)
    {
    }
}

internal sealed class ScopedOfcmLogger : IOfcmLogger
{
    private readonly IOfcmLogger _inner;
    private readonly string _modId;

    public ScopedOfcmLogger(IOfcmLogger inner, string modId)
    {
        _inner = inner;
        _modId = modId;
    }

    public void Log(OfcmLogLevel level, string message, Exception? exception = null)
    {
        _inner.Log(level, $"[{_modId}] {message}", exception);
    }
}
