using System.Runtime.InteropServices;
using System.Text;
using Hemisphere.Data;
using Hemisphere.GameModes;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Utility;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Flow;
using PauseMenu = Hemisphere.GameModes.PauseMenu;
using PauseMenuObject = PolarisStructs.Tekken.Flow.PauseMenu;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// Videos of a custom mode (<see cref="ModeContext.PlayVideo"/>). The game has no screen for them: story mode shows its videos
/// on top of the battle scene. Here the sequence is held, as between two screens, while <see cref="RunVideo"/> plays the video
/// on the engine tick.
/// <para>
/// The game's pause menu belongs to a battle, which there is none of here, so the video gets a menu object of its own, the way
/// Arcade Quest makes one for its videos. The menu waits inside a fiber while it is open. A native function opens it in one of the
/// game's tasks (<see cref="BuildVideoMenu"/>). Options run through the same native action as in a battle.
/// Without that menu the options show in the game's list dialog.
/// </para>
/// </summary>
internal sealed partial class GameFlowHooks
{
    private const int VideoMenuType = 1; // story mode's, over its videos
    private const int VideoStartTicks = 600;
    private const int VideoStopTicks = 60;
    private const int VideoStatusTicks = 30; // for the player to leave the state of an earlier video
    private const int VideoMenuEndTicks = 120;
    private const long MaxVideoInMemory = 1L << 30;
    private const float VideoFadeSeconds = 0.25f;

    private const int VideoMenuCode = 0x40;

    /// <summary>What the native function that opens the menu reads and writes; its code comes right after it.</summary>
    [StructLayout(LayoutKind.Explicit, Size = VideoMenuCode)]
    private unsafe struct VideoMenuState
    {
        [FieldOffset(0x00)] public nint Wait;
        [FieldOffset(0x08)] public PauseMenuObject* Menu;

        /// <summary>Set to 1 to open the menu; 0 again once it has closed.</summary>
        [FieldOffset(0x10)] public int Open;

        /// <summary>Set to 1 to end the function.</summary>
        [FieldOffset(0x14)] public int Quit;

        /// <summary>1 once the function has ended.</summary>
        [FieldOffset(0x18)] public int Done;

        [FieldOffset(0x20)] public fixed uint FunctionTable[3];
        [FieldOffset(VideoMenuUnwindInfo)] public fixed byte UnwindInfo[0xC];
    }

    private const int VideoMenuUnwindInfo = 0x2C;

    private unsafe VideoMenuState* _videoMenu;
    private unsafe GameTask** _videoTask;
    private bool _isVideoPlaying;
    private bool _isVideoDialogOpen;

    private MusicPlayer? _music;
    private PadReader? _pad;

    /// <summary>What videos need besides the game flow.</summary>
    public void SetVideoServices(MusicPlayer music, PadReader pad)
    {
        _music = music;
        _pad = pad;
    }

    private void StartVideo(ModeSession session, ModeStep.Video step)
    {
        session.IsHolding = true;
        _isVideoPlaying = true;

        // From a later tick: this can run inside the game's sequence update.
        _ = Task.Run(() => _framework!.Run(async () =>
        {
            await RunVideo(session, step);
            return true;
        }, CancellationToken.None));
    }

