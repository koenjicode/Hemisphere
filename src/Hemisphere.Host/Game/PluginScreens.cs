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
/// From the main menu (<see cref="MainMenuFade"/>), the navigation bar goes out too: it comes in again with the widget's
/// entrance, and goes out once more after the widget, before the menu comes back with it.
/// Runs on the engine tick, one step per frame.
/// </summary>
internal sealed class PluginScreens(
    Framework framework, GameOverlay overlay, ModalHooks modals, PadReader pad, NavBarHooks navBar, WidgetStore widgets,
    MainMenuFade mainMenu, Func<GameScreen> currentScreen, Func<nint> optionsPageWidget)
{
    private const int FadeTimeoutTicks = 90;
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
            else if (currentScreen() == GameScreen.MainMenu)
            {
                mainMenu.FadeDescription(false); // while the widget loads; the rest of the menu stays
                caller = new Caller(() =>
                {
                    mainMenu.FadeDescription(true);
                    return Task.CompletedTask;
                });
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
                await mainMenu.HideNavBar(); // also before the pop, which then brings the old buttons back hidden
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
    /// an Options page (or a plugin page) plays its frame out, the main menu goes as for the game's own screens, the battle
    /// pause menu plays its window out. The Practice menu is hidden by <see cref="GameOverlay"/> for anything shown over it;
    /// this only waits for it.
    /// </summary>
    /// <returns>The hidden menu; null when there is nothing to bring back.</returns>
    private async Task<Caller?> HideCaller()
    {
        var page = FindOptionsPage();
        if (modals.HideMenu?.Invoke() is { } showPage)
        {
            Logger.Info("Screens: hiding the Options page.");
            await WaitForMenu(() => page is { } shown && widgets.IsAnimating(shown));
            return new Caller(() =>
            {
                showPage();
                return Task.CompletedTask;
            });
        }

        if (currentScreen() == GameScreen.MainMenu)
        {
            return new Caller(mainMenu.Show, HidNavBar: await mainMenu.Hide());
        }

        if (widgets.FindShown("WBP_UI_Pause") is { } pause)
        {
            Logger.Info("Screens: hiding the pause menu.");
            pause.Call("WindowOut");
            await WaitForMenu(() => widgets.IsAlive(pause) && !pause.CallBool("HasWindowAnimIOFinished", false));
            return new Caller(async () =>
            {
                if (widgets.IsAlive(pause))
                {
                    pause.Call("WindowIn");
                    await WaitForMenu(() => widgets.IsAlive(pause) && !pause.CallBool("HasWindowAnimIOFinished", true));
                }
            });
        }

        if (widgets.FindShown("WBP_UI_PracticeMenu") is { } practice)
        {
            await WaitForMenu(() => widgets.IsAlive(practice) && practice.CallBool("IsPlayAnimOut"));
        }

        return null;
    }

    private Task WaitForMenu(Func<bool> isBusy) => framework.WaitWhile(isBusy, FadeTimeoutTicks, "the menu's animation");

    private unsafe WidgetStore.Ref? FindOptionsPage()
    {
        var page = optionsPageWidget();
        return page == 0 ? null : WidgetStore.ToRef((UObject*)page);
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
