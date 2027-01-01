using Hemisphere.Hooking;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.UI;
using PolarisStructs.Tekken.Flow;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Internal;

/// <summary>
/// Tells the player, before the starting logos, that Hemisphere is disabled on this game build (see
/// <see cref="GameVersionGate"/>). Once per build: the build is remembered in <c>unsupported-game.txt</c> after the player
/// closes the modal.
/// <para>
/// Only what the modal needs is installed: the engine tick, the text hooks, the dialog and a hook on the scene update that
/// holds the logo scene while the modal is open. If any of their addresses is missing, nothing is installed and only the log
/// says why. No plugins load either way.
/// </para>
/// <para>
/// The logos are a scene (<see cref="SceneId.Logo"/>) that starts its work on its first update, so skipping that update keeps it from
/// starting. The modal opens once the game has its texts, and the logos play after it closes. If anything is missing or takes
/// too long, the logos just play.
/// </para>
/// </summary>
internal sealed unsafe class UnsupportedGameNotice
{
    private const string Text = "Hemisphere has been disabled due to the recent TEKKEN 8 update.\n"
        + "No plugins will run until Hemisphere is updated.";

    private const string NoticeFile = "unsupported-game.txt";

    // The game's fader has four full screen layers. The logo scene fades in layer 1, which is above the game's dialogs, once its
    // movie is ready. Layer 0 is behind all widgets, so it can stay black behind the modal.
    private const int FirstTopLayer = 1;
    private const int LastTopLayer = 2;
    private const int FaderLayers = 0x28;
    private const int FaderLayerSize = 0x28;
    private const int FaderLayerIsClear = 0x14; // byte: 0 black, 1 clear (or on the way there)
    private const int VtSetBlack = 0x28;        // void (fader, int layer): at once
    private const int VtSetClear = 0x58;        // void (fader, int layer): at once

    private const int ReleaseDelayTicks = 10; // so the press that closes the modal doesn't skip the logos
    private static readonly TimeSpan TextTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromMinutes(5);

    [Function(CallingConventions.Microsoft)]
    private delegate void UpdateSceneFn(nint sequence, nint control);

    // The notice and its hooks, kept alive for as long as the game runs.
    private static object[]? _keepAlive;

    private readonly string _noticeFile;
    private readonly uint _build;
    private readonly ModalHooks _modal;
    private readonly nint _fader; // address of the fader pointer variable
    private readonly PluginLog _log = new("Hemisphere");
    private readonly List<int> _clearedLayers = [];
    private Hook<UpdateSceneFn>? _updateScene;
    private volatile bool _isHolding;
    private volatile bool _isDone;
    private long _heldSince;
    private long _openedAt;
    private Task<int>? _shown;
    private int _releaseIn;

    private UnsupportedGameNotice(string noticeFile, uint build, ModalHooks modal, nint fader)
    {
        _noticeFile = noticeFile;
        _build = build;
        _modal = modal;
        _fader = fader;
    }

    /// <summary>Called instead of Hemisphere's normal start on a game build it doesn't support.</summary>
    public static void Start(string hemisphereDirectory, nint moduleBase, nint moduleSize, uint build)
    {
        var noticeFile = Path.Combine(hemisphereDirectory, NoticeFile);
        if (WasShownFor(noticeFile, build))
        {
            Logger.Info("The player has already been told about this game build; no modal.");
            return;
        }

        PolarisStructs.PolarisStructsInit.Initialize(moduleBase, checked((int)moduleSize),
            new FileInfo(Path.Combine(hemisphereDirectory, "PolarisStructs.cache.json")), build.ToString());
        var addresses = new GameAddresses();
        addresses.ResolveAll(new SigScanner(moduleBase, moduleSize), Logger.Debug, static _ => { });

        string[] needed =
        [
            GameAddress.EngineLoopTick, GameAddress.DialogLauncher, GameAddress.StdStringAssign, GameAddress.DialogFinished,
            GameAddress.TextLookup, GameAddress.TextFromString, GameAddress.ApplyLanguage, GameAddress.TextManager,
            GameAddress.ScreenFader,
        ];
        var missing = needed.Where(a => !addresses.TryGet(a, out _)).ToList();
        if (GameSequence.Addresses.UpdateScene.Value == 0)
        {
            missing.Add("GameSequence.UpdateScene");
        }

        if (missing.Count > 0)
        {
            Logger.Warning($"The modal that says so can't be shown on this game build either (missing: {string.Join(", ", missing)}).");
            return;
        }

        addresses.TryGet(GameAddress.ScreenFader, out var fader);
        NearHookBuffer.Reserve(moduleBase, moduleSize);

        var framework = new Framework.Framework();
        var engine = new EngineHooks(framework, addresses);
        engine.Install(battle: false);
        var text = new MainMenuHooks();
        text.InstallText(addresses, framework);
        var modal = new ModalHooks();
        modal.Install(addresses, text, framework);
        if (!engine.TickInstalled || !modal.IsInstalled || !GameLanguageSwitch.IsInstalled)
        {
            Logger.Warning("The modal that says so can't be shown on this game build either.");
            return;
        }

        var notice = new UnsupportedGameNotice(noticeFile, build, modal, fader);
        notice._updateScene = new Hook<UpdateSceneFn>((nint)GameSequence.Addresses.UpdateScene.Value, notice.OnUpdateScene);
        notice._updateScene.Enable();
        framework.Update += _ => notice.Update();
        _keepAlive = [notice, framework, engine, text, modal];
        Logger.Debug($"Unsupported game build: modal before the logos installed {SinceStart()}.");
    }

