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

    internal sealed class Battle(BattleOptions options, BattleUi ui) : ModeStep<AfterBattleChoice>
    {
        public BattleOptions Options { get; } = options;

        public BattleUi Ui { get; } = ui;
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
internal sealed class ModeSession(string id, IPluginLog log)
{
    private readonly CancellationTokenSource _ended = new();

    public string Id { get; } = id;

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

    /// <summary>The last screen is done and the sequence waits for <see cref="Pending"/>.</summary>
    public bool IsHolding { get; set; }

    /// <summary>The mode returned; go to the main menu.</summary>
    public bool ExitRequested { get; set; }

    /// <summary>The first screen is a battle: its match is filled in on the sequence's first update.</summary>
    public bool FillOnUpdate { get; set; }

    /// <summary>The difficulty as last seen: 0 easy, 1 normal, 2 hard. Plugins may read it from any thread.</summary>
    public volatile int Difficulty = 1;

    /// <summary>The health in the last match, as of its last fighting frame. Plugins may read it from any thread.</summary>
    public volatile BattleResult? LastBattle;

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
