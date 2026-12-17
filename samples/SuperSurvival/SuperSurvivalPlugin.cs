using Hemisphere;
using Hemisphere.Data;
using Hemisphere.Helper;
using Hemisphere.IoC;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace SuperSurvival;

/// <summary>Adds Super Survival to the Offline tab of the main menu.</summary>
public sealed class SuperSurvivalPlugin : IHemispherePlugin
{
    [PluginService] private IPluginLog Log { get; set; } = null!;
    [PluginService] private IMainMenu MainMenu { get; set; } = null!;
    [PluginService] private ICustomGameModes CustomGameModes { get; set; } = null!;
    
    [PluginService] private IGame Game { get; set; } = null!;
    [PluginService] private IGameData GameData { get; set; } = null!;
    [PluginService] private IUnlocks Unlocks { get; set; } = null!;
    [PluginService] private IModalGui Modal { get; set; } = null!;
    [PluginService] IHemispherePluginInterface Plugin { get; set; } = null!;

    private IMainMenuEntry? _menuEntry;
    
    private const string SeenKey = "mark-seen";

    // AI Machine Translations for all other text fields.
    // TODO: Provide default translation agent behaviour.
    // For labels, LLM should not include Japanese, Korean, Thai or Chinese. The english text will be used and represented in uppercase.
    // For descriptions however they can be translated as intended but if the game mode is referenced in the description it should also use the english text.
    private readonly HemisphereText _survivalLabel = new()
    {
        Entries =
        {
            [GameLanguage.Arabic] = "وضع البقاء الفائق",
            [GameLanguage.English] = "Super Survival Mode",
            [GameLanguage.French] = "Mode de survie extrême",
            [GameLanguage.German] = "Super-Überlebensmodus",
            [GameLanguage.Italian] = "Modalità sopravvivenza estrema",
            [GameLanguage.Polish] = "Tryb superprzetrwania",
            [GameLanguage.PortugueseBrazil] = "Modo de Sobrevivência Extrema",
            [GameLanguage.Russian] = "Режим супервыживания",
            [GameLanguage.Spanish] = "Modo de supervivencia extrema",
            [GameLanguage.SpanishLatinAmerica] = "Modo de supervivencia extrema",
        }
    };
    
    // AI Machine Translations for all other text fields.
    private readonly HemisphereText _survivalDescription = new()
    {
        Entries =
        {
            [GameLanguage.Arabic] = "قاتل موجات لا هوادة فيها من الأشباح ووحدات المعالجة المركزية حتى النهاية.",
            [GameLanguage.ChineseSimplified] = "与一波又一波的幽灵和电脑对手战斗，直到最后一刻。",
            [GameLanguage.ChineseTraditional] = "與一波又一波的幽靈和電腦對手戰鬥，直到最後一刻。",
            [GameLanguage.English] = "Fight relentless waves of ghosts and CPUs until the very end.",
            [GameLanguage.French] = "Affrontez des vagues incessantes de fantômes et d'adversaires contrôlés par l'ordinateur jusqu'au bout.",
            [GameLanguage.German] = "Kämpfe bis zum bitteren Ende gegen unaufhörliche Wellen aus Geistern und CPU-Gegnern.",
            [GameLanguage.Italian] = "Affronta ondate incessanti di fantasmi e avversari controllati dalla CPU fino alla fine.",
            [GameLanguage.Japanese] = "絶え間なく押し寄せるゴーストやCPUとの戦いに、最後まで挑め。",
            [GameLanguage.Korean] = "끝없이 몰려오는 유령과 CPU 상대에 맞서 최후까지 싸우세요.",
            [GameLanguage.Polish] = "Walczyć z nieustannymi falami duchów i przeciwników sterowanych przez CPU aż do samego końca.",
            [GameLanguage.PortugueseBrazil] = "Enfrente ondas implacáveis de fantasmas e adversários controlados pela CPU até o fim.",
            [GameLanguage.Russian] = "Сражайтесь с бесконечными волнами призраков и противников под управлением ИИ до самого конца.",
            [GameLanguage.Spanish] = "Enfréntate a implacables oleadas de fantasmas y rivales controlados por la CPU hasta el mismísimo final.",
            [GameLanguage.SpanishLatinAmerica] = "Enfréntate a implacables oleadas de fantasmas y rivales controlados por la CPU hasta el mismísimo final.",
            [GameLanguage.Thai] = "ต่อสู้กับฝูงผีและคู่ต่อสู้ที่ควบคุมโดย CPU ที่ถาโถมเข้ามาอย่างไม่หยุดยั้งจนถึงที่สุด."
        }
    };

    public string Name => "Super Survival";

    private void OnMenuHovered()
    {
        Plugin.SetKey(SeenKey, true);
        _menuEntry!.ShowNewIcon = false;
    }
    
    private void BindTest(GameLanguage obj)
    {
        Log.Info($"Language has been updated to {Game.Language}");
    }

    public void Initialize(IHemispherePluginInterface pluginInterface)
    {
        var survivalMode = new SuperSurvivalMode(Plugin, GameData, Unlocks, Modal, Log);

        Log.Info($"Playing in {Game.Language}, label text has {_survivalLabel.Entries.Count} entries.");

        _menuEntry = MainMenu.AddEntry(MainMenuTabId.Offline, new MainMenuEntryOptions
        {
            Label = _survivalLabel,
            Description = _survivalDescription,
            ShowNewIcon = !Plugin.GetKey(SeenKey, false),
        });
        
        _menuEntry.OnHovered += OnMenuHovered;
        _menuEntry.OnTriggered += () => _ = CustomGameModes.Start(survivalMode);
    }

    public void Dispose() => _menuEntry?.Dispose();
}
