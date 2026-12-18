using System.Diagnostics;
using Hemisphere.Data;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary><see cref="IGame"/>, read from the game each time except for the version.</summary>
[ScopedService(typeof(IGame))]
internal sealed unsafe class Game : IGame, IDisposable
{
    private static readonly Lazy<string> ExeVersion = new(ReadVersion);

    private readonly MainMenuHooks _mainMenu;
    private readonly IFramework _framework;
    private readonly Lock _gate = new();
    private GameLanguage? _pendingLanguage;
    private bool _waiting;

    [ServiceConstructor]
    public Game(MainMenuHooks mainMenu, IFramework framework)
    {
        _mainMenu = mainMenu;
        _framework = framework;
    }

    public GameLanguage Language => Read().Language;

    public string LanguageCode => Read().Code;

    public bool IsConnectedOnline => _mainMenu.IsOnline();

    public string Version => ExeVersion.Value;

    public bool IsLanguageReady => GameLanguageSwitch.IsReady;

    public void SetLanguage(GameLanguage language)
    {
        if (language == GameLanguage.Unknown || !Enum.IsDefined(language))
        {
            throw new ArgumentOutOfRangeException(nameof(language), language, "Not a language the game has.");
        }

        if (!GameLanguageSwitch.IsInstalled)
        {
            Logger.Warning($"Can't switch the game language to {language} on this game version.");
            return;
        }

        lock (_gate)
        {
            _pendingLanguage = language;
            if (_waiting)
            {
                return;
            }

            // Applied from the frame handler, so on the game thread's own stack and only once the game is ready.
            _waiting = true;
            _framework.Update += ApplyPending;
        }
    }

    public void Dispose() => _framework.Update -= ApplyPending;

    private void ApplyPending(FrameworkUpdate _)
    {
        if (!GameLanguageSwitch.IsReady)
        {
            return;
        }

        GameLanguage language;
        lock (_gate)
        {
            if (_pendingLanguage is not { } pending)
            {
                return;
            }

            language = pending;
            _pendingLanguage = null;
            _waiting = false;
            _framework.Update -= ApplyPending;
        }

        GameLanguageSwitch.Apply(language);
    }

    /// <summary>The game's language right now, for code without an <see cref="IGame"/>, such as hooks.</summary>
    internal static GameLanguage CurrentLanguage => Read().Language;

    private static (GameLanguage Language, string Code) Read()
    {
        var save = SaveData.Addresses.Instance.Value == 0 ? null : SaveData.Instance();
        return save == null
            ? (GameLanguage.Unknown, string.Empty)
            : save->TextLanguage switch
            {
                TextLanguage.Arabic => (GameLanguage.Arabic, "ar"),
                TextLanguage.German => (GameLanguage.German, "de"),
                TextLanguage.English => (GameLanguage.English, "en"),
                TextLanguage.Spanish => (GameLanguage.Spanish, "es"),
                TextLanguage.SpanishLatinAmerica => (GameLanguage.SpanishLatinAmerica, "es-419"),
                TextLanguage.French => (GameLanguage.French, "fr"),
                TextLanguage.Italian => (GameLanguage.Italian, "it"),
                TextLanguage.Japanese => (GameLanguage.Japanese, "ja"),
                TextLanguage.Korean => (GameLanguage.Korean, "ko"),
                TextLanguage.Polish => (GameLanguage.Polish, "pl"),
                TextLanguage.PortugueseBrazil => (GameLanguage.PortugueseBrazil, "pt-BR"),
                TextLanguage.Russian => (GameLanguage.Russian, "ru"),
                TextLanguage.Thai => (GameLanguage.Thai, "th"),
                TextLanguage.ChineseSimplified => (GameLanguage.ChineseSimplified, "zh-Hans"),
                TextLanguage.ChineseTraditional => (GameLanguage.ChineseTraditional, "zh-Hant"),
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
