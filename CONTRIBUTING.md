# Contributing to Hemisphere

Thanks for wanting to help! Bug reports, fixes, new features and better documentation are all welcome.

If you want to make a plugin, you don't need this repository. Start with [Hemisphere Templates](https://github.com/koenjicode/Hemisphere.Templates) instead.

## Before you start

For small fixes, you can go straight to creating a pull request. For a new feature, or a change to how plugins interact with Hemisphere, open an issue first so we can have a discussion before you commit to writing any code.

## Reporting a bug

Say what you did, what happened and which game version you have. Provide your `Hemisphere.log` and `Hemisphere.Bootstrap.log`, which are both in the game's `Hemisphere` folder.

## Building and testing

The [README](README.md#building-and-testing-locally) has the build steps.

To skip copying files by hand, copy `Hemisphere.local.props.example` to `Hemisphere.local.props` and set `HemisphereGameDir` to your TEKKEN 8 folder. New builds will copy the C# side of Hemisphere into the game. Close the game before you build, or the new files can't be copied.

If you changed the C++ code in `native`, you'll also need to copy `Hemisphere.asi` yourself.

Test your change in the game before you open a pull request. Check that the log has no new warnings or errors.

If you changed a signature, check it against your game's exe:

```powershell
dotnet run --project tools/Hemisphere.SigCheck -- "<path to Polaris-Win64-Shipping.exe>"
```

## Code

- Follow the coding style, and build without warnings.
- Everything public in the API must have a comment to help plugin developers.
- Log Hemisphere's own messages with `Logger.Debug`, unless a player needs to see them.
- Put the game's structs, enums and IDs in [PolarisStructs](https://github.com/koenjicode/PolarisStructs).

> [!NOTE]
> If your change needs something new from PolarisStructs, open a pull request in that repository and link the two. Be sure to follow the Contributing guidelines of that project as well.

Only submit code you wrote, or code whose license lets us use it here. Code being public on GitHub doesn't mean we can copy it. If you used someone else's code, link to it in your pull request.

## Pull requests

Keep each pull request to one change, and tell us:

- what it changes and why, with a link to the issue if there is one
- how you tested it, and on which game version
- whether it breaks existing plugins
- where you used an LLM, if you did

Your contribution will be under Hemisphere's [MIT license](LICENSE).