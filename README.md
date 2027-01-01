# Hemisphere

Hemisphere is a plugin development framework for TEKKEN 8. It provides native interoperability with the game, letting you add additional content or quality-of-life features through plugins.

## Installation (For Users)

Installing requires:
- [.NET 10 Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
- [Ultimate ASI Loader](https://github.com/ThirteenAG/Ultimate-ASI-Loader)

Download the .NET 10 Runtime and install its contents.

Then download `Ultimate-ASI-Loader-NoPDB_x64.zip`; you can grab the latest version [here](https://github.com/ThirteenAG/Ultimate-ASI-Loader/releases). 

And finally, download the latest release of Hemisphere available [here](https://github.com/koenjicode/Hemisphere/releases).

> [!WARNING]
> Plugins are programs. They run with the same access to your PC as you have, and Hemisphere can't limit what they do. Only install plugins from people you trust, and don't run the game as administrator, as plugins would get those rights too.

## Plugin Development

If you're interested in developing plugins, please look at [Hemisphere Templates](https://github.com/koenjicode/Hemisphere.Templates).

## Building and testing locally

To build Hemisphere, you'll need:

- Windows x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)
- [CMake](https://cmake.org/download/) 3.25 or later
- Visual Studio 2022 with the **Desktop development with C++** workload

Clone Hemisphere and [PolarisStructs](https://github.com/koenjicode/PolarisStructs) next to each other:

```powershell
git clone https://github.com/koenjicode/PolarisStructs.git
git clone https://github.com/koenjicode/Hemisphere.git
cd Hemisphere
```

Then configure once and build:

```powershell
cmake --preset default
cmake --build --preset release
```

Fresh builds go into `releases`. Copy `Hemisphere.asi` and the `Hemisphere` folder from there into `TEKKEN 8\Polaris\Binaries\Win64`, next to Ultimate ASI Loader.

## Contributing

Contributions are welcome! Before you open a pull request, please read the [contribution guidelines](CONTRIBUTING.md).

## AI/LLM Usage

LLMs are used in the following areas:

- code assistance with the plugin loader, API and hooks
- reverse engineering assistance with Ghidra, finding functions, offsets and structures
- drafting documentation and comments
- build configuration

Every change that goes into Hemisphere is reviewed and I take responsibility for what gets merged.

##### Hemisphere is not affiliated with Bandai Namco Entertainment Inc. (BNEI) in any way.