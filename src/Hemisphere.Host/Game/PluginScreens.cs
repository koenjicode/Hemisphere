using Hemisphere.Data;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;
using Hemisphere.UI;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>A screen of Hemisphere's own that plugins' screens can be shown from, such as the plugin list.</summary>
internal interface IHostScreen;

/// <summary>
/// Host-wide side of <see cref="IWidgets.Show{TResult}"/>: runs a <see cref="PluginScreen{TResult}"/> the way the game runs
/// its own sub screens (+5F12710): hide the menu that asked and hold it still, create the widget, drive it every frame until
/// it closes, then take it away and give the menu back its buttons. Built on <see cref="GameOverlay"/>, which holds the menu,
/// keeps it to one at a time and hides the Practice menu.
/// From the main menu (<see cref="MainMenuFade"/>), the navigation bar goes out too: it comes in again with the widget's
/// entrance, and goes out once more after the widget, before the menu comes back with it.
/// A screen can show another one of the same plugin: it is hidden and paused then, and the menu stays away until the first
/// one closes. That is no stack to manage: each screen only knows the one it came from.
/// Runs on the engine tick, one step per frame.
/// </summary>
internal sealed class PluginScreens(
    Framework framework, GameOverlay overlay, ModalHooks modals, PadReader pad, NavBarHooks navBar, WidgetStore widgets,
    MainMenuFade mainMenu, Func<GameScreen> currentScreen, Func<nint> optionsPageWidget,
    Func<bool> isOptionsEntryScreen)
{
    private const int FadeTimeoutTicks = 90;
    private const int ReleaseTicks = 2; // so the press that closed a modal or another screen doesn't reach the screen
    private const int EndTimeoutTicks = 300;
    private const int HiddenVisibility = 2; // ESlateVisibility::Hidden

    private OpenScreen? _top; // the screen the player is in, once its widget is there

    /// <summary>Shows a screen, on top of the menu that asked or in place of the plugin's screen that is open.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="owner">The plugin's side, to keep one plugin from opening screens from another's. Any plugin can from an
    /// <see cref="IHostScreen"/>.</param>
    /// <param name="wrap">Makes the plugin's <see cref="IWidget"/> for the created widget.</param>
    /// <param name="log">The plugin's log.</param>
    /// <param name="cancellation">Ends the screen at once.</param>
    public Task<TResult?> Show<TResult>(PluginScreen<TResult> screen, object owner, Func<nint, IWidget> wrap, IPluginLog log,
        CancellationToken cancellation)
    {
        if (!WidgetHost.IsAvailable || !pad.IsInstalled)
        {
            throw new InvalidOperationException("Plugin screens are not available on this game version.");
        }

        var path = screen.WidgetClass;
        ArgumentException.ThrowIfNullOrEmpty(path, nameof(screen.WidgetClass));
        if (_top is not { } previous || (previous.Owner != owner && previous.Screen is not IHostScreen))
        {
            return overlay.Show(session => Run(screen, path, owner, wrap, log, session, null, cancellation), cancellation);
        }

        if (previous.IsCovered || previous.IsClosing())
        {
            throw new InvalidOperationException($"{previous.Screen.GetType().Name} is closing or already shows another screen.");
        }

        var task = framework.Run(async () =>
        {
            await framework.DelayTicks(1, CancellationToken.None); // out of the call that asked
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(previous.Ending, cancellation);
            return await Run(screen, path, owner, wrap, log, previous.Session, previous, ending.Token);
        }, CancellationToken.None);
        previous.Next = task;
        return task;
    }

    /// <summary>Hides the open <see cref="IHostScreen"/> while something that is no plugin screen takes its place, an Options
    /// page, and brings it back afterwards.</summary>
    /// <param name="show">Shows it, and has taken it away when its task completes. It gets what to call once it is on screen and
    /// when it starts to go, for the description under it, and a token that is cancelled when it has to go at once.</param>
    public Task Leave(Func<Action, Action, CancellationToken, Task> show)
    {
        if (_top is not { Screen: IHostScreen } previous || previous.IsCovered || previous.IsClosing())
        {
            throw new InvalidOperationException("There is no screen of Hemisphere's to open this from.");
        }

        var ending = previous.Ending;
        var task = framework.Run(async () =>
        {
            await framework.DelayTicks(1, CancellationToken.None); // out of the call that asked
            var caller = await HidePrevious(previous);
            var hasDescription = false;
            try
            {
                if (!ending.IsCancellationRequested)
                {
                    navBar.SetVisible(false); // the page brings it in
                    await show(() => ShowDescription(true), () => ShowDescription(false), ending);
                }
            }
            finally
            {
                if (!ending.IsCancellationRequested)
                {
                    ShowDescription(false);
                    navBar.ShowConfirmAndBack(); // in this screen's own push
                    navBar.SetVisible(true);
                }

                await caller.Restore();
            }

            return true;

            void ShowDescription(bool isShown)
            {
                if (hasDescription != isShown)
                {
                    hasDescription = isShown;
                    mainMenu.FadeDescriptionBar(isShown);
                }
            }
        }, CancellationToken.None);
        previous.Next = task;
        return task;
    }

    private async Task<TResult?> Run<TResult>(PluginScreen<TResult> screen, string path, object owner, Func<nint, IWidget> wrap,
        IPluginLog log, GameOverlay.Session session, OpenScreen? previous, CancellationToken cancellation)
    {
        var name = screen.GetType().Name;
        Caller? caller = null;
        nint widget = 0;
        var objectIndex = 0;
        Context<TResult>? context = null;
        OpenScreen? open = null;
        try
        {
            if (previous is not null)
            {
                if (screen.Transition == MenuTransition.Wipe)
                {
                    caller = await HidePrevious(previous);
                }
            }
            else if (screen.Transition == MenuTransition.Wipe)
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

            var zOrder = Math.Max(screen.ZOrder, previous is null ? int.MinValue : previous.ZOrder + 1);
            (widget, objectIndex) = Create(path, zOrder);
            var shown = screen.NavBarPreset is { } preset ? navBar.PushPreset(preset) : navBar.PushConfirmAndBack();
            if (caller is { HidNavBar: true } or { IsNavBarGone: true })
            {
                navBar.SetVisible(true); // fades in while the widget plays its entrance
            }

            context = new Context<TResult>(framework, modals, pad, navBar, screen, previous?.Screen, widget, wrap(widget), shown,
                () => session.CanGoOn && IsAlive(widget, objectIndex), cancellation);
            open = new OpenScreen(screen, owner, session, context.Widget, zOrder, () => context.IsClosing,
                (name, isReversed) => isReversed ? context.PlayAnimationReversed(name) : context.PlayAnimation(name), context.Ending);
            _top = open;
            Logger.Info($"Screens: opened {name} ({path}){(previous is null ? "" : $" from {previous.Screen.GetType().Name}")}.");

            if (!await Step(() => screen.OnOpenAsync(context), context, log, name, nameof(screen.OnOpenAsync)))
            {
                return default;
            }

            var held = 0;
            while (!context.IsClosing || open.IsCovered)
            {
                await framework.DelayTicks(1, CancellationToken.None);
                if (!context.Check())
                {
                    Logger.Info($"Screens: {name} ended with its screen.");
                    return default;
                }

                if (open.IsCovered)
                {
                    context.Input = default;
                    held = ReleaseTicks;
                    continue; // hidden, or under the other screen
                }

                // A modal takes the buttons, as in the game's own menus.
                held = modals.IsAnyOpen ? ReleaseTicks + 1 : held;
                context.Input = held > 0 ? default : pad.Current;
                var isMouseBack = held <= 0 && pad.IsMouseBack;
                held = Math.Max(0, held - 1);
                var what = nameof(screen.OnUpdate);
                try
                {
                    if (isMouseBack || context.IsPressed(context.Back))
                    {
                        what = context.HasLevels ? nameof(screen.OnBack) : nameof(screen.OnExit);
                        context.GoBack();
                    }
                    else if (context.IsPressed(context.Decide))
                    {
                        what = nameof(screen.OnDecide);
                        screen.OnDecide(context);
                    }

                    if (!context.IsClosing && !open.IsCovered)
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
            if (open is { IsCovered: true })
            {
                // The other screen ends with this one: its widget goes first.
                await framework.WaitWhile(() => open.IsCovered, EndTimeoutTicks, "the screen on top to end");
            }

            if (open is not null && _top == open)
            {
                _top = previous;
            }

            if (session.IsOnScreen)
            {
                context?.PopLevels(); // before the bar goes out: they would bring it back visible
            }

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
        if (isOptionsEntryScreen())
        {
            // The game has taken the Options list out already, with the navigation bar, and makes a new one when the screen is
            // gone. Only its description is still there.
            mainMenu.FadeDescriptionBar(false);
            return new Caller(() =>
            {
                mainMenu.FadeDescriptionBar(true);
                return Task.CompletedTask;
            }, IsNavBarGone: true);
        }

        var page = FindOptionsPage();
        if (modals.HideMenu?.Invoke() is { } showPage)
        {
            Logger.Info("Screens: hiding the Options page.");
            mainMenu.FadeDescriptionBar(false); // the game's own Options screens take it along too
            await WaitForMenu(() => page is { } shown && widgets.IsAnimating(shown));
            return new Caller(() =>
            {
                showPage();
                if (FindOptionsPage() is not null)
                {
                    mainMenu.FadeDescriptionBar(true);
                }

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
            mainMenu.FadeDescriptionBar(false); // the game's own screens take it along too
            await WaitForMenu(() => widgets.IsAlive(practice) && practice.CallBool("IsPlayAnimOut"));

            // PracticeMenuHooks brings the menu back when the screens are gone, and the menu then sets its description again.
            return new Caller(() =>
            {
                if (widgets.IsAlive(practice))
                {
                    mainMenu.FadeDescriptionBar(true);
                }

                return Task.CompletedTask;
            }, IsNavBarGone: true);
        }

        return null;
    }

    /// <summary>Hides the screen another one was shown from. It plays its closing animation only when it has an opening one to
    /// come back with; it would stay faded out otherwise.</summary>
    private async Task<Caller> HidePrevious(OpenScreen previous)
    {
        var isReversed = previous.Screen.ClosesInReverse;
        var opening = previous.Screen.OpenAnimation;
        var closing = isReversed ? opening : previous.Screen.CloseAnimation;
        if (!string.IsNullOrEmpty(opening) && !string.IsNullOrEmpty(closing))
        {
            await previous.Play(closing, isReversed);
        }

        var visibility = previous.Widget.IsValid ? previous.Widget.Call<int>("GetVisibility") : 0;
        previous.Widget.Call("SetVisibility", HiddenVisibility);
        return new Caller(async () =>
        {
            if (previous.Ending.IsCancellationRequested || !previous.Session.CanGoOn || !previous.Widget.IsValid)
            {
                return;
            }

            previous.Widget.Call("SetVisibility", visibility);
            if (!string.IsNullOrEmpty(opening))
            {
                await previous.Play(opening, false);
            }
        });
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

    private static unsafe void Remove(nint widget) => WidgetHost.Remove((UObject*)widget);

    /// <summary>The menu that opened a screen, once it is hidden.</summary>
    /// <param name="Restore">Fades it back in and waits for it.</param>
    /// <param name="HidNavBar">The navigation bar went out with it and comes back with it.</param>
    /// <param name="IsNavBarGone">The navigation bar can be out already, so the screen has to show it. Going back to the
    /// buttons from before takes it out again.</param>
    private sealed record Caller(Func<Task> Restore, bool HidNavBar = false, bool IsNavBarGone = false);

    /// <summary>A screen whose widget is there, for the one it may show.</summary>
    private sealed record OpenScreen(PluginScreen Screen, object Owner, GameOverlay.Session Session, IWidget Widget, int ZOrder,
        Func<bool> IsClosing, Func<string, bool, Task> Play, CancellationToken Ending)
    {
        /// <summary>The last screen shown from this one.</summary>
        public Task? Next { get; set; }

        /// <summary>Whether that screen is still there, or on its way in or out.</summary>
        public bool IsCovered => Next is { IsCompleted: false };
    }

    private sealed class Context<TResult>(
        Framework framework, ModalHooks modals, PadReader pad, NavBarHooks navBar, PluginScreen<TResult> screen,
        PluginScreen? previous, nint address, IWidget widget, bool hasNavBar, Func<bool> canGoOn,
        CancellationToken cancellation) : ScreenContext<TResult>
    {
        private readonly Stack<(Action Close, bool HasNavBar)> _levels = [];
        private bool _isExiting;

        private readonly CancellationTokenSource _ending = CancellationTokenSource.CreateLinkedTokenSource(cancellation);

        public override IWidget Widget { get; } = widget;

        public override PadInput Pad => Input;

        public PadInput Input { get; set; }

        public override PadButtons Decide => pad.Decide;

        public override PadButtons Back => pad.Decide == PadButtons.FaceRight ? PadButtons.FaceBottom : PadButtons.FaceRight;

        public override PluginScreen? Previous { get; } = previous;

        public override int Depth => _levels.Count + (modals.IsAnyOpen ? 1 : 0);

        public bool HasLevels => _levels.Count != 0;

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

        public override void PushLevel(Action open, Action close, string? navBarPreset = null)
        {
            ArgumentNullException.ThrowIfNull(open);
            ArgumentNullException.ThrowIfNull(close);
            if (_isClosing || !Check())
            {
                return;
            }

            // Also without a preset: the level may show one later, and going back has to undo that.
            var hasNavBar = navBar.Push();
            try
            {
                if (hasNavBar && !string.IsNullOrEmpty(navBarPreset))
                {
                    navBar.ShowPreset(navBarPreset);
                }

                open();
            }
            catch
            {
                if (hasNavBar)
                {
                    navBar.PopPreset();
                }

                throw;
            }

            _levels.Push((close, hasNavBar));
        }

        public override void GoBack()
        {
            if (_isClosing || _isExiting || !Check())
            {
                return;
            }

            if (_levels.TryPop(out var level))
            {
                if (level.HasNavBar)
                {
                    navBar.PopPreset();
                }

                level.Close();
                screen.OnBack(this);
                return;
            }

            _isExiting = true; // an OnExit that calls GoBack would never end
            try
            {
                screen.OnExit(this);
            }
            finally
            {
                _isExiting = false;
            }
        }

        /// <summary>Forgets the open levels when the screen goes, and what they showed on the navigation bar.</summary>
        public void PopLevels()
        {
            while (_levels.TryPop(out var level))
            {
                if (level.HasNavBar)
                {
                    navBar.PopPreset();
                }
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

        public override Task<bool> PlayAnimation(string name, int maxFrames = 180) => PlayAnimation(name, maxFrames, false);

        public override Task<bool> PlayAnimationReversed(string name, int maxFrames = 180) => PlayAnimation(name, maxFrames, true);

        private async Task<bool> PlayAnimation(string name, int maxFrames, bool isReversed)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            if (!Check())
            {
                return false;
            }

            if (Start(name, isReversed) is not { } isPlaying)
            {
                Logger.Warning($"Screens: {Widget} has no animation {(isReversed ? "" : "or function ")}'{name}'.");
                return false;
            }

            await framework.DelayTicks(1, CancellationToken.None);
            return await WaitUntil(() => !isPlaying(), maxFrames);
        }

        /// <summary>Starts an animation, or calls the function that does.</summary>
        /// <returns>What tells whether it still plays; null when the widget has neither.</returns>
        private unsafe Func<bool>? Start(string name, bool isReversed)
        {
            var animation = WidgetHost.FindAnimation((UObject*)address, name);
            if (animation != 0)
            {
                WidgetHost.PlayAnimation((UObject*)address, animation, isReversed);
                return () => WidgetHost.IsPlaying((UObject*)address, animation);
            }

            if (isReversed || ((UObject*)address)->FindFunction(name) == null)
            {
                return null;
            }

            Widget.Call(name);
            return () => Widget.Call<bool>("IsAnyAnimationPlaying");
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
