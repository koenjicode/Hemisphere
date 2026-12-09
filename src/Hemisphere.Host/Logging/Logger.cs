using System.Text;

namespace Hemisphere.Host.Logging;

/// <summary>Writes Hemisphere.log. Thread-safe; flushes every line so a crash keeps the log.</summary>
internal static class Logger
{
    private static readonly Lock Gate = new();
    private static StreamWriter? _writer;

    public static void Open(string path)
    {
        lock (Gate)
        {
            _writer ??= new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false))
            {
                AutoFlush = true,
            };
        }
    }

    public static void Write(string level, string source, string message, Exception? exception = null)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] [{source}] {message}";
        if (exception is not null)
        {
            line += Environment.NewLine + exception;
        }

        lock (Gate)
        {
            _writer?.WriteLine(line);
        }
    }

    public static void Info(string message) => Write("INFO", "Hemisphere", message);

    public static void Warning(string message) => Write("WARN", "Hemisphere", message);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", "Hemisphere", message, exception);
}

/// <summary>Per-plugin view of the log.</summary>
internal sealed class PluginLog(string source) : IPluginLog
{
    public void Debug(string message) => Logger.Write("DEBUG", source, message);

    public void Info(string message) => Logger.Write("INFO", source, message);

    public void Warning(string message) => Logger.Write("WARN", source, message);

    public void Error(string message, Exception? exception = null) => Logger.Write("ERROR", source, message, exception);
}
