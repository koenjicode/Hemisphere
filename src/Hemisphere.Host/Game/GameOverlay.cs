using Hemisphere.Host.Hooking;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>
/// What the game's lists and plugin screens have in common when Hemisphere opens them on top of a screen (<see cref="QuickSelectLists"/>,
/// <see cref="PluginScreens"/>): one at a time, the screen below takes no input, and the Practice menu hides. Their work runs on
/// the engine tick, not in the fiber of the screen that asked. Game thread only.
/// </summary>
internal sealed class GameOverlay(Framework framework, ModalHooks modals, Func<GameScreen> screen)
{
    private const int UnblockDelayTicks = 2; // so the press that closed the list doesn't reach the screen

    /// <summary>Whether a list is on screen or about to be.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Raised when a list starts to open.</summary>
    public event Action? Opened;

    /// <summary>Raised once the list has closed.</summary>
    public event Action? Closed;

    /// <summary>Runs a list. <paramref name="run"/> opens it, and has taken it off the screen when its task completes.</summary>
    public Task<T> Show<T>(Func<Session, Task<T>> run, CancellationToken cancellation)
    {
        if (IsOpen)
        {
            throw new InvalidOperationException("Another list is already open.");
        }

        IsOpen = true;
        var fiber = modals.BlockCallingScreen();
        return framework.Run(async () =>
        {
            try
            {
                await framework.DelayTicks(1, CancellationToken.None); // out of the fiber of the screen that asked
                var session = new Session(framework, screen, cancellation);
                Opened?.Invoke();
                return await run(session);
            }
            finally
            {
                IsOpen = false;
                _ = framework.RunOnTick(() =>
                {
                    modals.Unblock(fiber);
                    return true;
                }, TimeSpan.Zero, UnblockDelayTicks, CancellationToken.None);
                Closed?.Invoke();
            }
        }, CancellationToken.None);
    }

    /// <summary>One list, from opening to closing.</summary>
    internal sealed class Session(Framework framework, Func<GameScreen> screen, CancellationToken cancellation)
    {
        private readonly GameScreen _start = screen();

        /// <summary>False once the game has gone to another screen.</summary>
        public bool IsOnScreen => screen() == _start;

        /// <summary>False when the list has to go at once: the screen changed, or the plugin unloads.</summary>
        public bool CanGoOn => !cancellation.IsCancellationRequested && IsOnScreen;

        public Task NextTick() => framework.DelayTicks(1, CancellationToken.None);
    }
}
