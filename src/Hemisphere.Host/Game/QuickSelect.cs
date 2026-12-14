using Hemisphere.Data;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IQuickSelect"/>, over the host-wide <see cref="QuickSelectLists"/>. Disposing it closes the
/// list the plugin has open.</summary>
[ScopedService(typeof(IQuickSelect))]
internal sealed class QuickSelect : IQuickSelect, IDisposable
{
    private readonly QuickSelectLists _lists;
    private readonly Framework _framework;
    private readonly CancellationTokenSource _unloaded = new();

    [ServiceConstructor]
    public QuickSelect(QuickSelectLists lists, Framework framework)
    {
        _lists = lists;
        _framework = framework;
    }

    public Task<Fighter?> ShowCharacterList(CharacterListOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        CheckThread();
        return _lists.ShowCharacters(options, _unloaded.Token);
    }

    public Task<Stage?> ShowStageList(StageListOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        CheckThread();
        return _lists.ShowStages(options, _unloaded.Token);
    }

    private void CheckThread()
    {
        if (!_framework.IsGameThread)
        {
            throw new InvalidOperationException("The lists can only be opened on the game thread. Use IFramework.RunOnGameThread.");
        }
    }

    public void Dispose() => _unloaded.Cancel();
}
