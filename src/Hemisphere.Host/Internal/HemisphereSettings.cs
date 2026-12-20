using System.Runtime.InteropServices;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Internal;

/// <summary>
/// Hemisphere's own entry at the top of the Options list, Hemisphere Settings. Its page holds Plugin Settings (does nothing
/// yet) and Log Settings, a sub page whose Log Console row is the <c>Console</c> key of <c>Hemisphere.ini</c> that the native
/// loader reads at startup.
/// </summary>
internal static class HemisphereSettings
{
    private const string Section = "Hemisphere";
    private const string ConsoleKey = "Console";
    private const string HotReloadKey = "HotReload";

    /// <summary>The <c>HotReload</c> key of <c>Hemisphere.ini</c>: 1 reloads plugins when their DLLs change.</summary>
    public static bool IsHotReloadEnabled(string hemisphereDirectory) =>
        GetPrivateProfileIntW(Section, HotReloadKey, 0, Path.Combine(hemisphereDirectory, "Hemisphere.ini")) != 0;

    public static void Install(OptionsMenuHooks options, string hemisphereDirectory)
    {
        if (!options.IsInstalled || !options.ArePagesInstalled)
        {
            return;
        }

        var log = new PluginLog("Hemisphere");
        var ini = Path.Combine(hemisphereDirectory, "Hemisphere.ini");

        var settings = options.AddPage(new OptionPageOptions
        {
            Title = "Hemisphere Settings",
            Description = "Adjust Hemisphere and its plugins.",
            InsertBefore = OptionTopKey.GameOptions,
        }, log);
        if (settings is null)
        {
            return;
        }

        var logPage = options.AddPage(new OptionPageOptions { Title = "Log Settings" }, log, parent: settings);
        if (logPage is null)
        {
            return;
        }

        options.AddRow(settings.Key, new OptionButtonOptions
        {
            Text = "Plugin Settings",
            Description = "Not available yet.",
        }, log);

        options.AddRow(settings.Key, new OptionButtonOptions
        {
            Text = "Log Settings",
            Description = "Adjust how Hemisphere shows its log.",
            OnPressed = () =>
            {
                options.OpenSubPage(logPage);
                return Task.CompletedTask;
            },
        }, log);

        options.AddRow(logPage.Key, new OptionSelectionOptions
        {
            Text = "Log Console",
            Description = "Open a window that shows Hemisphere's log while the game runs. Closing the window closes the game. "
                + "Takes effect the next time the game starts.",
            Values = ["Off", "On"],
            Value = GetPrivateProfileIntW(Section, ConsoleKey, 0, ini) != 0 ? 1 : 0,
            OnChanged = value =>
            {
                if (WritePrivateProfileStringW(Section, ConsoleKey, value == 0 ? "0" : "1", ini))
                {
                    log.Info($"Log Console set to {(value == 0 ? "Off" : "On")} for the next start.");
                }
                else
                {
                    log.Warning($"Could not save Log Console to {ini} (error {Marshal.GetLastPInvokeError()}).");
                }
            },
        }, log);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetPrivateProfileIntW(string section, string key, int fallback, string path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WritePrivateProfileStringW(string section, string key, string value, string path);
}
