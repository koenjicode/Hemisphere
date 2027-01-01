using System.Runtime.InteropServices;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Plugins;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;
using Hemisphere.UI;

namespace Hemisphere.Host.Internal;

/// <summary>Hemisphere's own entries at the top of the Options list: Hemisphere Settings and Hemisphere Plugins, which opens
/// <see cref="PluginInstallerScreen"/>. Developer Settings has Hot Reloading, which applies at once, and Log Console, which
/// the native loader reads from <c>Hemisphere.ini</c> at startup, so changing it offers to quit the game.</summary>
internal static class HemisphereSettings
{
    private const string Section = "Hemisphere";
    private const string ConsoleKey = "Console";
    private const string HotReloadKey = "HotReload";
    private const string ConsoleDebugKey = "ConsoleDebug";
    private const string AllowUnsupportedBuildsKey = "AllowUnsupportedBuilds";

    /// <summary>The <c>HotReload</c> key of <c>Hemisphere.ini</c>: 1 reloads plugins when their DLLs change. Off when the
    /// key is missing.</summary>
    public static bool IsHotReloadEnabled(string hemisphereDirectory) =>
        GetPrivateProfileIntW(Section, HotReloadKey, 0, Path.Combine(hemisphereDirectory, "Hemisphere.ini")) != 0;

    /// <summary>The <c>ConsoleDebug</c> key of <c>Hemisphere.ini</c>: 1 shows debug messages in the console too. Off when
    /// the key is missing.</summary>
    public static bool IsConsoleDebugEnabled(string hemisphereDirectory) =>
        GetPrivateProfileIntW(Section, ConsoleDebugKey, 0, Path.Combine(hemisphereDirectory, "Hemisphere.ini")) != 0;

    /// <summary>The <c>AllowUnsupportedBuilds</c> key of <c>Hemisphere.ini</c>: 1 starts Hemisphere on a game build it doesn't
    /// support (see <see cref="GameVersionGate"/>). Off when the key is missing.</summary>
    public static bool IsUnsupportedGameAllowed(string hemisphereDirectory) =>
        GetPrivateProfileIntW(Section, AllowUnsupportedBuildsKey, 0, Path.Combine(hemisphereDirectory, "Hemisphere.ini")) != 0;

    private const string PluginsTitle = "Hemisphere Plugins";
    private const string PluginsDescription = "Enable, disable and configure your plugins.";

    /// <summary>Adds Hemisphere Plugins to the Practice menu, just above Return to Main Menu.</summary>
    public static void InstallPracticeEntry(
        PracticeMenuHooks practiceMenu, ModalHooks modal, PluginManager plugins, IWidgets widgets, Func<bool> isOnline,
        Func<string, Func<Task>?> getSettingsPage)
    {
        if (!practiceMenu.IsInstalled)
        {
            return;
        }

        var log = new PluginLog("Hemisphere");
        new PracticeMenu(practiceMenu, log).AddEntry(new PracticeMenuEntryOptions
        {
            Label = PluginsTitle,
            Description = PluginsDescription,
            OnTriggeredAsync = () => widgets.Show(new PluginInstallerScreen(widgets, plugins, modal, log, isOnline, getSettingsPage)),
        }, isLast: true);
    }

    public static void Install(
        OptionsMenuHooks options,
        ModalHooks modal,
        Framework.Framework framework,
        PluginManager plugins,
        IWidgets widgets,
        Func<bool> isOnline,
        Func<string, Func<Task>?> getSettingsPage,
        string hemisphereDirectory,
        bool canHotReload)
    {
        if (!options.IsInstalled || !options.ArePagesInstalled)
        {
            return;
        }

        var log = new PluginLog("Hemisphere");
        var ini = Path.Combine(hemisphereDirectory, "Hemisphere.ini");

        // What the game started with: a change from it to a startup-only setting needs a restart.
        var startConsole = GetPrivateProfileIntW(Section, ConsoleKey, 0, ini) != 0;
        var console = startConsole;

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

        // Before the same entry as the one above, so it goes below that one.
        options.AddPage(new OptionPageOptions
        {
            Title = PluginsTitle,
            Description = PluginsDescription,
            InsertBefore = OptionTopKey.GameOptions,
        }, log, openScreen: () => widgets.Show(new PluginInstallerScreen(widgets, plugins, modal, log, isOnline, getSettingsPage)));

        var develeoperPage = options.AddPage(new OptionPageOptions { Title = "Developer Settings" }, log, parent: settings);
        if (develeoperPage is null)
        {
            return;
        }

        develeoperPage.BeforeClose = () => console != startConsole && modal.IsInstalled
            ? OfferRestart(modal, framework, log)
            : Task.CompletedTask;

        options.AddRow(settings.Key, new OptionButtonOptions
        {
            Label = "Developer Settings",
            Description = "Accesses the developer settings.",
            OnTriggered = () => options.OpenSubPage(develeoperPage),
        }, log);
        
        options.AddRow(develeoperPage.Key, new OptionSelectionOptions
        {
            Label = "Hot Reloading",
            Description = "Enables hot reloading for developer plugins.",
            Values = ["Off", "On"],
            Value = GetPrivateProfileIntW(Section, HotReloadKey, 0, ini) != 0 ? 1 : 0,
            OnChanged = value =>
            {
                if (!WritePrivateProfileStringW(Section, HotReloadKey, value == 0 ? "0" : "1", ini))
                {
                    log.Warning($"Could not save Hot Reloading to {ini} (error {Marshal.GetLastPInvokeError()}).");
                }

                if (value == 0)
                {
                    plugins.StopWatching();
                }
                else if (canHotReload)
                {
                    plugins.StartWatching();
                }
                else
                {
                    log.Warning("Hot Reloading needs the engine tick hook; it stays off until it is available.");
                }

                if (console != startConsole && modal.IsInstalled)
                {
                    
                }
            },
        }, log);

        options.AddRow(develeoperPage.Key, new OptionSelectionOptions
        {
            Label = "Log Console",
            Description = "Open a sub window that shows Hemisphere's log while the game runs.",
            Values = ["Off", "On"],
            Value = GetPrivateProfileIntW(Section, ConsoleKey, 0, ini) != 0 ? 1 : 0,
            OnChanged = value =>
            {
                console = value != 0;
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

    /// <summary>Asks to quit the game when a setting that only applies at startup changed; Yes quits.</summary>
    private static async Task OfferRestart(ModalHooks modal, Framework.Framework framework, PluginLog log)
    {
        var choice = await modal.ShowChoice(new ModalChoiceOptions
        {
            Text = "You've adjust settings that requires you to restart the game to take effect. Would you like to restart the game?",
            Options = ["Yes", "No"],
            DefaultOption = 1,
        }, log);
        if (choice == 0)
        {
            log.Info("Quitting the game to apply a setting.");
            await framework.RunOnGameThread(() => GameQuit.Quit(log));
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetPrivateProfileIntW(string section, string key, int fallback, string path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WritePrivateProfileStringW(string section, string key, string value, string path);
}
