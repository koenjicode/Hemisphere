namespace Hemisphere.Host.Plugins;

/// <summary>One plugin's <see cref="IPluginContext"/>: a view over its <see cref="PluginServiceScope"/>.</summary>
internal sealed class PluginContext(string directory, PluginServiceScope scope) : IPluginContext
{
    public string PluginDirectory { get; } = directory;

    public IPluginLog Log => GetService<IPluginLog>();

    public IFramework Framework => GetService<IFramework>();

    public IHookService Hooks => GetService<IHookService>();

    public ISigScanner Scanner => GetService<ISigScanner>();

    public IGameAddresses Addresses => GetService<IGameAddresses>();

    public T GetService<T>() where T : class, IHemisphereService =>
        (T)scope.Get(typeof(T), $"{nameof(GetService)}<{typeof(T).Name}>");
}
