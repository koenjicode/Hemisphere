using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Data;
using PolarisStructs.Tekken.Sound;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Host-wide side of <see cref="Plugin.Services.IAudio"/>, on the game's sound manager.
/// <list type="bullet">
/// <item>The song that plays is read from the manager once per engine tick. The game changes music from inside its screens'
/// fibers, where plugin code must not run.</item>
/// <item>One Wwise event plays all of the music, and the game picks the song with a state. Pausing pauses that event, so the game
/// can go on changing the song meanwhile.</item>
/// </list>
/// </summary>
internal sealed unsafe class MusicPlayer(Framework framework)
{
    private const int NoSong = SoundManager.NoBgmId;
    private const int MaxBgmId = 0x1000; // the game's go up to 0x1F5

    // AKRESULT AK::SoundEngine::ExecuteActionOnEvent(AkUniqueID, AkActionOnEventType, AkGameObjectID, AkTimeMs,
    // AkCurveInterpolation, AkPlayingID) and AkUniqueID GetIDFromString(const char*), which the game exports.
    private const string ActionExport =
        "?ExecuteActionOnEvent@SoundEngine@AK@@YA?AW4AKRESULT@@IW4AkActionOnEventType@12@_KHW4AkCurveInterpolation@@I@Z";
    private const string GetIdExport = "?GetIDFromString@SoundEngine@AK@@YAIPEBD@Z";
    private const int ActionPause = 1;
    private const int ActionResume = 2;
    private const int ActionFadeMs = 200;
    private const int CurveLinear = 4;
    private const int ResultSuccess = 1;

    private const string FinalRoundSuffix = "_FinalRound";
    private const string LogoPrefix = "T_UI_JB_Logo_";

    private readonly HashSet<object> _pausers = [];
    private int _currentId = NoSong;

    public bool IsInstalled { get; private set; }

    public GameDataList<BGM> BGMs { get; } = new("BGM");

    /// <summary>The song as of this tick.</summary>
    public BGM? Current => BGMs.TryGetById(_currentId, out var bgm) ? bgm : null;

    /// <summary>Raised on the engine tick after a song started.</summary>
    public event Action<BGM>? BGMStarted;

    public void Install()
    {
        if (DataTableManager.Addresses.Instance.Value == 0 || DataTableManager.Addresses.GetTable.Value == 0
            || SoundSystem.Addresses.Instance.Value == 0 || SoundManager.Addresses.PlayBgm.Value == 0
            || SoundManager.Addresses.GetSelector.Value == 0)
        {
            Logger.Warning("No sound manager on this game version: IAudio will have no music.");
            return;
        }

        framework.Update += OnUpdate;
        IsInstalled = true;
    }

    /// <summary>Plays a song, as the game does. Game thread only.</summary>
    public static void Play(BGM bgm) => RequireManager()->PlayBgm(bgm.Id);

    /// <summary>Stops the music, as the game does. Game thread only.</summary>
    public static void Stop() => RequireManager()->StopBgm();

    /// <summary>Pauses the music until everyone who paused it has resumed it. Game thread only.</summary>
    /// <returns>False when it can't be paused.</returns>
    public bool Pause(object pauser)
    {
        if (_pausers.Count == 0 && !RunMusicAction(ActionPause))
        {
            Logger.Warning("The game's music could not be paused.");
            return false;
        }

        _pausers.Add(pauser);
        return true;
    }

    /// <summary>Lets the music go on. Does nothing when <paramref name="pauser"/> has not paused it. Game thread only.</summary>
    public void Resume(object pauser)
    {
        if (_pausers.Remove(pauser) && _pausers.Count == 0 && !RunMusicAction(ActionResume))
        {
            Logger.Warning("The game's music could not be resumed.");
        }
    }

    /// <summary>The player's Master volume, 0 to 1.</summary>
    public static float MasterVolume
    {
        get
        {
            var manager = Manager;
            return manager != null && manager->MasterVolume is >= 0 and <= 10 and var level ? level / 10f : 1;
        }
    }

    private static bool RunMusicAction(int action)
    {
        var manager = Manager;
        var game = NativeLibrary.GetMainProgramHandle();
        if (manager == null || manager->Events == null || !NativeLibrary.TryGetExport(game, ActionExport, out var run)
            || !NativeLibrary.TryGetExport(game, GetIdExport, out var getId))
        {
            return false;
        }

        UObject* musicEvent = manager->Events->Find(SoundEventTable.Music);
        if (musicEvent == null)
        {
            return false;
        }

        // Wwise makes an event's ID from its name, which is also the name of its asset.
        var eventName = musicEvent->GetName();
        var name = Marshal.StringToHGlobalAnsi(eventName);
        try
        {
            var id = ((delegate* unmanaged<nint, uint>)getId)(name);
            var result = ((delegate* unmanaged<uint, int, ulong, int, int, uint, int>)run)(
                id, action, ulong.MaxValue, ActionFadeMs, CurveLinear, 0); // on all game objects, all of its sounds
            Logger.Info($"Music: {(action == ActionPause ? "paused" : "resumed")} ({eventName}, result {result}).");
            return result == ResultSuccess;
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }
    }

