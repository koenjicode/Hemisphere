using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary>A name looked up each time, so that it follows the game's language and works once the texts are loaded.</summary>
internal sealed class LocalisedName(Framework framework, string textId, string fallback)
{
    private const string NoText = "NULL";

    private volatile string? _last;

    public string Get()
    {
        if (framework.IsGameThread && textId.Length > 0 && textId != NoText && Find() is { Length: > 0 } name)
        {
            _last = name;
        }

        return _last ?? fallback;
    }

    private unsafe string? Find()
    {
        if (TextManager.Addresses.Instance.Value == 0 || TextManager.Addresses.GetText.Value == 0
            || PolarisStructs.Unreal.Core.FText.Addresses.GetString.Value == 0)
        {
            return null;
        }

        var texts = TextManager.Instance();
        return texts == null ? null : texts->GetText(textId);
    }
}
