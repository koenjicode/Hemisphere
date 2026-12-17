using Hemisphere.Helper;

namespace Hemisphere.Host.Framework;

/// <summary>Turns a plugin's <see cref="HemisphereText"/> into the string to show. Call it when the game asks for the text,
/// not when the plugin hands it over, so the text follows the game's language.</summary>
internal static class HemisphereTextExtensions
{
    /// <summary>The text in the game's current language; null when <paramref name="text"/> is null.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    public static string? Resolve(this HemisphereText? text)
    {
        if (text is null)
        {
            return null;
        }

        // GetText throws on an empty text; show nothing rather than break the game's draw.
        return text.Entries.Count == 0 ? "" : text.GetText(Game.CurrentLanguage);
    }
}
