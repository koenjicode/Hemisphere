using Hemisphere.Host.Framework;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Internal;

/// <summary>
/// Shows a modal before the starting logos. For now a test text on every start, which closes by itself; later the place for warnings about game
/// updates and broken plugins.
/// <para>
/// The logos are a scene (LogoScene) that starts its work on its first update, so skipping that update
/// (<see cref="GameFlowHooks.HoldScene"/>) keeps it from starting. Meanwhile the modal opens once the game has its texts, and
/// the scene runs as usual after it closes. If anything is missing or takes too long, the logos just play.
/// </para>
/// </summary>
internal sealed unsafe class StartupModal
{
    private const uint LogoScene = 0x5C0F39D1;

    // The game's fader has four full screen layers. LogoScene fades in layer 1, which is above the game's dialogs, once its
    // movie is ready. Layer 0 is behind all widgets, so it can stay black behind the modal.
    private const int FirstTopLayer = 1;
    private const int LastTopLayer = 2;
    private const int FaderLayers = 0x28;
    private const int FaderLayerSize = 0x28;
    private const int FaderLayerIsClear = 0x14; // byte: 0 black, 1 clear (or on the way there)
    private const int VtSetBlack = 0x28;        // void (fader, int layer): at once
    private const int VtSetClear = 0x58;        // void (fader, int layer): at once

    private const int ReleaseDelayTicks = 10; // so a press while the modal closes doesn't skip the logos
    private static readonly TimeSpan TestWait = TimeSpan.FromSeconds(5); // stands in for real work
    private static readonly TimeSpan TextTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(30);

    private readonly ModalHooks _modal;
    private readonly nint _fader; // address of the fader pointer variable
    private readonly PluginLog _log = new("Hemisphere");
    private volatile bool _isHolding;
    private volatile bool _isDone;
    private bool _isHoldLogged;
    private long _heldSince;
    private long _openedAt;
    private Task? _shown;
    private int _releaseIn;
    private readonly List<int> _clearedLayers = [];

    private StartupModal(ModalHooks modal, nint fader)
    {
        _modal = modal;
        _fader = fader;
    }

    public static void Install(ModalHooks modal, GameFlowHooks flow, Framework.Framework framework, GameAddresses addresses)
    {
        if (!modal.IsInstalled || !flow.IsInstalled || !GameLanguageSwitch.IsInstalled
            || !addresses.TryGet(GameAddress.ScreenFader, out var fader))
        {
            Logger.Warning("No modal before the logos: something it needs is missing on this game version.");
            return;
        }

        var startup = new StartupModal(modal, fader);
        flow.HoldScene = startup.Hold;
        framework.Update += _ => startup.Update();
    }

    /// <summary>Whether the scene must not run this frame. Called inside the game's sequence update, so it only sets flags.</summary>
    private bool Hold(uint scene)
    {
        if (_isDone || scene != LogoScene)
        {
            return false;
        }

        _isHolding = true;
        return true;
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
            Logger.Error("The modal before the logos failed; the logos play now.", ex);
            _isDone = true;
        }
    }

    private void Advance()
    {
        if (!_isHoldLogged)
        {
            _isHoldLogged = true;
            _heldSince = Environment.TickCount64;
            Logger.Info("Startup modal: holding the logos.");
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
                Logger.Warning("Startup modal: the game's texts did not load in time; not shown.");
                Release();
            }

            return;
        }

        if (_shown.IsCompleted)
        {
            Logger.Info(_shown.IsCompletedSuccessfully
                ? $"Startup modal: closed after {Environment.TickCount64 - _openedAt} ms."
                : $"Startup modal: could not open ({_shown.Exception?.GetBaseException().Message}).");
            _releaseIn = ReleaseDelayTicks;
        }
        else if (Environment.TickCount64 - _openedAt > CloseTimeout.TotalMilliseconds)
        {
            Logger.Warning("Startup modal: did not close in time; the logos play now.");
            Release();
        }
    }

    private void Open()
    {
        ClearTopLayers();
        _openedAt = Environment.TickCount64;
        _shown = _modal.ShowUntil("Hemisphere test modal.\nThis closes by itself in 5 seconds.", Task.Delay(TestWait), _log);
        Logger.Info("Startup modal: opening.");
    }

    private void Release()
    {
        RestoreLayers();
        _isDone = true;
        Logger.Info("Startup modal: the logos play now.");
    }

    /// <summary>Uncovers the fader layers above the dialogs, and remembers which were black.</summary>
    private void ClearTopLayers()
    {
        var fader = *(nint*)_fader;
        if (fader == 0)
        {
            Logger.Info("Startup modal: the game has no fader yet.");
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

        Logger.Info($"Startup modal: black fader layers uncovered: {(_clearedLayers.Count == 0 ? "none" : string.Join(", ", _clearedLayers))}.");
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