    /// <summary>Plays one of the game's menu sounds. Game thread only.</summary>
    public static void PlaySoundEffect(int id)
    {
        var manager = Manager;
        if (manager != null)
        {
            manager->PlaySoundEffect(id, uint.MaxValue);
        }
    }

    /// <summary>Whether <see cref="Play"/> and <see cref="Stop"/> work now.</summary>
    public static bool IsAvailable => SoundManager.Addresses.PlayBgm.Value != 0 && Manager != null;

    private static SoundManager* RequireManager()
    {
        return IsAvailable
            ? Manager
            : throw new InvalidOperationException("The game's music is not available yet, or not on this game version.");
    }

    private static SoundManager* Manager
    {
        get
        {
            var system = SoundSystem.Addresses.Instance.Value == 0 ? null : SoundSystem.Instance();
            return system == null ? null : system->Manager;
        }
    }

    private void OnUpdate(FrameworkUpdate update)
    {
        if (!BGMs.IsLoaded && !TryLoad())
        {
            return;
        }

        var manager = Manager;
        var id = manager == null ? NoSong : manager->CurrentBgmId;
        if (id == _currentId)
        {
            return;
        }

        _currentId = id;
        if (Current is { } bgm)
        {
            Logger.Info($"Music: {bgm.Code} (ID {id}).");
            BGMStarted?.Invoke(bgm);
        }
        else if (id != NoSong)
        {
            Logger.Info($"Music: unknown ID {id}.");
        }
    }

    private bool TryLoad()
    {
        try
        {
            var tables = DataTableManager.Instance();
            if (tables == null)
            {
                return false;
            }

            var songs = tables->GetTable((int)DataTableId.Songs);
            var series = tables->GetTable((int)DataTableId.SongSeries);
            if (songs == null || songs->First == songs->Last || series == null || series->First == series->Last
                || SoundManager.GetSelector(null, songs->Rows<SongRow>()[0].BgmId) == null)
            {
                return false;
            }

            Load(songs->Rows<SongRow>(), series->Rows<SongSeriesRow>());
            return true;
        }
        catch (Exception ex)
        {
            framework.Update -= OnUpdate;
            Logger.Error("Reading the game's songs failed: IAudio will have no music.", ex);
            return false;
        }
    }

    private void Load(Span<SongRow> songRows, Span<SongSeriesRow> seriesRows)
    {
        var series = new Dictionary<int, BGMSeries>();
        for (var i = 0; i < seriesRows.Length; i++)
        {
            var logo = seriesRows[i].LogoTexture.ToString();
            var code = logo.StartsWith(LogoPrefix, StringComparison.Ordinal) ? logo[LogoPrefix.Length..] : logo;
            var textId = seriesRows[i].NameTextId.ToString();
            series.TryAdd(seriesRows[i].SeriesId, new BGMSeries(code, new LocalisedName(framework, textId, code).Get));
        }

        var songs = new List<BGM>();
        var ids = new HashSet<int>();
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(int id, string textId, BGMSeries? songSeries, uint unlockId)
        {
            var selector = SoundManager.GetSelector(null, id);
            var name = selector == null ? BgmSelector.NoBgm : selector->GetName();
            if (name == BgmSelector.NoBgm)
            {
                if (songSeries is not null)
                {
                    Logger.Info($"Music: left out ID {id} of the Jukebox, which has no music.");
                }

                return;
            }

            var code = selector->IsFinalRound ? name + FinalRoundSuffix : name;
            if (!ids.Add(id))
            {
                return; // also in the Jukebox
            }

            if (!codes.Add(code))
            {
                Logger.Warning($"Music: left out ID {id} ({code}), a duplicate.");
                return;
            }

            songs.Add(new BGM(id, code, songSeries, new LocalisedName(framework, textId, code).Get, () => IsUnlocked(unlockId)));
        }

        foreach (ref var row in songRows)
        {
            Add(row.BgmId, row.NameTextId.ToString(), series.GetValueOrDefault(row.SeriesId), row.UnlockId);
        }

        var jukeboxCount = songs.Count;
        for (var id = 0; id < MaxBgmId; id++)
        {
            Add(id, "", null, 0);
        }

        BGMs.Load(songs);
        Logger.Info($"Music: {jukeboxCount} Jukebox songs, {songs.Count - jukeboxCount} others: "
            + $"{string.Join(", ", songs.Skip(jukeboxCount).Select(static s => $"{s.Id} {s.Code}"))}.");
    }

    private bool IsUnlocked(uint unlockId)
    {
        if (unlockId == 0)
        {
            return true;
        }

        if (!framework.IsGameThread)
        {
            throw new InvalidOperationException("Whether a song is unlocked can only be read on the game thread.");
        }

        var save = SaveData.Addresses.Instance.Value == 0 || UnlockBits.Addresses.GetState.Value == 0 ? null : SaveData.Instance();
        return save != null && save->Unlocks.GetState(unlockId) != UnlockBits.Locked;
    }
}
