namespace Hemisphere.Host.Plugins;

/// <summary>A scoped service's part of <see cref="Hemisphere.Plugin.IHemispherePluginInterface.RemoveAll"/>: removes
/// everything the plugin added through it, leaving the service usable.</summary>
internal interface IPluginCleanup
{
    void CleanUp();
}
