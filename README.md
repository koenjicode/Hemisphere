# Hemisphere

Hemisphere is a plugin framework for TEKKEN 8, inspired by [Dalamud](https://github.com/goatcorp/Dalamud) for FFXIV.
Plugins are written in C#. They can add menu entries, settings pages, screens and whole game modes, and react to what
happens in a battle.

Hemisphere is loaded by [Ultimate ASI Loader](https://github.com/ThirteenAG/Ultimate-ASI-Loader).

```csharp
public sealed class MyPlugin : HemispherePlugin
{
    protected override void OnLoad() =>
        MainMenu.AddEntry(MainMenuTabId.Offline, "Say hello", async () => await Modal.ShowMessage("Hello!"));
}
```

Hemisphere is not affiliated with Bandai Namco. It is released under the [MIT
License](https://github.com/koenjicode/Hemisphere/blob/main/LICENSE).
