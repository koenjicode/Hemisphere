# Hemisphere

Hemisphere is a plugin framework for TEKKEN 8, inspired by [Dalamud](https://github.com/goatcorp/Dalamud) for FFXIV.
Plugins are written in C#. They can add menu entries, settings pages, screens and whole game modes, and react to what
happens in a battle.

Hemisphere is loaded by [Ultimate ASI Loader](https://github.com/ThirteenAG/Ultimate-ASI-Loader).

## Example

```csharp
public sealed class MyPlugin : HemispherePlugin
{
    protected override void OnLoad() =>
        MainMenu.AddEntry(MainMenuTabId.Offline, "Say hello", async () => await Modal.ShowMessage("Hello!"));
}
```

## LLM Usage

This codebase uses LLMs in the following areas:

- code assistance with the plugin loader, API and hooks
- reverse engineering assistance with Ghidra, finding functions, offsets and structures
- API test sample plugin
- build configuration
- drafting documentation and comments

I take responsibility for every line of code in Hemisphere.


##### Hemisphere is not affiliated with Bandai Namco Entertainment Inc. (BNEI) in any way.