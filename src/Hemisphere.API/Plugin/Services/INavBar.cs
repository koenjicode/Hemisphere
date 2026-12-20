using Hemisphere.Helper;

namespace Hemisphere.Plugin.Services;

/// <summary>Adds button prompts to the navigation bar along the bottom of the screen (the game's "button help").</summary>
/// <remarks>
/// The bar is shared by every screen, and each screen fills it with its own prompts whenever its state changes.
/// Plugin entries are added after the game's own each time the game redraws the bar, on every screen where the
/// entry's <see cref="NavBarEntryOptions.ShowWhen"/> check passes. Changes to an entry show the next time the game
/// redraws the bar.
/// <para>
/// The bar only draws: to act on the button, read it through <see cref="IPadState"/> while
/// <see cref="INavBarEntry.IsShown"/> is true. Entries are removed when disposed or when the plugin unloads.
/// </para>
/// </remarks>
public interface INavBar : IHemisphereService
{
    /// <summary>Removes every nav bar button this plugin added. The service stays usable.</summary>
    void RemoveAll();

    /// <summary>Adds a prompt to the navigation bar.</summary>
    INavBarEntry AddEntry(NavBarEntryOptions options);
}

/// <summary>What a new navigation bar entry looks like and where it shows.</summary>
public sealed class NavBarEntryOptions
{
    /// <summary>Button glyph drawn before the text.</summary>
    public required NavBarIcon Icon { get; init; }

    /// <summary>Text shown next to the icon.</summary>
    public required HemisphereText Text { get; init; }

    /// <summary>Called on the game thread each time the game redraws the bar; the entry shows only when it returns
    /// true. When null the entry shows on every screen that has the bar.</summary>
    /// <remarks>An exception thrown by the check is logged and hides the entry for that redraw.</remarks>
    public Func<NavBarContext, bool>? ShowWhen { get; init; }
}

/// <summary>An entry added through <see cref="INavBar"/>. Dispose it to remove it.</summary>
public interface INavBarEntry : IDisposable
{
    /// <summary>See <see cref="NavBarEntryOptions.Icon"/>.</summary>
    NavBarIcon Icon { get; set; }

    /// <summary>See <see cref="NavBarEntryOptions.Text"/>.</summary>
    HemisphereText Text { get; set; }

    /// <summary>See <see cref="NavBarEntryOptions.ShowWhen"/>.</summary>
    Func<NavBarContext, bool>? ShowWhen { get; set; }

    /// <summary>When false the entry is never shown. True by default.</summary>
    bool Visible { get; set; }

    /// <summary>True while the entry is on the bar: drawn by the last redraw, and the bar is visible.</summary>
    bool IsShown { get; }
}

/// <summary>What the game is showing on the navigation bar, for <see cref="NavBarEntryOptions.ShowWhen"/>.</summary>
/// <remarks>The bar has no screen id of its own; Hemisphere works it out from how the game filled the bar.</remarks>
public sealed class NavBarContext(
    NavBarScreen screen,
    string? presetName,
    uint? presetId,
    IReadOnlyList<NavBarGameEntry> gameEntries)
{
    /// <summary>The screen that filled the bar, when Hemisphere recognizes it.</summary>
    public NavBarScreen Screen { get; } = screen;

    /// <summary>Name of the game's preset the screen used, such as <c>practice_help_01</c>; null when the screen built
    /// its prompts itself or used a preset by id only.</summary>
    public string? PresetName { get; } = presetName;

    /// <summary>Id (name hash) of the game's preset the screen used; null when the screen built its prompts itself.</summary>
    public uint? PresetId { get; } = presetId;

    /// <summary>The game's own prompts on the bar right now.</summary>
    public IReadOnlyList<NavBarGameEntry> GameEntries { get; } = gameEntries;

    /// <summary>True when one of the game's prompts uses this text id, such as <c>TEXT_000_UI_MAINMENU_144</c>.</summary>
    public bool HasText(string textId)
    {
        foreach (var entry in GameEntries)
        {
            if (entry.TextId == textId)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Screens Hemisphere recognizes on the navigation bar.</summary>
public enum NavBarScreen
{
    /// <summary>Not recognized; use <see cref="NavBarContext.PresetName"/> or <see cref="NavBarContext.GameEntries"/>.</summary>
    Unknown,

    /// <summary>The main menu (tabs, menus and its bottom bar).</summary>
    MainMenu,
}

/// <summary>One of the game's own prompts on the navigation bar.</summary>
/// <param name="Icon">Its glyph.</param>
/// <param name="TextId">Its game text id, such as <c>TEXT_000_UI_COMMON_GUIDE_DECIDE_001</c>.</param>
public readonly record struct NavBarGameEntry(NavBarIcon Icon, string TextId);

/// <summary>Button glyphs the navigation bar can draw; the game picks the glyph for the current controller or
/// keyboard. Values are the game's own.</summary>
public enum NavBarIcon
{
    None = 0,
    Decide = 1,
    Cancel = 2,
    DecideOrCancel = 3,
    Use = 4,
    Detail = 5,
    UseOrDetail = 6,
    LeftOrRightBumper = 7,
    LeftAndRightBumper = 8,
    LeftBumper = 9,
    RightBumper = 10,
    LeftTrigger = 11,
    RightTrigger = 12,
    LeftOrRightTrigger = 13,
    Menu = 14,
    View = 15,
    ViewAndDecide = 16,
    ViewAndCancel = 17,
    ViewAndUse = 18,
    ViewAndDetail = 19,
    ViewAndLeftBumper = 20,
    ViewAndRightBumper = 21,
    ViewAndMenu = 22,
    ViewAndLeftStick = 23,
    ViewAndRightStick = 24,
    Up = 25,
    Down = 26,
    Left = 27,
    Right = 28,
    UpDown = 29,
    LeftRight = 30,
    AllDirections = 31,
    LeftStick = 32,
    RightStick = 33,
    LeftStickButton = 34,
    RightStickButton = 35,
    ViewAndLeftTrigger = 36,
    LeftOrRightStickButton = 38,
    ViewAndRightTrigger = 39,
}