    /// <summary>"at 8.2 s": time since the game process started, to compare with when the logos appear.</summary>
    private static string SinceStart()
    {
        try
        {
            return $"at {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds:F1} s";
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static bool WasShownFor(string noticeFile, uint build)
    {
        try
        {
            return File.Exists(noticeFile) && File.ReadAllText(noticeFile).Trim() == build.ToString();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void OnUpdateScene(nint sequence, nint control)
    {
        if (!_isDone && sequence != 0 && control != 0 && ((GameSequence*)sequence)->CurrentScene == SceneId.Logo)
        {
            _isHolding = true;

            // What the skipped update would have done for the sequence: no result, and the task context for a scene change.
            ((SequenceControl*)control)->SceneResult = 0;
            ((GameSequence*)sequence)->TaskContext = ((SequenceControl*)control)->TaskContext;
            return;
        }

        _updateScene!.Original(sequence, control);
    }

    private void Update()
    {
        if (_isDone || !_isHolding)
        {
            return;
        }

        try
        {
            Advance();
        }
        catch (Exception ex)
        {
            Logger.Error("The unsupported game modal failed; the logos play now.", ex);
            Release();
        }
    }

    private void Advance()
    {
        if (_heldSince == 0)
        {
            _heldSince = Environment.TickCount64;
            Logger.Debug($"Unsupported game build: holding the logos {SinceStart()}.");
        }

        if (_releaseIn > 0)
        {
            if (--_releaseIn == 0)
            {
                Release();
            }

            return;
        }

        if (_shown is null)
        {
            if (GameLanguageSwitch.IsReady)
            {
                Open();
            }
            else if (Environment.TickCount64 - _heldSince > TextTimeout.TotalMilliseconds)
            {
                Logger.Warning("The game's texts did not load in time; the unsupported game modal is not shown.");
                Release();
            }

            return;
        }

        if (_shown.IsCompleted)
        {
            if (_shown.IsCompletedSuccessfully)
            {
                Remember();
            }
            else
            {
                Logger.Warning($"The unsupported game modal could not open ({_shown.Exception?.GetBaseException().Message}).");
            }

            _releaseIn = ReleaseDelayTicks;
        }
        else if (Environment.TickCount64 - _openedAt > CloseTimeout.TotalMilliseconds)
        {
            Logger.Warning("The unsupported game modal was not closed in time; the logos play now.");
            Release();
        }
    }

    private void Open()
    {
        ClearTopLayers();
        _openedAt = Environment.TickCount64;
        Logger.Debug($"Unsupported game build: modal opening {SinceStart()}.");
        _shown = _modal.ShowChoice(new ModalChoiceOptions { Text = Text, Options = ["OK"], CanCancel = true }, _log);
    }

    private void Remember()
    {
        try
        {
            File.WriteAllText(_noticeFile, _build.ToString());
        }
        catch (Exception ex)
        {
            Logger.Warning($"Could not save {NoticeFile}, so the modal will show again next time: {ex.Message}");
        }
    }

    private void Release()
    {
        Logger.Debug($"Unsupported game build: the logos play now {SinceStart()}.");
        RestoreLayers();
        _isDone = true;
    }

    /// <summary>Uncovers the fader layers above the dialogs, and remembers which were black.</summary>
    private void ClearTopLayers()
    {
        var fader = *(nint*)_fader;
        if (fader == 0)
        {
            return;
        }

        for (var layer = FirstTopLayer; layer <= LastTopLayer; layer++)
        {
            if (!IsClear(fader, layer))
            {
                _clearedLayers.Add(layer);
                Call(fader, VtSetClear, layer);
            }
        }
    }

    /// <summary>Back to black, so the logos fade in from there as usual.</summary>
    private void RestoreLayers()
    {
        var fader = *(nint*)_fader;
        if (fader != 0)
        {
            foreach (var layer in _clearedLayers)
            {
                Call(fader, VtSetBlack, layer);
            }
        }

        _clearedLayers.Clear();
    }

    private static bool IsClear(nint fader, int layer) =>
        *(byte*)(fader + FaderLayers + layer * FaderLayerSize + FaderLayerIsClear) != 0;

    private static void Call(nint fader, int slot, int layer) =>
        ((delegate* unmanaged<nint, int, void>)(*(nint**)fader)[slot / 8])(fader, layer);
}
