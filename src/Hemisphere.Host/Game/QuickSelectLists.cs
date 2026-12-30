using Hemisphere.Data;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using Hemisphere.UI;
using PolarisStructs.Tekken.Flow;
using PolarisStructs.Tekken.Match;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Host-wide side of <see cref="IModalGui.ShowCharacterList"/> and <see cref="IModalGui.ShowStageList"/>: the character and stage lists of the game's Quick Select panel. They are the
/// game's own objects, which load, move, play sounds and close by themselves on its task system. This creates them, waits on the
/// engine tick until the player is done, and deletes them. Game thread only.
/// </summary>
internal sealed class QuickSelectLists(GameOverlay overlay, GameData gameData, NavBarHooks navBar)
{
    private const uint CharacterNavBarPreset = 0x778171CF; // the panel's own while one of its lists is open
    private const int ZOrder = 0x100;                      // above every screen, like plugin screens
    private const int LoadTimeoutTicks = 600;
    private const int CloseTimeoutTicks = 180;

    public Task<Fighter?> ShowCharacters(CharacterListOptions options, CancellationToken cancellation)
    {
        if (CharacterList.Addresses.Create.Value == 0 || !gameData.Fighters.IsLoaded)
        {
            throw new InvalidOperationException("The character list is not available: the game's data is not loaded yet, or this game version is not supported.");
        }

        return overlay.Show(session => RunCharacters(options, session), cancellation);
    }

    public Task<Stage?> ShowStages(StageListOptions options, CancellationToken cancellation)
    {
        if (StageList.Addresses.Create.Value == 0 || !gameData.Stages.IsLoaded)
        {
            throw new InvalidOperationException("The stage list is not available: the game's data is not loaded yet, or this game version is not supported.");
        }

        return overlay.Show(session => RunStages(options, session), cancellation);
    }

    private async Task<Fighter?> RunCharacters(CharacterListOptions options, GameOverlay.Session session)
    {
        var side = options.Cursor == CharacterListCursor.Player2 ? (byte)1 : (byte)0;
        var list = new CharacterListObject();
        var hasNavBar = false;
        try
        {
            for (var i = 0; list.IsLoading; i++)
            {
                if (i == LoadTimeoutTicks)
                {
                    throw new InvalidOperationException("The game did not load the character list.");
                }

                await session.NextTick();
                if (!session.CanGoOn)
                {
                    return null;
                }
            }

            hasNavBar = navBar.PushPreset(CharacterNavBarPreset);
            list.Open(side, options.Selected?.Id ?? CharacterListObject.NoFighter, options.IsCentered);
            for (var closing = 0; !list.HasClosed; closing += list.IsClosing ? 1 : 0)
            {
                if (closing == CloseTimeoutTicks)
                {
                    Logger.Warning($"Character list: not closed after {CloseTimeoutTicks} frames, going on without.");
                    break;
                }

                await session.NextTick();
                if (!session.CanGoOn)
                {
                    return null;
                }
            }

            return list.GetChoice(side) is { } id ? Find(gameData.Fighters, id, "fighter") : null;
        }
        finally
        {
            list.Delete();
            if (hasNavBar && session.IsOnScreen)
            {
                navBar.PopPreset();
            }
        }
    }

    private async Task<Stage?> RunStages(StageListOptions options, GameOverlay.Session session)
    {
        // The list fills the navigation bar itself, and hides it after a choice.
        var hasNavBar = navBar.Push();
        var stageChoice = GetStageChoice();
        StageListObject? list = null;
        try
        {
            list = new StageListObject(options.Selected?.Id ?? StageList.NoStage);
            while (!list.IsFinished)
            {
                await session.NextTick();
                if (!session.CanGoOn)
                {
                    return null;
                }
            }

            return list.GetChoice() is { } id ? Find(gameData.Stages, id, "stage") : null;
        }
        finally
        {
            list?.Delete();
            if (session.IsOnScreen)
            {
                SetStageChoice(stageChoice);
                if (hasNavBar)
                {
                    navBar.PopPreset();
                }
            }
        }
    }

    private static T? Find<T>(GameDataList<T> entries, int id, string kind) where T : GameDataEntry
    {
        if (entries.TryGetById(id, out var entry))
        {
            return entry;
        }

        Logger.Warning($"Quick Select: the chosen {kind} has ID {id}, which is not in the game's data.");
        return null;
    }

    private static unsafe PlayerInfo* LocalUser()
    {
        if (PlayerInfoList.Addresses.Instance.Value == 0 || PlayerInfoList.Addresses.Find.Value == 0)
        {
            return null;
        }

        var players = PlayerInfoList.Instance();
        return players == null ? null : players->Find(1);
    }

    /// <summary>The one thing outside the list that it changes when a stage is chosen; put back afterwards.</summary>
    private static unsafe int? GetStageChoice()
    {
        var user = LocalUser();
        return user == null ? null : user->StageChoice;
    }

    private static unsafe void SetStageChoice(int? value)
    {
        var user = LocalUser();
        if (user != null && value is { } choice)
        {
            user->StageChoice = choice;
        }
    }

    /// <summary>The game's character list, kept in a class because async methods can't hold pointers.</summary>
    private sealed unsafe class CharacterListObject
    {
        public const int NoFighter = 0xFF;

        private readonly CharacterList* _list;

        public CharacterListObject()
        {
            _list = CharacterList.Create();
            if (_list == null)
            {
                throw new InvalidOperationException("The game could not create the character list.");
            }

            _list->SetZOrder(ZOrder);
            _list->Load(1);
        }

        public bool IsLoading => _list->IsLoading();

        public bool IsClosing => _list->IsClosing();

        public bool HasClosed => _list->HasClosed();

        public void Open(byte side, int fighterId, bool isCentered)
        {
            _list->SetLayout(isCentered ? 1 : 0);
            _list->Open(true);
            _list->StartSide(side, fighterId, CharacterList.MenuPad);
        }

        /// <summary>The chosen fighter's ID, or null when the player went back.</summary>
        public int? GetChoice(byte side) => _list->IsCancelled(side) ? null : _list->GetFighterId(side);

        public void Delete() => _list->Destroy(true);
    }

    /// <summary>The game's stage list, kept in a class because async methods can't hold pointers.</summary>
    private sealed unsafe class StageListObject
    {
        private readonly StageList* _list;

        /// <summary>Creates the list and starts it, as the game's panel does.</summary>
        public StageListObject(int stageId)
        {
            _list = StageList.Create();
            if (_list == null)
            {
                throw new InvalidOperationException("The game could not create the stage list.");
            }

            _list->ResetMode();
            _list->UseQuickSelect();
            _list->SetInitialStage(stageId);
            _list->SetZOrder(ZOrder);
            _list->Start();
        }

        public bool IsFinished => _list->IsFinished();

        /// <summary>The chosen stage's ID, or null when the player went back.</summary>
        public int? GetChoice() => _list->GetResult() == StageList.Decided ? _list->GetStageId() : null;

        public void Delete() => _list->Destroy(true);
    }
}
