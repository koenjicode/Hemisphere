using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Host-wide side of <see cref="IWidgets.Show{TResult}"/>: runs a <see cref="PluginScreen{TResult}"/> the way the game runs
/// its own sub screens (+5F12710): hide the menu that asked and hold it still, create the widget, drive it every frame until
/// it closes, then take it away and give the menu back its buttons. Built on <see cref="GameOverlay"/>, which holds the menu,
/// keeps it to one at a time and hides the Practice menu.
/// Runs on the engine tick, one step per frame.
/// </summary>
internal sealed class PluginScreens(Framework framework, GameOverlay overlay, ModalHooks modals, PadReader pad, NavBarHooks navBar)
{
    private const uint PageNavBarPreset = unchecked((uint)-295881789); // what Hemisphere's Options pages show: Back, Decide

    /// <summary>Shows a screen. <paramref name="wrap"/> makes the plugin's <see cref="IWidget"/> for the created widget.</summary>
    public Task<TResult?> Show<TResult>(PluginScreen<TResult> screen, Func<nint, IWidget> wrap, IPluginLog log,
        CancellationToken cancellation)
    {
        if (!WidgetHost.IsAvailable || !pad.IsInstalled)
        {
            throw new InvalidOperationException("Plugin screens are not available on this game version.");
        }

        var path = screen.WidgetClass;
        ArgumentException.ThrowIfNullOrEmpty(path, nameof(screen.WidgetClass));
        return overlay.Show(session => Run(screen, path, wrap, log, session, cancellation), cancellation);
    }

    private async Task<TResult?> Run<TResult>(PluginScreen<TResult> screen, string path, Func<nint, IWidget> wrap,
        IPluginLog log, GameOverlay.Session session, CancellationToken cancellation)
    {
        var name = screen.GetType().Name;
        Action? restore = null;
        nint widget = 0;
        var objectIndex = 0;
        Context<TResult>? context = null;
        try
        {
            if (screen.HideCaller)
            {
                restore = modals.HideMenu?.Invoke(); // the Options page on top; the Practice menu hides itself for any overlay
            }

            (widget, objectIndex) = Create(path, screen.ZOrder);
            var shown = screen.NavBarPreset is { } preset ? navBar.PushPreset(preset) : navBar.PushPreset(PageNavBarPreset);
            context = new Context<TResult>(framework, pad, navBar, wrap(widget), shown ? 1 : 0,
                () => session.CanGoOn && IsAlive(widget, objectIndex), cancellation);
            Logger.Info($"Screens: opened {name} ({path}).");

            if (!await Step(() => screen.OnOpenAsync(context), context, log, name, nameof(screen.OnOpenAsync)))
            {
                return default;
            }

            while (!context.IsClosing)
            {
                await framework.DelayTicks(1, CancellationToken.None);
                if (!context.Check())
                {
                    Logger.Info($"Screens: {name} ended with its screen.");
                    return default;
                }

                context.Input = pad.Current;
                try
                {
                    screen.OnUpdate(context);
                }
                catch (Exception ex)
                {
                    log.Error($"{name}.{nameof(screen.OnUpdate)} threw, so the screen closes.", ex);
                    context.Close();
                }
            }

            context.Input = default;
            await Step(() => screen.OnCloseAsync(context), context, log, name, nameof(screen.OnCloseAsync));
            Logger.Info($"Screens: closed {name}.");
            return context.Result;
        }
        finally
        {
            context?.End();
            if (widget != 0 && IsAlive(widget, objectIndex))
            {
                Remove(widget);
            }

            for (var i = context?.NavBarPushes ?? 0; i > 0 && session.IsOnScreen; i--)
            {
                navBar.PopPreset();
            }

            try
            {
                restore?.Invoke();
            }
            catch (Exception ex)
            {
                Logger.Error("Screens: showing the menu again failed.", ex);
            }
        }
    }

    /// <summary>Runs one of the screen's async calls. False when the screen has to end at once.</summary>
    private static async Task<bool> Step<TResult>(Func<Task> call, Context<TResult> context, IPluginLog log, string name, string what)
    {
        try
        {
            await call();
        }
        catch (OperationCanceledException) when (context.Ending.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            log.Error($"{name}.{what} threw.", ex);
            context.Close();
        }

        return context.Check();
    }

    private static unsafe (nint Widget, int Index) Create(string path, int zOrder)
    {
        var type = WidgetHost.LoadClass(path);
        if (type == null)
        {
            throw new InvalidOperationException($"The widget class '{path}' was not found.");
        }

        var widget = WidgetHost.Create(type, zOrder);
        return ((nint)widget, widget->InternalIndex);
    }

    private static unsafe bool IsAlive(nint widget, int index) => WidgetHost.IsAlive((UObject*)widget, index);

    private static unsafe void Remove(nint widget) => WidgetHost.Remove((UObject*)widget);

    private sealed class Context<TResult>(
        Framework framework, PadReader pad, NavBarHooks navBar, IWidget widget, int navBarPushes, Func<bool> canGoOn,
        CancellationToken cancellation) : ScreenContext<TResult>
    {
        private readonly CancellationTokenSource _ending = CancellationTokenSource.CreateLinkedTokenSource(cancellation);

        public override IWidget Widget { get; } = widget;

        public override PadInput Pad => Input;

        public PadInput Input { get; set; }

        public override PadButtons Decide => pad.Decide;

        public override PadButtons Back => pad.Decide == PadButtons.FaceRight ? PadButtons.FaceBottom : PadButtons.FaceRight;

        public override bool IsClosing => _isClosing;

        public override CancellationToken Ending => _ending.Token;

        public TResult? Result { get; private set; }

        public int NavBarPushes { get; private set; } = navBarPushes;

        private bool _isClosing;

        /// <summary>False, and <see cref="Ending"/> cancelled, once the screen has to end at once.</summary>
        public bool Check()
        {
            if (_ending.IsCancellationRequested)
            {
                return false;
            }

            if (canGoOn())
            {
                return true;
            }

            _ending.Cancel();
            return false;
        }

        public void End()
        {
            _ending.Cancel();
            _ending.Dispose();
        }

        public override void Close(TResult? result = default)
        {
            if (!_isClosing)
            {
                _isClosing = true;
                Result = result;
            }
        }

        public override void PlaySound(MenuSound sound) => MusicPlayer.PlaySoundEffect((int)sound);

        public override void ShowNavBar(string preset)
        {
            ArgumentException.ThrowIfNullOrEmpty(preset);
            if (navBar.PushPreset(preset))
            {
                NavBarPushes++;
            }
        }

        public override Task NextFrame() => framework.DelayTicks(1, CancellationToken.None);

        public override async Task<bool> WaitUntil(Func<bool> isDone, int maxFrames = 180)
        {
            ArgumentNullException.ThrowIfNull(isDone);
            for (var i = 0; i < maxFrames; i++)
            {
                if (!Check())
                {
                    return false;
                }

                if (isDone())
                {
                    return true;
                }

                await framework.DelayTicks(1, CancellationToken.None);
            }

            return Check() && isDone();
        }
    }
}
