# Hemisphere.Plugin.Sdk

The MSBuild SDK for [Hemisphere](https://github.com/koenjicode/Hemisphere) plugins. Hemisphere is a plugin framework for
TEKKEN 8, and its plugins are written in C#.

The easiest way to start is with the template:

```powershell
dotnet new install Hemisphere.Templates@0.1.0-beta.1
dotnet new hemisphere-plugin -n MyPlugin
```

To use the SDK in a project of your own, name it in the project file:

```xml
<Project Sdk="Hemisphere.Plugin.Sdk/x.y.z">
  <PropertyGroup>
    <HemisphereGameDir>C:\Program Files (x86)\Steam\steamapps\common\TEKKEN 8</HemisphereGameDir>
  </PropertyGroup>
</Project>
```

It sets up .NET 10 for x64, references Hemisphere.API and PolarisStructs, and copies each build into the game's
`Hemisphere/plugins` folder when `HemisphereGameDir` is set.

You need the .NET 10 SDK, and the game with Hemisphere installed to run a plugin.

Hemisphere is not affiliated with Bandai Namco.
