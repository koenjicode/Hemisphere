# MyHemispherePlugin

A [Hemisphere](https://github.com/koenjicode/Hemisphere) plugin for TEKKEN 8.

## Build

```powershell
dotnet build
```

When `HemisphereGameDir` is set (in `MyHemispherePlugin.csproj` or as an environment variable), the build copies the
plugin to `<TEKKEN 8>\Polaris\Binaries\Win64\Hemisphere\plugins\MyHemispherePlugin`. Start the game to load it: plugins
load at start-up, so close the game before building again. The log is `Hemisphere\Hemisphere.log`.

Without `HemisphereGameDir`, copy everything in `bin\Debug\net10.0` to that folder yourself. The folder name must
match the dll name.
