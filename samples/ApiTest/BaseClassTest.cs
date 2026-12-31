namespace ApiTest;

/// <summary>A third plugin in the ApiTest assembly that tries <see cref="HemispherePlugin"/>: its services, each method to
/// override, and a static <see cref="PluginServiceAttribute"/> property. Results go to <c>Hemisphere.log</c> as PASS or
/// FAIL.</summary>
/// <remarks>Expected: "OnLoad", "OnScreenOpened" and "OnUpdate" at start-up, "OnScreenClosed" on the next screen, "OnBattleStarted",
/// "OnBattleFrame", "OnRoundStarted" and "OnBattleEnded" in the first battle, and "OnUnload" when API Test is turned off or reloaded.</remarks>
public sealed class BaseClassTest : HemispherePlugin
{
    [PluginService] private static IGameMemory Memory { get; set; } = null!;

    private readonly HashSet<string> _seen = [];
    private readonly bool _servicesInConstructor;
    private bool _loaded;

    public BaseClassTest()
    {
        _servicesInConstructor = Services.Log is not null && Memory is not null;
    }

    protected override void OnLoad()
    {
        _loaded = true;
        Check("OnLoad", Framework.IsGameThread);
        Check("services in the constructor", _servicesInConstructor);
        Check("static [PluginService]", Memory is not null);
        Check("TryGetService", Services.TryGetService<IGameMemory>(out var memory) && ReferenceEquals(memory, Memory));
        Check($"name from the project file ({Plugin.Name})", Plugin.Name == "API Test");
    }

    protected override void OnUnload() => Check("OnUnload", Framework.IsGameThread);

    protected override void OnUpdate(FrameworkUpdate update) => Check("OnUpdate", _loaded);

    protected override void OnBattleFrame(BattleFrameUpdate frame) => Check("OnBattleFrame", Battle.GameMode is not null);

    protected override void OnBattleStarted() => Check("OnBattleStarted", !_seen.Contains("OnRoundStarted"));

    protected override void OnBattleEnded(BattleEndedEvent result) => Check("OnBattleEnded", _seen.Contains("OnBattleStarted"));

    protected override void OnRoundStarted(int round) => Check("OnRoundStarted", round >= 1);

    protected override void OnScreenOpened(GameScreen screen) => Check("OnScreenOpened", screen == Game.CurrentScreen);

    protected override void OnScreenClosed(GameScreen screen) => Check("OnScreenClosed", _seen.Contains("OnScreenOpened"));

    // Logs each check the first time only, as some of these run every frame.
    private void Check(string what, bool passed)
    {
        if (_seen.Add(what))
        {
            Log.Info($"{(passed ? "PASS" : "FAIL")} base class: {what}");
        }
    }
}