    private async Task RunVideo(ModeSession session, ModeStep.Video step)
    {
        VideoPlayer? video = null;
        var leaves = false;
        try
        {
            await _framework!.DelayTicks(1, CancellationToken.None);
            StartVideoMusic(step);
            video = new VideoPlayer();
            var menu = step.Setup.PauseMenu ?? PauseMenu.CreateVideoDefault();
            var isMenuReady = menu.Count > 0 && StartVideoMenu();
            leaves = await PlayVideo(session, step, video, menu, isMenuReady);
        }
        catch (Exception ex)
        {
            session.Log.Error($"The video '{step.Path}' could not be played.", ex);
        }

        // Each part on its own, so that nothing of the video stays behind.
        Guard(() => FadeVideo(isShown: false));
        Guard(() => video?.Dispose());
        await EndVideoMenu();
        Guard(() => EndVideoMusic(step));
        _isVideoPlaying = false;

        if (_session != session || session.Current != step)
        {
            step.Cancel();
            return;
        }

        if (leaves)
        {
            session.ExitRequested = true; // the next scene update leaves and ends the session, which cancels the step
            return;
        }

        session.Current = null;
        step.Complete(true);

        static void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.Error("Cleaning up after a video failed.", ex);
            }
        }
    }

    /// <summary>Plays the video until it ends. True when the player chose to leave the mode.</summary>
    private async Task<bool> PlayVideo(ModeSession session, ModeStep.Video step, VideoPlayer video, PauseMenu menu, bool isMenuReady)
    {
        var isRestart = false;
        while (true)
        {
            if (!await OpenVideo(session, step, video))
            {
                return false;
            }

            video.Show();
            PlayVideoBGM(session, step);
            if (!isRestart)
            {
                await _framework!.DelayTicks(2, CancellationToken.None); // the picture is drawn before the fade shows it
                FadeVideo(isShown: true);
            }

            isRestart = false;
            Logger.Info($"Custom mode '{session.Id}': playing the video '{step.Path}'.");
            while (!isRestart)
            {
                await _framework!.DelayTicks(1, CancellationToken.None);
                if (!IsVideoWanted(session, step))
                {
                    return false;
                }

                if (video.Status is VideoStatus.Stopped or VideoStatus.Ended or VideoStatus.Failed || video.IsAtEnd)
                {
                    Logger.Info($"Custom mode '{session.Id}': the video is over ({video.Status}).");
                    return false;
                }

                if (menu.Count == 0 || !_pad!.Current.IsPressed(PadButtons.SpecialRight))
                {
                    continue;
                }

                video.Pause(true);
                _music!.Pause(step);
                var action = await PauseVideo(session, step, menu, isMenuReady);
                if (!IsVideoWanted(session, step))
                {
                    return false;
                }

                switch (action)
                {
                    case PauseAction.End:
                        Logger.Info($"Custom mode '{session.Id}': the video was skipped.");
                        return false;
                    case PauseAction.MainMenu:
                        return true;
                    case PauseAction.Restart:
                        isRestart = true;
                        if (step.Setup.BGM is not null)
                        {
                            EndVideoMusic(step); // before the video loads again, so that the same song starts over
                        }

                        break;
                    default:
                        video.Pause(false);
                        if (step.Setup.BGM is not null)
                        {
                            _music.Resume(step);
                        }

                        break;
                }
            }
        }
    }

    /// <summary>Silences the music while the video loads. Without a BGM of its own the music stays paused; with one it is
    /// stopped, because the game plays all music through one event, and pausing that would pause the video's too.</summary>
    private void StartVideoMusic(ModeStep.Video step)
    {
        if (step.Setup.BGM is null || !MusicPlayer.IsAvailable)
        {
            _music!.Pause(step);
        }
        else
        {
            MusicPlayer.Stop();
        }
    }

    private static void PlayVideoBGM(ModeSession session, ModeStep.Video step)
    {
        if (step.Setup.BGM is not { } bgm)
        {
            return;
        }

        if (MusicPlayer.IsAvailable)
        {
            MusicPlayer.Play(bgm);
        }
        else
        {
            session.Log.Warning($"The video plays without '{bgm.Name}': the game's music is not available.");
        }
    }

    /// <summary>Stops the video's BGM, or goes on with the music from before the video.</summary>
    private void EndVideoMusic(ModeStep.Video step)
    {
        if (step.Setup.BGM is not null && MusicPlayer.IsAvailable)
        {
            MusicPlayer.Stop();
        }

        _music!.Resume(step);
    }

    /// <summary>Starts the file and waits for its first picture. False when the mode ended meanwhile.</summary>
    private async Task<bool> OpenVideo(ModeSession session, ModeStep.Video step, VideoPlayer video)
    {
        var volume = Math.Clamp(step.Setup.Volume, 0, 1) * MusicPlayer.MasterVolume;
        await StopVideo(video);
        video.PlayFile(step.Path, volume);
        if (await WaitForVideo(session, step, video) is { } isPlaying)
        {
            return isPlaying;
        }

        // The other way to play a video, in case the player doesn't take files from anywhere.
        session.Log.Warning($"The game did not play '{step.Path}' from the file ({video.Status}); trying it from memory.");
        if (new FileInfo(step.Path).Length > MaxVideoInMemory)
        {
            throw new NotSupportedException("The video is too large to be played from memory.");
        }

        var data = await File.ReadAllBytesAsync(step.Path);
        await StopVideo(video);
        video.PlayFromMemory(data, volume);
        return await WaitForVideo(session, step, video)
            ?? throw new InvalidDataException($"The game's movie player did not take the video ({video.Status}).");
    }

    private async Task StopVideo(VideoPlayer video)
    {
        video.Stop();
        await _framework!.WaitWhile(() => video.Status == VideoStatus.Playing, VideoStopTicks, "the last video to stop");
    }

    /// <summary>True once the video plays, false when the mode ended, null when the game can't play it.</summary>
    private async Task<bool?> WaitForVideo(ModeSession session, ModeStep.Video step, VideoPlayer video)
    {
        for (var i = 0; i < VideoStartTicks; i++)
        {
            await _framework!.DelayTicks(1, CancellationToken.None);
            if (!IsVideoWanted(session, step))
            {
                return false;
            }

            if (video.IsReady)
            {
                return true;
            }

            if (i <= VideoStatusTicks)
            {
                continue;
            }

            switch (video.Status)
            {
                case VideoStatus.Failed:
                    return null;
                case VideoStatus.Ready:
                    video.Pause(false); // it normally starts by itself
                    break;
            }
        }

        return null;
    }

    private bool IsVideoWanted(ModeSession session, ModeStep.Video step) =>
        _session == session && session.Current == step && !session.ExitRequested;

    /// <summary>Shows the pause menu until the player has chosen what happens with the video.</summary>
    private async Task<PauseAction> PauseVideo(ModeSession session, ModeStep.Video step, PauseMenu menu, bool isMenuReady)
    {
        var options = GetVideoOptions(session, menu);
        if (options.Length == 0)
        {
            return PauseAction.Resume;
        }

        Logger.Info($"Custom mode '{session.Id}': the video is paused, with {string.Join(", ", options.Select(static o => $"'{o}'"))}.");
        return isMenuReady && OpenVideoMenu(ref options)
            ? await WaitForVideoMenu(session, step, options)
            : await ShowVideoDialog(session, step, options);
    }

    /// <summary>The options as the menu gets them: each has a bind, because the game's own actions are made for a match.</summary>
    private static PauseMenuOption[] GetVideoOptions(ModeSession session, PauseMenu menu)
    {
        var options = new List<PauseMenuOption>();
        foreach (var option in menu)
        {
            switch (option)
            {
                case { OnTriggered: not null }:
                    options.Add(option);
                    break;
                case { Item: PauseMenuItem.SkipMovie }:
                    options.Add(new PauseMenuOption(PauseMenuItem.SkipMovie, static video => video.End()));
                    break;
                case { Item: PauseMenuItem.MainMenu }:
                    options.Add(new PauseMenuOption(PauseMenuItem.MainMenu, static video => video.MainMenu()));
                    break;
                default:
                    session.Log.Warning($"'{option}' needs a match, so the pause menu of the video leaves it out.");
                    break;
            }
        }

        return [.. options.Take(MaxPauseRows)];
    }

    private async Task<PauseAction> WaitForVideoMenu(ModeSession session, ModeStep.Video step, PauseMenuOption[] options)
    {
        var result = PauseAction.Resume; // what Back does
        while (IsVideoMenuOpen())
        {
            await _framework!.DelayTicks(1, CancellationToken.None);
            if (!IsVideoWanted(session, step))
            {
                break; // the menu goes with the video
            }

            var picked = ReadPickedOption();
            if (picked == 0)
            {
                continue;
            }

            var action = picked > 0 && picked <= options.Length ? await RunVideoBind(session, options[picked - 1]) : null;
            result = action ?? PauseAction.Resume;
            ReleaseVideoOption(action is null ? PauseCommand.Reopen : PauseCommand.Resume);
            await _framework.DelayTicks(1, CancellationToken.None);
        }

        return result;
    }

    private static async Task<PauseAction?> RunVideoBind(ModeSession session, PauseMenuOption option)
    {
        Logger.Info($"Custom mode '{session.Id}': '{option}' was picked on the pause menu of the video.");
        var paused = new PausedBattle();
        await session.Owner.RunPauseMenuBind(option, paused);
        return paused.Action;
    }

    private async Task<PauseAction> ShowVideoDialog(ModeSession session, ModeStep.Video step, PauseMenuOption[] options)
    {
        HemisphereText[] texts =
        [
            .. options.Select(option => option.Label
                ?? HemisphereText.Game(ReadVideoLabel(option.Item!.Value), option.Item.Value.ToString())),
        ];
        var cursor = 0;
        _isVideoDialogOpen = true;
        try
        {
            while (true)
            {
                cursor = await ShowDialog(texts, cursor);
                if (cursor < 0 || !IsVideoWanted(session, step))
                {
                    return PauseAction.Resume;
                }

                if (await RunVideoBind(session, options[cursor]) is { } action)
                {
                    return action;
                }
            }
        }
        finally
        {
            _isVideoDialogOpen = false;
        }
    }

    private unsafe string ReadVideoLabel(PauseMenuItem item)
    {
        var label = _pauseItems == null ? "" : Encoding.ASCII.GetString(ReadPauseLabel((int)item));
        return label.Length > 0 ? label : item.ToString();
    }

    private unsafe bool IsVideoMenuOpen() => Volatile.Read(ref _videoMenu->Open) != 0;

    private unsafe int ReadPickedOption() => Volatile.Read(ref _pauseMenuState->Picked);

    private unsafe void ReleaseVideoOption(PauseCommand command) => ReleasePauseMenu(command);

    /// <summary>Fades the picture in from black, or makes the screen black at once, for the next screen to fade in from.</summary>
    private unsafe void FadeVideo(bool isShown)
    {
        var fade = _pauseMenuState == null ? 0 : *(nint*)_pauseMenuState->Fade;
        if (fade == 0)
        {
            return;
        }

        var vtable = *(nint**)fade;
        if (isShown)
        {
            ((delegate* unmanaged<nint, int, float, void>)vtable[2])(fade, 1, VideoFadeSeconds);
        }
        else
        {
            ((delegate* unmanaged<nint, int, void>)vtable[5])(fade, 1);
        }
    }

    /// <summary>Makes the menu and starts the task that opens it, so that its widget is loaded when the player pauses. False when
    /// the game can't show it now.</summary>
    private unsafe bool StartVideoMenu()
    {
        // The menu writes to these when an option is picked, without checking them.
        var context = GameContext.Instance();
        var battles = context == null ? 0 : *(nint*)((byte*)context + 0x28);
        if (_videoMenu == null || battles == 0 || *(nint*)(battles + 0xE8) == 0 || BattleModule.Instance() == null)
        {
            Logger.Info("Videos: the pause menu can't be used here, so the options show in a dialog.");
            return false;
        }

        var menu = (PauseMenuObject*)_gameAlloc((nuint)sizeof(PauseMenuObject));
        if (menu == null)
        {
            return false;
        }

        menu->Ctor();
        menu->MenuType = VideoMenuType;
        var lists = (nint)(&menu->Lists);
        _mainMenu!.LinkNode(lists, _mainMenu.NewNode(lists, sizeof(PauseMenuListNode), VideoMenuType));

        ReleasePauseMenu(PauseCommand.Reopen); // nothing picked
        _videoMenu->Menu = menu;
        _videoMenu->Open = 0;
        _videoMenu->Quit = 0;
        _videoMenu->Done = 0;
        _videoTask = GameTask.Create(5, (nint)_videoMenu + VideoMenuCode, 0, (nint)_videoMenu, 0);
        return true;
    }

    private unsafe bool OpenVideoMenu(ref PauseMenuOption[] options)
    {
        var list = _videoMenu->Menu->FindList(VideoMenuType);
        if (list == null)
        {
            return false;
        }

        if (!SetPauseRows((byte)Math.Max((int)PauseRows, options.Length)))
        {
            options = [.. options.Take(PauseRows)];
        }

        WritePauseList(list, AddPauseItems(options));
        _videoMenu->Menu->Cursor = 0;
        Volatile.Write(ref _videoMenu->Open, 1);
        return true;
    }

    /// <summary>Ends the task and frees the menu.</summary>
    private async Task EndVideoMenu()
    {
        if (!HasVideoMenu())
        {
            return;
        }

        try
        {
            if (IsVideoMenuOpen())
            {
                CancelVideoTask(); // in the middle of the menu, as the game does when a battle ends
                await _framework!.DelayTicks(3, CancellationToken.None);
            }
            else if (!await QuitVideoTask())
            {
                CancelVideoTask();
                await _framework!.DelayTicks(3, CancellationToken.None);
            }

            FreeVideoMenu();
        }
        catch (Exception ex)
        {
            Logger.Error("Removing the pause menu of a video failed.", ex);
        }
    }

    private async Task<bool> QuitVideoTask()
    {
        RequestQuit();
        for (var i = 0; i < VideoMenuEndTicks; i++)
        {
            await _framework!.DelayTicks(1, CancellationToken.None);
            if (IsDone())
            {
                await _framework.DelayTicks(1, CancellationToken.None);
                return true;
            }
        }

        return false;

        unsafe void RequestQuit() => Volatile.Write(ref _videoMenu->Quit, 1);
        unsafe bool IsDone() => Volatile.Read(ref _videoMenu->Done) != 0;
    }

    private unsafe bool HasVideoMenu() => _videoMenu != null && _videoMenu->Menu != null;

    private unsafe void CancelVideoTask()
    {
        var task = _videoTask == null ? null : *_videoTask;
        if (task != null)
        {
            task->IsCancelled = true;
            task->Handle = null;
            *_videoTask = null;
        }
    }

    private unsafe void FreeVideoMenu()
    {
        CancelVideoTask(); // does nothing when the task has ended, because the game has cleared the handle
        if (_videoTask != null)
        {
            _gameFree((nint)_videoTask, sizeof(nint));
            _videoTask = null;
        }

        var menu = _videoMenu->Menu;
        _videoMenu->Menu = null;
        _videoMenu->Open = 0;
        menu->Destroy(true);
        ReleasePauseMenu(PauseCommand.Resume);
        SetPauseRows(PauseRows);
    }

    /// <summary>Writes the native function that opens the menu when it is asked to. Needs <see cref="BuildPauseMenu"/>.</summary>
    private unsafe void BuildVideoMenu()
    {
        if (_pauseMenuState == null || PauseMenuObject.Addresses.Ctor.Value == 0 || GameTask.Addresses.Create.Value == 0)
        {
            Logger.Warning("No pause menu for videos on this game version: their options show in a dialog.");
            return;
        }

        ReadOnlySpan<byte> code =
        [
            // void (state, fiber*)
            0x53,                                     // 00 push rbx
            0x56,                                     // 01 push rsi
            0x48, 0x83, 0xEC, 0x28,                   // 02 sub rsp, 28h
            0x48, 0x8B, 0xD9,                         // 06 mov rbx, rcx
            0x48, 0x8B, 0xF2,                         // 09 mov rsi, rdx
            0x83, 0x7B, 0x14, 0x00,                   // 0C loop: cmp dword [rbx + Quit], 0
            0x75, 0x26,                               // 10 jne end
            0x83, 0x7B, 0x10, 0x00,                   // 12 cmp dword [rbx + Open], 0
            0x74, 0x14,                               // 16 je wait
            0x48, 0x8B, 0x4B, 0x08,                   // 18 mov rcx, [rbx + Menu]
            0x48, 0x8B, 0xD6,                         // 1C mov rdx, rsi
            0x48, 0x8B, 0x01,                         // 1F mov rax, [rcx]
            0xFF, 0x50, 0x10,                         // 22 call [rax + 10h]: shows it until it closes
            0xC7, 0x43, 0x10, 0x00, 0x00, 0x00, 0x00, // 25 mov dword [rbx + Open], 0
            0x48, 0x8B, 0xCE,                         // 2C wait: mov rcx, rsi
            0xBA, 0x01, 0x00, 0x00, 0x00,             // 2F mov edx, 1
            0xFF, 0x13,                               // 34 call [rbx + Wait]
            0xEB, 0xD4,                               // 36 jmp loop
            0xC7, 0x43, 0x18, 0x01, 0x00, 0x00, 0x00, // 38 end: mov dword [rbx + Done], 1
            0x48, 0x83, 0xC4, 0x28,                   // 3F add rsp, 28h
            0x5E,                                     // 43 pop rsi
            0x5B,                                     // 44 pop rbx
            0xC3,                                     // 45 ret
        ];

        // The game cancels a fiber by throwing a C++ exception out of the wait, which has to pass through here.
        ReadOnlySpan<byte> unwind =
        [
            0x01, 0x06, 0x03, 0x00, // version 1, 6 bytes of prolog, 3 codes
            0x06, 0x42,             // sub rsp, 28h
            0x02, 0x60,             // push rsi
            0x01, 0x30,             // push rbx
            0x00, 0x00,
        ];

        var memory = AllocateNear(_pauseRowCount, VideoMenuCode + code.Length);
        if (memory == 0)
        {
            Logger.Warning("Could not allocate the pause menu for videos: their options show in a dialog.");
            return;
        }

        code.CopyTo(new Span<byte>((void*)(memory + VideoMenuCode), code.Length));
        var state = (VideoMenuState*)memory;
        state->Wait = _pauseMenuState->Wait;
        unwind.CopyTo(new Span<byte>(state->UnwindInfo, unwind.Length));
        state->FunctionTable[0] = VideoMenuCode;
        state->FunctionTable[1] = (uint)(VideoMenuCode + code.Length);
        state->FunctionTable[2] = VideoMenuUnwindInfo;
        if (!RtlAddFunctionTable((nint)state->FunctionTable, 1, (ulong)memory))
        {
            Logger.Warning("Could not register the pause menu for videos: their options show in a dialog.");
            return;
        }

        _videoMenu = state;
    }
}
