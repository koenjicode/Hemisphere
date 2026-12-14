using Hemisphere.Data;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Data;
using PolarisStructs.Tekken.Sound;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Host-wide side of <see cref="Plugin.Services.IMusic"/>, on the game's sound manager.
/// <list type="bullet">
/// <item>The song that plays is read from the manager once per engine tick. The game changes music from inside its screens'
/// fibers, where plugin code must not run.</item>
/// <item>Every change goes through one function, PlayBgm. Its hook puts the held song in place of the one the game asks for,
/// and remembers the latter for <see cref="Release"/>.</item>
/// </list>
/// </summary>
internal sealed unsafe class MusicPlayer(Framework framework)
{
    private const int NoSong = SoundManager.NoBgmId;
    private const int MaxBgmId = 0x1000; // the game's go up to 0x1F5
    private const string FinalRoundSuffix = "_FinalRound";
    private const string LogoPrefix = "T_UI_JB_Logo_";

    [Function(CallingConventions.Microsoft)]
    public delegate void PlayBgmFn(nint manager, int bgmId);

    private Hook<PlayBgmFn>? _playBgm;
    private int _currentId = NoSong;
    private int _heldId = NoSong;
    private int _wantedId = NoSong; // what the game asked for while a song was held
    private object? _holder;

    public bool IsInstalled { get; private set; }

    public GameDataList<Song> Songs { get; } = new("song");

    /// <summary>The song as of this tick.</summary>
    public Song? Current => Songs.TryGetById(_currentId, out var song) ? song : null;

    /// <summary>Raised on the engine tick after a song started.</summary>
    public event Action<Song>? SongStarted;

    public void Install()
    {
        if (DataTableManager.Addresses.Instance.Value == 0 || DataTableManager.Addresses.GetTable.Value == 0
            || SoundSystem.Addresses.Instance.Value == 0 || SoundManager.Addresses.PlayBgm.Value == 0
            || SoundManager.Addresses.GetSelector.Value == 0)
        {
            Logger.Warning("No sound manager on this game version: IMusic will stay empty.");
            return;
        }

        _playBgm = new Hook<PlayBgmFn>((nint)SoundManager.Addresses.PlayBgm.Value, OnPlayBgm);
        _playBgm.Enable();
        framework.Update += OnUpdate;
        IsInstalled = true;
    }

    /// <summary>Plays a song until it is released. Game thread only.</summary>
    /// <param name="song">The song.</param>
    /// <param name="holder">Who holds it, for <see cref="Release"/>.</param>
    public void Play(Song song, object holder)
    {
        var manager = Manager;
        if (manager == null)
        {
            throw new InvalidOperationException("The game's music is not available yet, or not on this game version.");
        }

        if (_heldId == NoSong)
        {
            _wantedId = manager->CurrentBgmId;
        }

        _heldId = song.Id;
        _holder = holder;
        _playBgm!.Original((nint)manager, song.Id);
    }

    /// <summary>Lets the game choose the music again. Game thread only.</summary>
    public void Release(object holder)
    {
        if (_holder != holder)
        {
            return;
        }

        _holder = null;
        _heldId = NoSong;
        var manager = Manager;
        if (manager == null || manager->CurrentBgmId == NoSong)
        {
            return; // the game has stopped the music since
        }

        if (_wantedId != NoSong)
        {
            _playBgm!.Original((nint)manager, _wantedId);
        }
        else
        {
            manager->StopBgm();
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

    private static SoundManager* Manager
    {
        get
        {
            var system = SoundSystem.Addresses.Instance.Value == 0 ? null : SoundSystem.Instance();
            return system == null ? null : system->Manager;
        }
    }

    // Can run inside a screen's fiber. IDs that aren't songs leave the music alone or stop it.
    private void OnPlayBgm(nint manager, int bgmId)
    {
        var held = _heldId;
        if (held != NoSong && Songs.TryGetById(bgmId, out _))
        {
            if (bgmId != held)
            {
                _wantedId = bgmId;
            }

            bgmId = held;
        }

        _playBgm!.Original(manager, bgmId);
    }

    private void OnUpdate(FrameworkUpdate update)
    {
        if (!Songs.IsLoaded && !TryLoad())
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
        if (Current is { } song)
        {
            Logger.Info($"Music: {song.Code} (ID {id}){(id == _heldId ? ", held by a plugin" : "")}.");
            SongStarted?.Invoke(song);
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
            Logger.Error("Reading the game's songs failed: IMusic will stay empty.", ex);
            return false;
        }
    }

    private void Load(Span<SongRow> songRows, Span<SongSeriesRow> seriesRows)
    {
        var series = new Dictionary<int, SongSeries>();
        for (var i = 0; i < seriesRows.Length; i++)
        {
            var logo = seriesRows[i].LogoTexture.ToString();
            var code = logo.StartsWith(LogoPrefix, StringComparison.Ordinal) ? logo[LogoPrefix.Length..] : logo;
            var textId = seriesRows[i].NameTextId.ToString();
            series.TryAdd(seriesRows[i].SeriesId, new SongSeries(code, i, textId, logo, new LocalisedName(framework, textId, code).Get));
        }

        var songs = new List<Song>();
        var ids = new HashSet<int>();
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(int id, string textId, SongSeries? songSeries, uint unlockId)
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

            songs.Add(new Song(id, code, textId, songSeries, new LocalisedName(framework, textId, code).Get, () => IsUnlocked(unlockId)));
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

        Songs.Load(songs);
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
