namespace Hemisphere.Plugin.Services;

/// <summary>Plugin logger. Thread-safe.</summary>
public interface IPluginLog : IHemisphereService
{
    /// <summary>Writes to <c>Hemisphere.log</c>. The console only shows it with <c>ConsoleDebug=1</c> in
    /// <c>Hemisphere.ini</c>.</summary>
    void Debug(string message);
    void Info(string message);
    void Warning(string message);
    void Error(string message, Exception? exception = null);
}
