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
/// From the main menu, the order is the one of the game's own screens (Play Data, +5F67820): the menu, description bar and
/// navigation bar go out together; the navigation bar comes in with the widget's entrance; on the way back the widget goes,
/// then the navigation bar, then the menu and navigation bar come in together, and the description bar last.
/// Runs on the engine tick, one step per frame.
/// </summary>
internal sealed class PluginScreens(
    Framework framework, GameOverlay overlay, ModalHooks modals, PadReader pad, NavBarHooks navBar, WidgetStore widgets,
    MainMenuScene scene, Func<GameScreen> currentScreen, Func<nint> optionsPageWidget)
{
    private const int FadeTimeoutTicks = 90;
    private const int GameFadeTicks = 30; // how long the game itself waits for its fade when it leaves the main menu (+5F18B70)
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
        Caller? caller = null;
        nint widget = 0;
        var objectIndex = 0;
        Context<TResult>? context = null;
        try
        {
            if (screen.Transition == MenuTransition.Wipe)
            {
                caller = await HideCaller(); // the menu goes first, as the game's own sub screens do
            }

            (widget, objectIndex) = Create(path, screen.ZOrder);
            var shown = screen.NavBarPreset is { } preset ? navBar.PushPreset(preset) : navBar.PushPreset(PageNavBarPreset);
            if (caller is { HidNavBar: true })
            {
                navBar.SetVisible(true); // fades in while the widget plays its entrance
            }

            context = new Context<TResult>(framework, pad, navBar, wrap(widget), shown,
                () => session.CanGoOn && IsAlive(widget, objectIndex), function => HasFunction(widget, function), cancellation);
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
                var what = nameof(screen.OnUpdate);
                try
                {
                    if (context.IsPressed(context.Back))
                    {
                        what = nameof(screen.OnBack);
                        screen.OnBack(context);
                    }
                    else if (context.IsPressed(context.Decide))
                    {
                        what = nameof(screen.OnDecide);
                        screen.OnDecide(context);
                    }

                    if (!context.IsClosing)
                    {
                        what = nameof(screen.OnUpdate);
                        screen.OnUpdate(context);
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"{name}.{what} threw, so the screen closes.", ex);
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

            if (caller is { HidNavBar: true } && session.IsOnScreen)
            {
                await FadeOutNavBar(); // also before the pop, which then brings the old buttons back hidden
            }

            if (context is { HasNavBar: true } && session.IsOnScreen)
            {
                navBar.PopPreset();
            }

            if (caller is not null)
            {
                try
                {
                    await caller.Restore(); // the menu comes back once the screen is gone, before it gets the pad again
                }
                catch (Exception ex)
                {
                    Logger.Error("Screens: showing the menu again failed.", ex);
                }
            }
        }
    }

    /// <summary>
    /// Fades out the menu that opened the screen and waits for it, with the calls the game makes for its own sub screens:
    /// an Options page (or a plugin page) plays its frame out, the main menu its out animation, the battle pause menu its
    /// window out. The Practice menu is hidden by <see cref="GameOverlay"/> for anything shown over it; this only waits for it.
    /// </summary>
    /// <returns>The hidden menu; null when there is nothing to bring back.</returns>
    private async Task<Caller?> HideCaller()
    {
        var page = optionsPageWidget();
        if (modals.HideMenu?.Invoke() is { } showPage)
        {
            Logger.Info("Screens: hiding the Options page.");
            await WaitWhile(() => IsAnimating(page));
            return new Caller(() =>
            {
                showPage();
                return Task.CompletedTask;
            });
        }

        if (currentScreen() == GameScreen.MainMenu)
        {
            // As when the game leaves the main menu for a mode: the stage's wipe covers the 3D scene while the menu widget,
            // the description bar and the button help play out. An entry that wiped already started the wipe: the screen
            // takes it over rather than playing it again.
            var owner = new object();
            var took = scene.TakeOver(owner);
            var covered = took || scene.Cover(owner);
            var menu = FindShown("WBP_UI_MainMenu");
            var uiHidden = scene.IsUiHidden || scene.HideUi(menu?.Address ?? 0);
            Logger.Info($"Screens: hiding the main menu ({(took ? "its entry's wipe" : covered ? "a new wipe" : "no wipe")}, " +
                $"{(uiHidden ? "UI faded" : "UI not faded")}).");
            if (!uiHidden && menu is { } shown)
            {
                Call(shown, "PlayOutAnimation"); // no controller: at least the menu widget goes
            }

            var gameWait = framework.DelayTicks(GameFadeTicks, CancellationToken.None); // the next screen never comes sooner
            var navBarOut = uiHidden ? FadeOutNavBar() : Task.CompletedTask; // together with the menu

            if (menu is { } leaving)
            {
                await WaitWhile(() => IsAnimating(leaving.Address));
            }

            scene.HoldHidden(); // right when the animation ends: the menu would show again while the wipe goes on
            if (covered)
            {
                await scene.WaitCovered();
            }

            await navBarOut;
            await gameWait;
            return new Caller(async () =>
            {
                if (covered && scene.Owner == owner)
                {
                    await scene.Uncover(); // the UI comes back with the focus
                }
                else if (uiHidden)
                {
                    await scene.ShowUi();
                }

                if (!uiHidden && menu is { } back && widgets.IsAlive(back))
                {
                    Call(back, "PlayInAnimation");
                    await WaitWhile(() => widgets.IsAlive(back) && CallBool(back, "OnIsPlayingInAnimation"));
                }
            }, HidNavBar: uiHidden);
        }

        if (FindShown("WBP_UI_Pause") is { } pause)
        {
            Logger.Info("Screens: hiding the pause menu.");
            Call(pause, "WindowOut");
            await WaitWhile(() => widgets.IsAlive(pause) && !CallBool(pause, "HasWindowAnimIOFinished", false));
            return new Caller(async () =>
            {
                if (widgets.IsAlive(pause))
                {
                    Call(pause, "WindowIn");
                    await WaitWhile(() => widgets.IsAlive(pause) && !CallBool(pause, "HasWindowAnimIOFinished", true));
                }
            });
        }

        if (FindShown("WBP_UI_PracticeMenu") is { } practice)
        {
            await WaitWhile(() => widgets.IsAlive(practice) && CallBool(practice, "IsPlayAnimOut"));
        }

        return null;
    }

    /// <summary>Fades the navigation bar out and waits for it: until its animation ends, or as long as the game waits when
    /// no animation shows on the widget itself. Doesn't throw.</summary>
    private async Task FadeOutNavBar()
    {
        try
        {
            if (!navBar.SetVisible(false))
            {
                return; // it wasn't on screen
            }

            var wasAnimating = false;
            for (var i = 0; i < FadeTimeoutTicks; i++)
            {
                await framework.DelayTicks(1, CancellationToken.None);
                if (navBar.IsAnimating())
                {
                    wasAnimating = true;
                }
                else if (wasAnimating || i >= GameFadeTicks)
                {
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warning($"Screens: fading the navigation bar out failed: {ex.Message}");
        }
    }

    /// <summary>Waits a frame at a time while <paramref name="isBusy"/> is true, for at most
    /// <see cref="FadeTimeoutTicks"/> frames. An exception from it ends the wait.</summary>
    private async Task WaitWhile(Func<bool> isBusy)
    {
        for (var i = 0; i < FadeTimeoutTicks; i++)
        {
            await framework.DelayTicks(1, CancellationToken.None);
            try
            {
                if (!isBusy())
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                Logger.Warning($"Screens: stopped waiting for the menu's animation: {ex.Message}");
                return;
            }
        }

        Logger.Warning($"Screens: the menu's animation did not end after {FadeTimeoutTicks} frames.");
    }

    /// <summary>The widget with this name that is on screen and visible, if any.</summary>
    private unsafe WidgetStore.Ref? FindShown(string name)
    {
        try
        {
            widgets.CheckUsable();
            foreach (var found in widgets.Find(name))
            {
                if (widgets.CallBool(found.Object, "IsInViewport") && widgets.GetVisibility(found) is not
                    (WidgetVisibility.Collapsed or WidgetVisibility.Hidden))
                {
                    return found;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warning($"Screens: looking for {name} failed: {ex.Message}");
        }

        return null;
    }

    private unsafe bool IsAnimating(nint widget)
    {
        if (widget == 0)
        {
            return false;
        }

        var found = WidgetStore.ToRef((PolarisStructs.Unreal.CoreUObject.UObject*)widget);
        return widgets.IsAlive(found) && CallBool(found, "IsAnyAnimationPlaying");
    }

    private static unsafe void Call(WidgetStore.Ref widget, string function) => UnrealReflection.Call(widget.Object, function, [], null);

    private static unsafe bool CallBool(WidgetStore.Ref widget, string function, params object?[] arguments) =>
        (bool)UnrealReflection.Call(widget.Object, function, arguments, typeof(bool))!;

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

    private static unsafe bool HasFunction(nint widget, string function) => ((UObject*)widget)->FindFunction(function) != null;

    private static unsafe void Remove(nint widget) => WidgetHost.Remove((UObject*)widget);

    /// <summary>The menu that opened a screen, once it is hidden.</summary>
    /// <param name="Restore">Fades it back in and waits for it.</param>
    /// <param name="HidNavBar">The navigation bar went out with it and comes back with it.</param>
    private sealed record Caller(Func<Task> Restore, bool HidNavBar = false);

    private sealed class Context<TResult>(
        Framework framework, PadReader pad, NavBarHooks navBar, IWidget widget, bool hasNavBar, Func<bool> canGoOn,
        Func<string, bool> hasFunction, CancellationToken cancellation) : ScreenContext<TResult>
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

        /// <summary>Whether the screen shows its own buttons, so the ones before have to be put back.</summary>
        public bool HasNavBar { get; private set; } = hasNavBar;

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
            if (HasNavBar)
            {
                navBar.ShowPreset(preset); // one push per screen: a pop in between would show the bar for a moment
            }
            else
            {
                HasNavBar = navBar.PushPreset(preset);
            }
        }

        public override async Task<bool> PlayAnimation(string function, int maxFrames = 180)
        {
            ArgumentException.ThrowIfNullOrEmpty(function);
            if (!Check() || !hasFunction(function))
            {
                return false;
            }

            Widget.Call(function);
            await framework.DelayTicks(1, CancellationToken.None);
            return await WaitUntil(() => !Widget.Call<bool>("IsAnyAnimationPlaying"), maxFrames);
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
