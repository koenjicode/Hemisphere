namespace Hemisphere;

/// <summary>Plugin logger. Thread-safe.</summary>
public interface IPluginLog
{
    void Debug(string message);
    void Info(string message);
    void Warning(string message);
    void Error(string message, Exception? exception = null);
}
