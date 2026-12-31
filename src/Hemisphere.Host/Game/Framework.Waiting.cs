using Hemisphere.Host.Logging;

namespace Hemisphere.Host.Framework;

// Apart from the rest of the class, which is unsafe: await isn't allowed there.
internal sealed partial class Framework
{
    /// <summary>Waits a frame, then for as long as <paramref name="isBusy"/> is true, checking once a frame on the game
    /// thread. Doesn't throw: an exception from <paramref name="isBusy"/> ends the wait.</summary>
    /// <param name="isBusy">Whether to go on waiting.</param>
    /// <param name="maxFrames">How long to wait at most.</param>
    /// <param name="what">What is waited for, for the log.</param>
    public async Task WaitWhile(Func<bool> isBusy, int maxFrames, string what)
    {
        for (var i = 0; i < maxFrames; i++)
        {
            await DelayTicks(1, CancellationToken.None);
            try
            {
                if (!isBusy())
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                Logger.Warning($"Stopped waiting for {what}: {ex.Message}");
                return;
            }
        }

        Logger.Debug($"Stopped waiting for {what} after {maxFrames} frames.");
    }
}
