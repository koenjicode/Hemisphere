using Hemisphere.GameModes;
using Hemisphere.Host.Framework;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Hooking;

/// <summary>A screen a custom game mode asked for.</summary>
internal abstract class ModeStep
{
    public abstract void Cancel();

    internal sealed class Difficulty : ModeStep<ModeDifficulty?>;

    internal sealed class CharacterSelect(bool showSideSelect) : ModeStep<CharacterPick?>
    {
        public bool ShowSideSelect { get; } = showSideSelect;
    }

    /// <param name="path">The full path of the file.</param>
    /// <param name="setup">How to play it.</param>
    internal sealed class Video(string path, VideoSetup setup) : ModeStep<bool>
    {
        public string Path { get; } = path;

        public VideoSetup Setup { get; } = setup;
    }

    internal sealed class Battle(BattleOptions options, BattleSetup setup) : ModeStep<bool>
    {
        public BattleOptions Options { get; } = options;

        public BattleSetup Setup { get; } = setup;

        /// <summary>The plugin wants to know when the match is decided.</summary>
        public bool HasHandler => Setup.OnCompleted is not null || Setup.OnCompletedAsync is not null;

        /// <summary>What the plugin ended the match with; not set for a rematch.</summary>
        public MatchEnding? Ended { get; set; }

        /// <summary>When the game reports no choice, it is setting up a rematch.</summary>
        public bool IsRematching { get; set; }
    }
}

/// <inheritdoc/>
internal abstract class ModeStep<T> : ModeStep
{
    // Asynchronous: results are set inside the game's sequence update, and the mode must not run there.
    private readonly TaskCompletionSource<T> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<T> Task => _completion.Task;

    public void Complete(T result) => _completion.TrySetResult(result);

    public override void Cancel() => _completion.TrySetCanceled();
}

/// <summary>
/// A running custom game mode, as <see cref="GameFlowHooks"/> sees it. It asks for one screen at a time
/// (<see cref="Pending"/>); while it has not asked for the next one, the game's sequence is held. Game thread only.
/// </summary>
internal sealed class ModeSession(string id, CustomGameModes owner, IPluginLog log)
{
    private readonly CancellationTokenSource _ended = new();

    public string Id { get; } = id;

    /// <summary>The service of the mode's plugin; runs the handlers that decide how the mode's matches end.</summary>
    public CustomGameModes Owner { get; } = owner;

    public IPluginLog Log { get; } = log;

    /// <summary>Cancelled when the session ends.</summary>
    public CancellationToken Ended => _ended.Token;

    /// <summary>The next screen to open.</summary>
    public ModeStep? Pending { get; set; }

    /// <summary>The screen that is open, or the first one while the base mode is starting.</summary>
    public ModeStep? Current { get; set; }

    /// <summary>The main menu was told to start the base mode.</summary>
    public bool Launched { get; set; }

    /// <summary>The base mode's sequence; 0 until it starts.</summary>
    public nint Sequence { get; set; }

    /// <summary>The last screen is done and the sequence waits for <see cref="Pending"/>, or a video plays, which is not a screen
    /// of the game's.</summary>
    public bool IsHolding { get; set; }

    /// <summary>The mode returned, or the player left it after a match; go to the main menu.</summary>
    public bool ExitRequested { get; set; }

    /// <summary>The first screen is a battle: its match is filled in on the sequence's first update.</summary>
    public bool FillOnUpdate { get; set; }

    /// <summary>The difficulty as last seen: 0 easy, 1 normal, 2 hard. Plugins may read it from any thread.</summary>
    public volatile int Difficulty = 1;

    /// <summary>Whether player 1 won the last match, or the last round of the current one. Null until that is
    /// decided.</summary>
    public bool? PlayerWon { get; set; }

    /// <summary>The player's own saved Arcade difficulty, to put back.</summary>
    public int? SavedDifficulty { get; set; }

    /// <summary>Cancels the screen the mode is waiting for, if any, and <see cref="Ended"/>.</summary>
    public void End()
    {
        IsHolding = false;
        Pending?.Cancel();
        Current?.Cancel();
        Pending = null;
        Current = null;
        _ended.Cancel();
    }
}
