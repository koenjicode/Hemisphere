using System.Diagnostics.CodeAnalysis;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Plugins;

/// <summary>One plugin's <see cref="IPluginServices"/>: the services of its <see cref="PluginServiceScope"/>, looked up once so
/// that using them every frame costs nothing.</summary>
internal sealed class PluginServices(PluginServiceScope scope) : IPluginServices
{
    public IHemispherePluginInterface Plugin { get; } = Get<IHemispherePluginInterface>(scope);

    public IPluginLog Log { get; } = Get<IPluginLog>(scope);

    public IFramework Framework { get; } = Get<IFramework>(scope);

    public IGame Game { get; } = Get<IGame>(scope);

    public IGameData GameData { get; } = Get<IGameData>(scope);

    public IBattle Battle { get; } = Get<IBattle>(scope);

    public IProfile Profile { get; } = Get<IProfile>(scope);

    public IAudio Audio { get; } = Get<IAudio>(scope);

    public IMainMenu MainMenu { get; } = Get<IMainMenu>(scope);

    public IPracticeMenu PracticeMenu { get; } = Get<IPracticeMenu>(scope);

    public IOptionsMenu OptionsMenu { get; } = Get<IOptionsMenu>(scope);

    public INavBar NavBar { get; } = Get<INavBar>(scope);

    public IModalGui Modal { get; } = Get<IModalGui>(scope);

    public IWidgets Widgets { get; } = Get<IWidgets>(scope);

    public IPadState Pad { get; } = Get<IPadState>(scope);

    public bool TryGetService<T>([NotNullWhen(true)] out T? service) where T : class, IHemisphereService
    {
        service = scope.TryGet(typeof(T)) as T;
        return service is not null;
    }

    private static T Get<T>(PluginServiceScope scope) where T : class => (T)scope.Get(typeof(T), nameof(HemispherePlugin));
}
