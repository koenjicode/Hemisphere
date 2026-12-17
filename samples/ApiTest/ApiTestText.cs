using Hemisphere.Data;
using Hemisphere.Helper;

namespace ApiTest;

/// <summary>The text of the Localisation test, in every language the game supports.</summary>
internal static class ApiTestText
{
    /// <summary>Text in every language, in the order of <see cref="GameLanguage"/>, with English first.</summary>
    private static HemisphereText T(
        string en, string ar, string zhHans, string zhHant, string fr, string de, string it, string ja, string ko, string pl,
        string ptBR, string ru, string es, string esLA, string th) => new()
    {
        Entries = new()
        {
            [GameLanguage.English] = en,
            [GameLanguage.Arabic] = ar,
            [GameLanguage.ChineseSimplified] = zhHans,
            [GameLanguage.ChineseTraditional] = zhHant,
            [GameLanguage.French] = fr,
            [GameLanguage.German] = de,
            [GameLanguage.Italian] = it,
            [GameLanguage.Japanese] = ja,
            [GameLanguage.Korean] = ko,
            [GameLanguage.Polish] = pl,
            [GameLanguage.PortugueseBrazil] = ptBR,
            [GameLanguage.Russian] = ru,
            [GameLanguage.Spanish] = es,
            [GameLanguage.SpanishLatinAmerica] = esLA,
            [GameLanguage.Thai] = th,
        },
    };

    public static readonly HemisphereText Localisation = T(
        en: "Localisation",
        ar: "الترجمة",
        zhHans: "本地化",
        zhHant: "在地化",
        fr: "Localisation",
        de: "Lokalisierung",
        it: "Localizzazione",
        ja: "ローカライズ",
        ko: "현지화",
        pl: "Lokalizacja",
        ptBR: "Localização",
        ru: "Локализация",
        es: "Localización",
        esLA: "Localización",
        th: "การแปลภาษา");

    /// <summary>Each language names itself, so the modal shows which entry the game picked.</summary>
    public static readonly HemisphereText ModalLanguage = T(
        en: "This modal was written in English.",
        ar: "كُتبت هذه النافذة باللغة العربية.",
        zhHans: "此对话框是用简体中文写的。",
        zhHant: "此對話框是用繁體中文寫的。",
        fr: "Cette fenêtre a été écrite en français.",
        de: "Dieses Fenster wurde auf Deutsch geschrieben.",
        it: "Questa finestra è stata scritta in italiano.",
        ja: "このダイアログは日本語で書かれています。",
        ko: "이 창은 한국어로 작성되었습니다.",
        pl: "To okno zostało napisane po polsku.",
        ptBR: "Esta janela foi escrita em português do Brasil.",
        ru: "Это окно написано на русском языке.",
        es: "Esta ventana se escribió en español de España.",
        esLA: "Esta ventana se escribió en español de Latinoamérica.",
        th: "หน้าต่างนี้เขียนเป็นภาษาไทย");
}
