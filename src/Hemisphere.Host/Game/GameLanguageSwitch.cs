using Hemisphere.Data;
using Hemisphere.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary>Switches the game's text language through the game's own apply function, for
/// <see cref="IGame.SetLanguage"/>.</summary>
internal static unsafe class GameLanguageSwitch
{
    private static delegate* unmanaged<SaveData*, void> _apply;
    private static nint* _textManager;

    /// <summary>True when the language can be switched on this game version.</summary>
    internal static bool IsInstalled => _apply != null && _textManager != null;

    internal static void Install(GameAddresses addresses)
    {
        if (!addresses.TryGet(GameAddress.ApplyLanguage, out var apply)
            || !addresses.TryGet(GameAddress.TextManager, out var manager))
        {
            Logger.Warning("No language switch: IGame.SetLanguage will do nothing.");
            return;
        }

        _apply = (delegate* unmanaged<SaveData*, void>)apply;
        _textManager = (nint*)manager;
    }

    /// <summary>The game has loaded its texts and set its own language (from Steam), so a switch now sticks.</summary>
    /// <remarks>The boot sequence (+5D20360) sets the language from Steam and applies it first, then loads the texts; the
    /// text manager sets its loaded flag (+0) last. Its language (+4) matching the save data is a second check.</remarks>
    internal static bool IsReady =>
        IsInstalled
        && *_textManager != 0
        && *(byte*)*_textManager == 1
        && Game.CurrentLanguage != GameLanguage.Unknown
        && *(int*)(*_textManager + 4) == (int)SaveData.Instance()->TextLanguage;

    /// <summary>Switches to <paramref name="language"/>. Game thread only, and only once <see cref="IsReady"/>.</summary>
    internal static void Apply(GameLanguage language)
    {
        var save = SaveData.Instance();
        var value = ToGame(language);
        if (save->TextLanguage == value)
        {
            return;
        }

        var from = Game.CurrentLanguage;
        save->TextLanguage = value;
        _apply(save);
        Logger.Info($"Game language switched from {from} to {language}.");
    }

    private static TextLanguage ToGame(GameLanguage language) => language switch
    {
        GameLanguage.Arabic => TextLanguage.Arabic,
        GameLanguage.German => TextLanguage.German,
        GameLanguage.English => TextLanguage.English,
        GameLanguage.Spanish => TextLanguage.Spanish,
        GameLanguage.SpanishLatinAmerica => TextLanguage.SpanishLatinAmerica,
        GameLanguage.French => TextLanguage.French,
        GameLanguage.Italian => TextLanguage.Italian,
        GameLanguage.Japanese => TextLanguage.Japanese,
        GameLanguage.Korean => TextLanguage.Korean,
        GameLanguage.Polish => TextLanguage.Polish,
        GameLanguage.PortugueseBrazil => TextLanguage.PortugueseBrazil,
        GameLanguage.Russian => TextLanguage.Russian,
        GameLanguage.Thai => TextLanguage.Thai,
        GameLanguage.ChineseSimplified => TextLanguage.ChineseSimplified,
        GameLanguage.ChineseTraditional => TextLanguage.ChineseTraditional,
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Not a language the game has."),
    };
}
