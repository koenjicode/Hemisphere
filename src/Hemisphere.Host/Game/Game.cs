using System.Diagnostics;
using Hemisphere.Data;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary><see cref="IGame"/>, read from the game each time except for the version.</summary>
[ScopedService(typeof(IGame))]
internal sealed unsafe class Game : IGame
{
    private static readonly Lazy<string> ExeVersion = new(ReadVersion);

    private readonly MainMenuHooks _mainMenu;

    [ServiceConstructor]
    public Game(MainMenuHooks mainMenu) => _mainMenu = mainMenu;

    public GameLanguage TextLanguage => Read().Language;

    public string LanguageCode => Read().Code;

    public bool IsOnline => _mainMenu.IsOnline();

    public string Version => ExeVersion.Value;

    private static (GameLanguage Language, string Code) Read()
    {
        var save = SaveData.Addresses.Instance.Value == 0 ? null : SaveData.Instance();
        return save == null
            ? (GameLanguage.Unknown, string.Empty)
            : save->TextLanguage switch
            {
                PolarisStructs.Tekken.Data.TextLanguage.Arabic => (GameLanguage.Arabic, "ar"),
                PolarisStructs.Tekken.Data.TextLanguage.German => (GameLanguage.German, "de"),
                PolarisStructs.Tekken.Data.TextLanguage.English => (GameLanguage.English, "en"),
                PolarisStructs.Tekken.Data.TextLanguage.Spanish => (GameLanguage.Spanish, "es"),
                PolarisStructs.Tekken.Data.TextLanguage.SpanishLatinAmerica => (GameLanguage.SpanishLatinAmerica, "es-419"),
                PolarisStructs.Tekken.Data.TextLanguage.French => (GameLanguage.French, "fr"),
                PolarisStructs.Tekken.Data.TextLanguage.Italian => (GameLanguage.Italian, "it"),
                PolarisStructs.Tekken.Data.TextLanguage.Japanese => (GameLanguage.Japanese, "ja"),
                PolarisStructs.Tekken.Data.TextLanguage.Korean => (GameLanguage.Korean, "ko"),
                PolarisStructs.Tekken.Data.TextLanguage.Polish => (GameLanguage.Polish, "pl"),
                PolarisStructs.Tekken.Data.TextLanguage.PortugueseBrazil => (GameLanguage.PortugueseBrazil, "pt-BR"),
                PolarisStructs.Tekken.Data.TextLanguage.Russian => (GameLanguage.Russian, "ru"),
                PolarisStructs.Tekken.Data.TextLanguage.Thai => (GameLanguage.Thai, "th"),
                PolarisStructs.Tekken.Data.TextLanguage.ChineseSimplified => (GameLanguage.ChineseSimplified, "zh-Hans"),
                PolarisStructs.Tekken.Data.TextLanguage.ChineseTraditional => (GameLanguage.ChineseTraditional, "zh-Hant"),
                _ => (GameLanguage.Unknown, string.Empty),
            };
    }

    /// <summary>The product version in the exe's file details.</summary>
    private static string ReadVersion()
    {
        try
        {
            return Environment.ProcessPath is { } path
                ? FileVersionInfo.GetVersionInfo(path).ProductVersion?.Trim() ?? string.Empty
                : string.Empty;
        }
        catch (FileNotFoundException)
        {
            return string.Empty;
        }
    }
}
