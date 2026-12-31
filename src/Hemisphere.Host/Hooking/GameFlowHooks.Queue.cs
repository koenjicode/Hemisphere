using Hemisphere.Data;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Flow;

namespace Hemisphere.Host.Hooking;

/// <summary>Whether the search for an online match is paused.</summary>
internal sealed unsafe partial class GameFlowHooks
{
    /// <summary>Practice has no value for this: the game stops the search on every frame its menu is open. The Fight Lounge's own
    /// search does. Game thread only.</summary>
    internal bool IsQueuePaused()
    {
        if (_framework is { HasGameThread: true, IsGameThread: false })
        {
            throw new InvalidOperationException(
                "IsQueuePaused can only be read on the game thread. Use IFramework.RunOnGameThread.");
        }

        if (Online.Match != OnlineMatchType.None || Online.IsSpectating)
        {
            return false;
        }

        var lobby = LobbyContext.Instance();
        if (lobby != null && lobby->Search != null && lobby->Search->IsSearching && lobby->Search->IsPaused)
        {
            return true;
        }

        var context = GameContext.Instance();
        if (context == null || !context->IsWaitingForMatch || _onlineMatchState == null)
        {
            return false;
        }

        var kind = _onlineMatchState();
        if (kind == null || *kind == OnlineMatchKind.None)
        {
            return false;
        }

        var menu = PracticeMenu.Instance();
        return menu != null && menu->IsOpen();
    }
}
