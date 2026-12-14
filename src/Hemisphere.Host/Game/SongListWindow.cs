using Hemisphere.Data;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Host-wide side of <see cref="IJukebox"/>: shows the song window of the game's Jukebox and runs it. The game's own loop can't be
/// used for that, because it always writes the chosen song into one of the player's My Lists.
/// Runs on the engine tick, one step per frame.
/// </summary>
internal sealed class SongListWindow(
    GameOverlay overlay, MusicPlayer music, PadReader pad, NavBarHooks navBar)
{
    private const string NavBarPreset = "juke_box_mylist_bgm"; // the game's own for this window
    private const int AnimationTimeoutTicks = 180;

    private const int MoveSound = 0x111;
    private const int DecideSound = 0x110;
    private const int CancelSound = 0xEF;
    private const int NotAvailableSound = 0x2AB0;

    private readonly record struct Tab(SongSeries Series, Song[] Songs);

    /// <summary>Shows the list until the player goes back. Game thread only.</summary>
    public Task Show(SongListOptions options, IPluginLog log, CancellationToken cancellation)
    {
        if (!music.IsInstalled || !pad.IsInstalled || !JukeboxWidget.IsAvailable)
        {
            throw new InvalidOperationException("The Jukebox's song list is not available on this game version.");
        }

        var tabs = music.Songs.Where(static s => s.Series is not null)
            .GroupBy(static s => s.Series!)
            .OrderBy(static g => g.Key.Row)
            .Where(static g => !IsHidden(g.Key))
            .Select(static g => new Tab(g.Key, [.. g]))
            .ToArray();
        if (tabs.Length == 0)
        {
            throw new InvalidOperationException("The game's songs are not loaded yet.");
        }

        return overlay.Show(async session =>
        {
            await Run(tabs, options, log, session);
            return true;
        }, cancellation);
    }

    private static unsafe bool IsHidden(SongSeries series) =>
        PolarisStructs.Tekken.Data.SongSeriesRow.Addresses.IsHidden.Value != 0
        && PolarisStructs.Tekken.Data.SongSeriesRow.IsHidden(null, series.Row);

    private async Task Run(Tab[] tabs, SongListOptions options, IPluginLog log, GameOverlay.Session session)
    {
        var widget = JukeboxWidget.Create();
        var hasNavBar = false;

        bool CanGoOn() => session.CanGoOn && widget.IsAlive;

        // False when the list has to go at once.
        async Task<bool> WaitFor(Func<bool> isDone, string what)
        {
            for (var i = 0; i < AnimationTimeoutTicks; i++)
            {
                if (!CanGoOn())
                {
                    return false;
                }

                if (isDone())
                {
                    Logger.Info($"Song list: {what} after {i} frames.");
                    return true;
                }

                await session.NextTick();
            }

            Logger.Warning($"Song list: not {what} after {AnimationTimeoutTicks} frames, going on without.");
            return true;
        }

        try
        {
            hasNavBar = navBar.PushPreset(NavBarPreset);

            var (tab, row) = Find(tabs, options.Selected);
            var playing = music.Current;
            widget.SetSeries([.. tabs.Select(static t => t.Series)]);
            widget.ShowSongs(tab, tabs[tab].Series, tabs[tab].Songs, playing);
            widget.Open(true);
            await session.NextTick();
            if (!CanGoOn())
            {
                return;
            }

            widget.SelectSong(row, true);
            if (!await WaitFor(() => widget.IsOpen, "open"))
            {
                return;
            }

            widget.SetSongListMode();
            while (true)
            {
                await session.NextTick();
                if (!CanGoOn())
                {
                    return;
                }

                var songs = tabs[tab].Songs;
                if (music.Current != playing)
                {
                    var before = playing;
                    playing = music.Current;
                    foreach (var changed in new[] { before, playing })
                    {
                        var index = changed is null ? -1 : Array.IndexOf(songs, changed);
                        if (index >= 0)
                        {
                            widget.UpdateSong(index, songs[index], playing);
                        }
                    }
                }

                var input = pad.Current;
                var pressed = input.Pressed;
                var moved = input.Pressed | input.Repeated;
                var isDecide = (pressed & (pad.Decide | PadButtons.FaceTop)) != 0; // the game's own list plays with the top button
                if (!isDecide && (pressed & (PadButtons.FaceBottom | PadButtons.FaceRight)) != 0)
                {
                    MusicPlayer.PlaySoundEffect(CancelSound);
                    break;
                }

                if (isDecide)
                {
                    var song = songs[row];
                    if (!song.IsUnlocked)
                    {
                        MusicPlayer.PlaySoundEffect(NotAvailableSound);
                        continue;
                    }

                    MusicPlayer.PlaySoundEffect(DecideSound);
                    widget.ChooseSong(row);
                    try
                    {
                        options.OnSelected(song);
                    }
                    catch (Exception ex)
                    {
                        log.Error($"{nameof(SongListOptions)}.{nameof(SongListOptions.OnSelected)} threw.", ex);
                    }

                    continue;
                }

                var tabStep = Step(moved, PadButtons.Left | PadButtons.LeftBumper, PadButtons.Right | PadButtons.RightBumper);
                if (tabStep != 0 && tabs.Length > 1)
                {
                    MusicPlayer.PlaySoundEffect(MoveSound);
                    tab = (tab + tabStep + tabs.Length) % tabs.Length;
                    songs = tabs[tab].Songs;
                    row = Math.Max(0, playing is null ? -1 : Array.IndexOf(songs, playing));
                    widget.ShowSongs(tab, tabs[tab].Series, songs, playing);
                    await session.NextTick();
                    if (!CanGoOn())
                    {
                        return;
                    }

                    widget.SelectSong(row, true);
                    continue;
                }

                var rowStep = Step(moved, PadButtons.Up, PadButtons.Down);
                if (rowStep != 0 && songs.Length > 1)
                {
                    MusicPlayer.PlaySoundEffect(MoveSound);
                    row = (row + rowStep + songs.Length) % songs.Length;
                    widget.SelectSong(row, false);
                }
            }

            widget.Open(false);
            await session.NextTick();
            await WaitFor(() => widget.IsClosed, "closed");
        }
        finally
        {
            widget.Remove();
            if (hasNavBar && session.IsOnScreen)
            {
                navBar.PopPreset();
            }
        }
    }

    private static int Step(PadButtons buttons, PadButtons back, PadButtons forward) =>
        (buttons & back) != 0 ? -1 : (buttons & forward) != 0 ? 1 : 0;

    private static (int Tab, int Row) Find(Tab[] tabs, Song? song)
    {
        for (var i = 0; i < tabs.Length && song is not null; i++)
        {
            var row = Array.IndexOf(tabs[i].Songs, song);
            if (row >= 0)
            {
                return (i, row);
            }
        }

        return (0, 0);
    }
}
