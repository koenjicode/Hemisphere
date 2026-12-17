using System.Diagnostics.CodeAnalysis;
using Hemisphere.Data;

namespace Hemisphere.Helper;

/// <summary>Text in one or more languages. Hemisphere picks the game's language each time it shows the text, so the text
/// follows the game when its language changes.</summary>
/// <remarks>A string converts to this as English text. Changes to <see cref="Entries"/> show the next time the game draws
/// the text.</remarks>
public sealed class HemisphereText
{
    public Dictionary<GameLanguage, string> Entries { get; init; } = [];

    private const string ErrorText = "HEMI_TEXT_ERROR";

    public HemisphereText()
    {
    }

    public HemisphereText(String text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Entries.Add(GameLanguage.English, text);
    }

    [return: NotNullIfNotNull(nameof(text))]
    public static implicit operator HemisphereText?(string? text)
    {
        return text is null ? null : new HemisphereText(text);
    }

    private bool ShouldUpperCaseLabel(GameLanguage inLanguage)
    {
        return inLanguage is GameLanguage.ChineseSimplified or GameLanguage.ChineseTraditional or GameLanguage.Japanese or GameLanguage.Korean or GameLanguage.Thai ;
    }

    private bool HasEnglish()
    {
        return Entries.ContainsKey(GameLanguage.English);
    }

    /// <summary>
    /// Retrieves the stored text for a specified language if available.
    /// </summary>
    /// <param name="language"></param>
    /// <returns></returns>
    /// <exception cref="Exception"></exception>
    public string GetText(GameLanguage language)
    {
        if (Entries.Count <= 0)
        {
            throw new Exception("No entries found.");
        }

        // If the text is found for the supported language, return it.
        // If the text is not found, check if there's english text present.
        // If english text is present, check what language the game was trying to set, if it's a language that should represent english test in upper case, then upper case it.
        // If english text is not found, return Error and log it.

        if (Entries.GetValueOrDefault(language) is { } languageText)
        {
            return languageText;
        }

        if (!HasEnglish()) return ErrorText;
        var englishText = Entries[GameLanguage.English];
        return ShouldUpperCaseLabel(language) ? englishText.ToUpper() : englishText;
    }

    /// <summary>The English text, or the first one when there is no English; for logs.</summary>
    public override string ToString() =>
        Entries.GetValueOrDefault(GameLanguage.English) ?? Entries.Values.FirstOrDefault() ?? ErrorText;
}
