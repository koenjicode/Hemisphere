using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Internal;
using Hemisphere.Host.Interop;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Host.Plugins;

namespace Hemisphere.Host;

/// <summary>Called once by the native bootstrap (native/Bootstrap/src/DotNetHost.cpp) on its own thread.</summary>
public static class EntryPoint
{
    private static Framework.Framework? _framework;
    private static EngineHooks? _engineHooks;
    private static BattleEventHooks? _battleEventHooks;
    private static GameData? _gameData;
    private static MusicPlayer? _music;
    private static MainMenuHooks? _mainMenuHooks;
    private static NavBarHooks? _navBarHooks;
    private static PadReader? _padReader;
    private static ModalHooks? _modalHooks;
    private static GameFlowHooks? _gameFlowHooks;
    private static PracticeMenuHooks? _practiceMenuHooks;
    private static OptionsMenuHooks? _optionsMenuHooks;
    private static PluginManager? _plugins;

    /// <returns>0 on success. Any other value makes the bootstrap log a failure; the game keeps running.</returns>
    [UnmanagedCallersOnly]
    public static unsafe int Initialize(BootstrapArgs* args)
    {
        try
        {
            if (args == null || args->StructSize != sizeof(BootstrapArgs))
            {
                return 2; // bootstrap and host were built from different versions
            }

            Start(new string(args->HemisphereDirectory), args->GameModuleBase, checked((nint)args->GameModuleSize), args->ConsoleOutput);
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Logger.Error("Hemisphere failed to start.", ex);
            }
            catch
            {
                // Nothing left to report to.
            }

            return 1;
        }
    }

    /// <summary>"0.1.0 - abc12345-dirty": the version plus the build id CMake stamps in ("local" otherwise).</summary>
    private static string BuildVersion()
    {
        var informational = typeof(EntryPoint).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        var plus = informational.IndexOf('+');
        return plus < 0 ? $"{informational} - local" : $"{informational[..plus]} - {informational[(plus + 1)..]}";
    }

    /// <summary>Resolves every PolarisStructs signature once, before plugins load. Resolved offsets are cached in
    /// PolarisStructs.cache.json, keyed by the game exe's PE timestamp, so later starts skip the scan.</summary>
    private static void InitializePolarisStructs(string hemisphereDirectory, nint moduleBase, nint moduleSize, uint timestamp)
    {
        var cache = new FileInfo(Path.Combine(hemisphereDirectory, "PolarisStructs.cache.json"));

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var missing = PolarisStructs.PolarisStructsInit.Initialize(moduleBase, checked((int)moduleSize), cache, timestamp.ToString());
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);

        Logger.Info($"PolarisStructs resolved in {elapsed.TotalMilliseconds:F0} ms (game build {timestamp}).");
        foreach (var name in missing)
        {
            Logger.Warning($"PolarisStructs signature not found: {name}. Members that use it will throw.");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Start(string hemisphereDirectory, nint moduleBase, nint moduleSize, nint consoleOutput)
    {
        Logger.Open(Path.Combine(hemisphereDirectory, "Hemisphere.log"));
        Logger.IsConsoleDebugEnabled = HemisphereSettings.IsConsoleDebugEnabled(hemisphereDirectory);
        if (consoleOutput != 0)
        {
            Logger.EnableConsole(consoleOutput);
        }

        Logger.Info($"Hemisphere {BuildVersion()} on .NET {Environment.Version}.");
        Logger.Debug($"Game module at 0x{moduleBase:X}, size 0x{moduleSize:X}.");

        var gameBuild = GameVersionGate.ReadBuild(moduleBase);
        if (!GameVersionGate.IsSupported(gameBuild))
        {
            var supported = string.Join(", ", GameVersionGate.SupportedBuilds);
            if (!HemisphereSettings.IsUnsupportedGameAllowed(hemisphereDirectory))
            {
                Logger.Warning($"Hemisphere is disabled: TEKKEN 8 build {gameBuild} isn't supported by this "
                    + $"release, which supports build {supported}. No plugins will run until Hemisphere is updated.");
                UnsupportedGameNotice.Start(hemisphereDirectory, moduleBase, moduleSize, gameBuild);
                return;
            }

            Logger.Warning($"TEKKEN 8 build {gameBuild} isn't supported by this release (build {supported}). "
                + "Starting anyway because AllowUnsupportedBuilds=1 in Hemisphere.ini; data the game moved can be read wrong.");
        }
        else
        {
            Logger.Info($"TEKKEN 8 build {gameBuild}.");
        }

        InitializePolarisStructs(hemisphereDirectory, moduleBase, moduleSize, gameBuild);

        var scanner = new SigScanner(moduleBase, moduleSize);
        var addresses = new GameAddresses();
        addresses.ResolveAll(scanner, Logger.Debug, Logger.Warning);

        // Before the first hook, so every hook copies its code into memory within reach of the game.
        NearHookBuffer.Reserve(moduleBase, moduleSize);

        _framework = new Framework.Framework();
        _engineHooks = new EngineHooks(_framework, addresses);
        _engineHooks.Install();

        _gameData = new GameData(_framework);
        _gameData.Install();

        _music = new MusicPlayer(_framework);
        _music.Install();

        _mainMenuHooks = new MainMenuHooks();
        _mainMenuHooks.Install(addresses, _framework);

        _navBarHooks = new NavBarHooks();
        _navBarHooks.Install(addresses, _mainMenuHooks);

        _padReader = new PadReader();
        _padReader.Install(addresses, _framework);

        _modalHooks = new ModalHooks();
        _modalHooks.Install(addresses, _mainMenuHooks, _framework);
        _mainMenuHooks.Modals = _modalHooks; // entry handlers' modals hold the menu

        var widgets = new WidgetStore(_framework);
        _gameFlowHooks = new GameFlowHooks();
        _gameFlowHooks.Install(_framework, _mainMenuHooks, _gameData, widgets, scanner, addresses);
        _gameFlowHooks.SetVideoServices(_music, _padReader);
        _modalHooks.CurrentScreen = () => _gameFlowHooks.CurrentScreen;

        var overlay = new GameOverlay(_framework, _modalHooks, () => _gameFlowHooks.CurrentScreen);
        var quickSelectLists = new QuickSelectLists(overlay, _gameData, _navBarHooks);
        UnrealReflection.Install(addresses);
        var mainMenuController = () => _gameFlowHooks.CurrentScreen == GameScreen.MainMenu ? _mainMenuHooks.Controller : 0;
        var mainMenuWipe = new MainMenuWipe(_framework, mainMenuController);
        var mainMenuFade = new MainMenuFade(_framework, mainMenuWipe, _navBarHooks, widgets, mainMenuController,
            addresses.TryGet(GameAddress.OptionsDescriptionBar, out var descriptionBar) ? descriptionBar : 0,
            addresses.TryGet(GameAddress.MainMenuUpdateDescription, out var updateDescription) ? updateDescription : 0,
            addresses.TryGet(GameAddress.MainMenuUpdateButtonHelp, out var updateButtonHelp) ? updateButtonHelp : 0);
        _mainMenuHooks.Wipe = mainMenuWipe;
        _mainMenuHooks.Banners = new MainMenuBanners(_framework, widgets, _mainMenuHooks, mainMenuController);
        _mainMenuHooks.MenuReplaced = () =>
        {
            mainMenuWipe.Forget();
            mainMenuFade.Reset();
        };
        _mainMenuHooks.Overlay = overlay;
        var screens = new PluginScreens(_framework, overlay, _modalHooks, _padReader, _navBarHooks, widgets, mainMenuFade,
            () => _gameFlowHooks.CurrentScreen, () => _optionsMenuHooks?.TopPageWidget ?? 0,
            () => _optionsMenuHooks?.IsEntryScreenOpen ?? false);
        _practiceMenuHooks = new PracticeMenuHooks();
        _practiceMenuHooks.Install(scanner, addresses, _mainMenuHooks, _modalHooks, overlay, _framework, () => _gameFlowHooks.CurrentScreen);

        _optionsMenuHooks = new OptionsMenuHooks();
        _optionsMenuHooks.Install(addresses, _mainMenuHooks, _modalHooks, _padReader, widgets, _navBarHooks, _framework);
        _optionsMenuHooks.AddPagesTo(_practiceMenuHooks);

        var battleState = new BattleState(_framework, _gameFlowHooks);
        var gameStates = new GameStates(_framework, _gameFlowHooks, _mainMenuHooks);
        var battlePlayers = new BattlePlayers(battleState, _gameData);
        BattleWatcher.Fighters = battlePlayers;
        BattleWatcher.State = battleState;
        var battlePause = new BattlePause(_framework, battleState, _padReader);
        battlePause.Install();
        BattleWatcher.Pause = battlePause;
        _modalHooks.BattlePause = battlePause;
        _gameFlowHooks.ScreenChanged += BattleWatcher.OnScreenChanged; // before any plugin's handlers

        _battleEventHooks = new BattleEventHooks(_framework, battlePlayers);
        _battleEventHooks.Install();

        // Host-wide objects the per-plugin services are built from; the game data is also shared
        // with every plugin as a service.
        var services = new ScopedServiceRegistry(_framework, scanner, addresses, _gameData, _music, quickSelectLists, _mainMenuHooks, _navBarHooks, _padReader, _modalHooks, _gameFlowHooks, _practiceMenuHooks, _optionsMenuHooks, battleState, battlePlayers, battlePause, widgets, screens, gameStates);
        Logger.Debug($"Plugin services: {string.Join(", ", services.ServiceTypes.Select(static t => t.Name))}.");
        var gameFlowHooks = _gameFlowHooks;
        var reloadAlert = new HotReloadAlert(_modalHooks);
        _optionsMenuHooks.PluginRowsDisabled += (plugin, fiber) =>
            reloadAlert.Report(plugin, "Its options on this page are disabled until you reopen the page.", fiber);
        _plugins = new PluginManager(
            Path.Combine(hemisphereDirectory, "plugins"),
            Path.Combine(hemisphereDirectory, ".shadow"),
            new DisabledPlugins(Path.Combine(hemisphereDirectory, "disabled-plugins.json")),
            services,
            gameStates,
            _framework,
            holdChanges: () => gameFlowHooks.Online.Match != OnlineMatchType.None,
            reloadAlert);
        var hotReload = HemisphereSettings.IsHotReloadEnabled(hemisphereDirectory);
        var ownWidgets = new Widgets(widgets, _framework, screens, new PluginLog("Hemisphere"), hemisphereDirectory);
        var optionsMenuHooks = _optionsMenuHooks;
        Func<string, Func<Task>?> getSettingsPage = plugin => optionsMenuHooks.FindSettingsPage(plugin) is { } page
            ? () => screens.Leave((opened, closing, ending) => optionsMenuHooks.ShowSettingsPage(page, opened, closing, ending))
            : null;
        HemisphereSettings.Install(_optionsMenuHooks, _modalHooks, _framework, _plugins, ownWidgets, _mainMenuHooks.IsOnline,
            getSettingsPage, hemisphereDirectory, canHotReload: _engineHooks.TickInstalled);
        HemisphereSettings.InstallPracticeEntry(_practiceMenuHooks, _modalHooks, _plugins, ownWidgets, _mainMenuHooks.IsOnline,
            getSettingsPage);

        // Plugins initialise on the game thread so they can touch game state straight away. Without the tick
        // hook (unknown game version) there is no game thread to wait for, so load them here instead.
        if (_engineHooks.TickInstalled)
        {
            Logger.Debug("Plugins will load on the first engine tick.");
            _ = _framework.RunOnGameThread(() =>
            {
                _plugins.LoadAll();
                if (hotReload)
                {
                    _plugins.StartWatching();
                }
            });
        }
        else
        {
            Logger.Warning("Loading plugins on the bootstrap thread because the engine tick hook is missing.");
            _plugins.LoadAll();
            if (hotReload)
            {
                Logger.Warning("Hot reload needs the engine tick hook; it stays off.");
            }
        }
    }
}
