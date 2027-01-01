using System.Text;
using System.Threading.Channels;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;
using Microsoft.Win32.SafeHandles;

namespace Hemisphere.Host.Logging;

/// <summary>Writes Hemisphere.log and, when the bootstrap started one, the live console window. Thread-safe. The file is
/// flushed on every line so a crash keeps the log; a background thread writes to the console so a slow window never holds up
/// the game.</summary>
internal static class Logger
{
    private static readonly Lock Gate = new();
    private static StreamWriter? _writer;
    private static Channel<string>? _console;

    /// <summary>Whether the console shows debug messages too: <c>ConsoleDebug=1</c> in <c>Hemisphere.ini</c>. The file always
    /// gets them.</summary>
    public static bool IsConsoleDebugEnabled { get; set; }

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

    /// <summary>Mirrors log lines to the console window the native bootstrap opened.</summary>
    public static void EnableConsole(nint consoleOutput)
    {
        lock (Gate)
        {
            if (_console is not null)
            {
                return;
            }

            _console = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
            var reader = _console.Reader;
            var thread = new Thread(() => PumpConsole(reader, consoleOutput))
            {
                IsBackground = true,
                Name = "Hemisphere console",
                Priority = ThreadPriority.BelowNormal,
            };
            thread.Start();
        }
    }

    public static void Write(string level, string source, string message, Exception? exception = null)
    {
        var time = DateTime.Now.ToString("HH:mm:ss.fff");
        var line = $"[{time}] [{level}] [{source}] {message}";
        if (exception is not null)
        {
            line += Environment.NewLine + exception;
        }

        lock (Gate)
        {
            _writer?.WriteLine(line);
        }

        if (level != "DEBUG" || IsConsoleDebugEnabled)
        {
            _console?.Writer.TryWrite(Colorize(time, level, source, message, exception));
        }
    }

    /// <summary>For what only helps when looking into Hemisphere itself.</summary>
    public static void Debug(string message) => Write("DEBUG", "Hemisphere", message);

    public static void Info(string message) => Write("INFO", "Hemisphere", message);

    public static void Warning(string message) => Write("WARN", "Hemisphere", message);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", "Hemisphere", message, exception);

    private static string Colorize(string time, string level, string source, string message, Exception? exception)
    {
        // ANSI colours; the bootstrap turned on virtual terminal processing.
        var levelColor = level switch
        {
            "DEBUG" => "\e[90m",
            "WARN" => "\e[93m",
            "ERROR" => "\e[91m",
            _ => "\e[97m",
        };
        var messageColor = level is "WARN" or "ERROR" ? levelColor : "\e[0m";
        var text = $"\e[90m[{time}]\e[0m {levelColor}{level,-5}\e[0m \e[36m[{source}]\e[0m {messageColor}{message}\e[0m";
        if (exception is not null)
        {
            text += $"\n\e[91m{exception}\e[0m";
        }

        return text + "\n";
    }

    private static void PumpConsole(ChannelReader<string> reader, nint consoleOutput)
    {
        // consoleOutput is the CONOUT$ handle, owned by the bootstrap.
        var handle = new SafeFileHandle(consoleOutput, ownsHandle: false);
        var stream = new FileStream(handle, FileAccess.Write, 1);
        var stdout = new StreamWriter(stream, new UTF8Encoding(false), 4096);
        try
        {
            while (reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
            {
                while (reader.TryRead(out var text))
                {
                    stdout.Write(text);
                }

                stdout.Flush();
            }
        }
        catch (IOException)
        {
            // The console stopped accepting output. Stop queueing lines for it; the log file carries on.
            var channel = Interlocked.Exchange(ref _console, null);
            channel?.Writer.TryComplete();
            lock (Gate)
            {
                _writer?.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [INFO] [Hemisphere] Console output stopped; logging continues in this file.");
            }
        }
        catch (Exception ex)
        {
            var channel = Interlocked.Exchange(ref _console, null);
            channel?.Writer.TryComplete();
            lock (Gate)
            {
                _writer?.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [ERROR] [Hemisphere] Console output stopped.{Environment.NewLine}{ex}");
            }
        }
    }
}

/// <summary>Per-plugin view of the log, tagged with the plugin class's name.</summary>
[ScopedService(typeof(IPluginLog))]
internal sealed class PluginLog : IPluginLog
{
    private readonly string source;

    [ServiceConstructor]
    public PluginLog(PluginIdentity identity) => source = identity.TypeName;

    /// <summary>A log for host code that is not a plugin service.</summary>
    public PluginLog(string source) => this.source = source;

    public void Debug(string message) => Logger.Write("DEBUG", source, message);

    public void Info(string message) => Logger.Write("INFO", source, message);

    public void Warning(string message) => Logger.Write("WARN", source, message);

    public void Error(string message, Exception? exception = null) => Logger.Write("ERROR", source, message, exception);
}
