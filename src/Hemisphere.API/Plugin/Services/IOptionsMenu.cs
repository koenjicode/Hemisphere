using Hemisphere.Helper;

namespace Hemisphere.Plugin.Services;

/// <summary>Adds rows to the pages of the game's Options menu, hides the game's own rows, and adds pages of the plugin's own to
/// the top Options list.</summary>
/// <remarks>
/// Pages and rows are known by their text keys, which do not change with the language: <see cref="OptionPageKey"/> and
/// <see cref="OptionRowKey"/> name the common ones. The game keeps several versions of most pages (by platform, and by
/// where Options was opened from); a page key means all of them.
/// <para>Rows show the next time the page opens. Values live in the plugin: a row shows <see cref="IOptionRow.Value"/>,
/// reports changes through its handler, and the plugin saves them itself. Restore Default Settings on a page also sets the
/// plugin's rows there back to their default value.</para>
/// <para>Rows are removed when disposed or when the plugin unloads.</para>
/// </remarks>
public interface IOptionsMenu : IHemisphereService
{
    /// <summary>A page of the Options menu, by the text key of its title.</summary>
    /// <param name="titleKey">An <see cref="OptionPageKey"/>, or the title's text key from the game's text tables.</param>
    IOptionPage Page(string titleKey);

    /// <summary>Adds an entry to the top Options list (beside Game Option Settings, Player Settings, ...) that opens a page of the
    /// plugin's own. The page looks like the game's settings pages and takes the same rows; Cancel goes back to the list.</summary>
    /// <remarks>The entry shows the next time the list opens, and is removed when the page is disposed or the plugin unloads.
    /// A page that is open then closes. Plugin pages are used with the pad or keyboard.</remarks>
    IOptionPluginPage AddPage(OptionPageOptions options);

    /// <summary>Adds the plugin's settings page, which opens when the player chooses Plugin Settings on the Hemisphere Plugins
    /// page. It is the same kind of page as <see cref="AddPage"/> makes, without an entry in the Options list; Cancel goes back to
    /// Hemisphere Plugins.</summary>
    /// <param name="title">The page's title, usually the plugin's name.</param>
    /// <remarks>These pages need the game's Options menu, so Plugin Settings opens them only when Hemisphere Plugins was opened
    /// from Options. From the Practice menu it opens <see cref="IHemispherePluginInterface.OpenSettings"/> when that is set, and
    /// is left out when it is not.</remarks>
    /// <exception cref="InvalidOperationException">The plugin already has one.</exception>
    IOptionPluginPage AddSettingsPage(HemisphereText title);
}

/// <summary>A plugin's own page, opened from its entry in the top Options list or from Hemisphere Plugins.</summary>
public interface IOptionPluginPage : IOptionPage, IDisposable
{
    /// <summary>Raised on the game thread when the page has opened.</summary>
    event Action? Opened;
}

/// <summary>A plugin page and its entry in the top Options list.</summary>
public sealed class OptionPageOptions
{
    /// <summary>Text of the entry in the list, also the page's title.</summary>
    public required HemisphereText Title { get; init; }

    /// <summary>Text shown at the bottom while the cursor is on the entry. Empty when not set.</summary>
    public HemisphereText? Description { get; init; }

    /// <summary>The entry of the list this one goes just before, by its text key (<see cref="OptionTopKey"/>). When that entry is
    /// not in the list, the entry goes at the end. Entries that go before the same one keep the order they were added in.</summary>
    public string InsertBefore { get; init; } = OptionTopKey.EndUserLicense;
}

/// <summary>One page of the Options menu, in all its versions.</summary>
public interface IOptionPage
{
    /// <summary>The text key of the page's title.</summary>
    string Key { get; }

    /// <summary>Adds a row: an <see cref="OptionSelectionOptions"/>, <see cref="OptionGaugeOptions"/>,
    /// <see cref="OptionButtonOptions"/> or <see cref="OptionListOptions"/>.</summary>
    IOptionRow Add(OptionRowOptions options);

    /// <summary>Leaves one of the game's rows out of the page until the returned handle is disposed.</summary>
    /// <param name="rowKey">An <see cref="OptionRowKey"/>, or the row's text key.</param>
    IDisposable Hide(string rowKey);

    /// <summary>Raised on the game thread when the player leaves the page (any of its versions), on the frame after the
    /// game closed it. Handlers are removed when the plugin unloads.</summary>
    event Action? Closed;
}

/// <summary>A plugin's row on an Options page.</summary>
public interface IOptionRow : IDisposable
{
    /// <summary>The value shown: the index in <see cref="OptionSelectionOptions.Values"/> or in the list's latest
    /// <see cref="OptionListValues.Values"/>, or the gauge level (0 to 10, or 1 to 10 for a gauge of 10 steps). Setting it shows
    /// at once and does not raise the row's handler. Always 0 for a button.</summary>
    int Value { get; set; }

    /// <summary>Whether the row can be used. A disabled row is greyed out, as the game greys out its own rows: the cursor still
    /// reaches it and shows its description, but its value cannot be changed and a button cannot be chosen. Shows at once
    /// when its page is open. True unless set.</summary>
    bool Enabled { get; set; }
}

/// <summary>What all kinds of row have in common.</summary>
public abstract class OptionRowOptions
{
    private protected OptionRowOptions()
    {
    }

    /// <summary>Text shown on the row.</summary>
    public required HemisphereText Text { get; init; }

    /// <summary>Text shown at the bottom while the cursor is on the row. Empty when not set.</summary>
    public HemisphereText? Description { get; init; }

    /// <summary>The game row this one goes just before, by its text key. When that row is not on the page, the row goes at
    /// the end. Rows that go before the same row keep the order they were added in.</summary>
    public string InsertBefore { get; init; } = OptionRowKey.RestoreDefaultSettings;
}

/// <summary>A row with a value picked with left and right from a list, like "Controller Vibration Settings".</summary>
public sealed class OptionSelectionOptions : OptionRowOptions
{
    /// <summary>The values, in order; at least one.</summary>
    public required IReadOnlyList<HemisphereText> Values { get; init; }

    /// <summary>Index of the value shown first.</summary>
    public int Value { get; init; }

    /// <summary>Index of the value Restore Default Settings goes back to.</summary>
    public int DefaultValue { get; init; }

    /// <summary>Whether the value goes round from the last to the first and back. Off by default: it stops at the first and
    /// last value and hides the arrow on that side, as the game's rows do. On, both arrows always show.</summary>
    public bool Wrap { get; init; }

    /// <summary>Called on the game thread with the new index when the player changes the value.</summary>
    public Action<int>? OnChanged { get; init; }
}

/// <summary>A row with a level shown as pips, like "Master Volume".</summary>
public sealed class OptionGaugeOptions : OptionRowOptions
{
    /// <summary>Number of levels: 11 (0 to 10, as the volumes) or 10 (1 to 10, as the camera speeds).</summary>
    public int Steps { get; init; } = 11;

    /// <summary>Level shown first: 0 to 10, or 1 to 10 with 10 <see cref="Steps"/>.</summary>
    public int Value { get; init; }

    /// <summary>Level Restore Default Settings goes back to.</summary>
    public int DefaultValue { get; init; }

    /// <summary>Called on the game thread with the new level when the player changes it.</summary>
    public Action<int>? OnChanged { get; init; }
}

/// <summary>A row whose value is picked from a list that opens over the page when the row is chosen, like "Resolution"
/// (Graphics Settings). Left and right do nothing on it, as on Resolution.</summary>
public sealed class OptionListOptions : OptionRowOptions
{
    /// <summary>Gives the list's entries. Called on the game thread each time the list opens and each time the page is built,
    /// so the entries can change between openings; also once when the row is added.</summary>
    public required Func<OptionListValues> GetValues { get; init; }

    /// <summary>Index of the entry shown first, when <see cref="GetValues"/> gives no <see cref="OptionListValues.Selected"/>.</summary>
    public int Value { get; init; }

    /// <summary>Index of the entry Restore Default Settings goes back to.</summary>
    public int DefaultValue { get; init; }

    /// <summary>Called on the game thread with the picked index when the player picks another entry.</summary>
    public Action<int>? OnChanged { get; init; }
}

/// <summary>What <see cref="OptionListOptions.GetValues"/> gives: the entries, and optionally which one is current.</summary>
public sealed class OptionListValues
{
    /// <summary>The entries, in order; at least one.</summary>
    public required IReadOnlyList<HemisphereText> Values { get; init; }

    /// <summary>Index of the current entry: the row shows it and the list opens on it. When not set, the row keeps its value
    /// (kept within the entries).</summary>
    public int? Selected { get; init; }
}

/// <summary>A row with no value that runs an action when chosen, like "Battle HUD Position Settings".</summary>
public sealed class OptionButtonOptions : OptionRowOptions
{
    /// <summary>Called on the game thread when the player chooses the row. Choosing it again does nothing until the task ends.</summary>
    public Func<Task>? OnPressed { get; init; }
}

/// <summary>Text keys of the titles of the game's Options pages.</summary>
public static class OptionPageKey
{
    /// <summary>"Game Option Settings".</summary>
    public const string GameOptions = "TEXT_000_UI_GAMEOPTIONS_000";

    /// <summary>"Tournament Settings".</summary>
    public const string TournamentSettings = "TEXT_012_UI_GAMEOPTIONS_TOURNAMENTSETTINGS_003";

    /// <summary>"Sound Settings".</summary>
    public const string SoundSettings = "TEXT_000_UI_GAMEOPTIONS_001";

    /// <summary>"Camera Settings".</summary>
    public const string CameraSettings = "TEXT_006_UI_GAMEOPTIONS_001";

    /// <summary>"Screen Settings".</summary>
    public const string ScreenSettings = "TEXT_000_UI_GAMEOPTIONS_004";

    /// <summary>"Dynamic Range Settings".</summary>
    public const string DynamicRangeSettings = "TEXT_000_UI_GAMEOPTIONS_289";

    /// <summary>"Main Menu Character Display Settings".</summary>
    public const string MainMenuCharacterDisplay = "TEXT_008_UI_GAMEOPTIONS_001";

    /// <summary>"Hide Other Player Names".</summary>
    public const string HideOtherPlayerNames = "TEXT_011_UI_STREAMERSETTINGS_001";

    /// <summary>"Graphics Settings".</summary>
    public const string GraphicsSettings = "TEXT_000_UI_GAMEOPTIONS_006";

    /// <summary>"Player Settings".</summary>
    public const string PlayerSettings = "TEXT_000_UI_GAMEOPTIONS_199";
}

/// <summary>Text keys of the entries of the top Options list.</summary>
public static class OptionTopKey
{
    /// <summary>"Game Option Settings".</summary>
    public const string GameOptions = "TEXT_000_UI_GAMEOPTIONS_000";

    /// <summary>"Sound Settings".</summary>
    public const string SoundSettings = "TEXT_000_UI_GAMEOPTIONS_001";

    /// <summary>"Controller Setup".</summary>
    public const string ControllerSetup = "TEXT_000_UI_GAMEOPTIONS_002";

    /// <summary>"Camera Settings".</summary>
    public const string CameraSettings = "TEXT_006_UI_GAMEOPTIONS_001";

    /// <summary>"Button Mapping".</summary>
    public const string ButtonMapping = "TEXT_000_UI_GAMEOPTIONS_005";

    /// <summary>"Screen Settings".</summary>
    public const string ScreenSettings = "TEXT_000_UI_GAMEOPTIONS_004";

    /// <summary>"Graphics Settings".</summary>
    public const string GraphicsSettings = "TEXT_000_UI_GAMEOPTIONS_006";

    /// <summary>"Player Settings".</summary>
    public const string PlayerSettings = "TEXT_000_UI_GAMEOPTIONS_199";

    /// <summary>"End User License", the first entry after the settings.</summary>
    public const string EndUserLicense = "TEXT_000_UI_GAMEOPTIONS_153";

    /// <summary>"Privacy Policy".</summary>
    public const string PrivacyPolicy = "TEXT_000_UI_GAMEOPTIONS_154";

    /// <summary>"Handling of User Data".</summary>
    public const string HandlingOfUserData = "TEXT_000_UI_GAMEOPTIONS_155";

    /// <summary>"Copyrights".</summary>
    public const string Copyrights = "TEXT_000_UI_GAMEOPTIONS_008";

    /// <summary>"Credits".</summary>
    public const string Credits = "TEXT_000_UI_GAMEOPTIONS_009";

    /// <summary>"Exit Game", the last entry.</summary>
    public const string ExitGame = "TEXT_000_UI_GAMEOPTIONS_156";
}

/// <summary>Text keys of some of the game's Options rows.</summary>
public static class OptionRowKey
{
    /// <summary>"Restore Default Settings", the last row of most pages.</summary>
    public const string RestoreDefaultSettings = "TEXT_000_UI_GAMEOPTIONS_024";

    /// <summary>"Controller Vibration Settings" (Game Option Settings).</summary>
    public const string ControllerVibration = "TEXT_000_UI_GAMEOPTIONS_037";

    /// <summary>"Tournament Settings" (Game Option Settings).</summary>
    public const string TournamentSettings = "TEXT_000_UI_GAMEOPTIONS_038";

    /// <summary>"Cross-Platform Play" (Game Option Settings).</summary>
    public const string CrossPlatformPlay = "TEXT_000_UI_GAMEOPTIONS_039";

    /// <summary>"Notification Settings" (Game Option Settings).</summary>
    public const string NotificationSettings = "TEXT_000_UI_GAMEOPTIONS_040";

    /// <summary>"Battle HUD Position Settings" (Screen Settings).</summary>
    public const string BattleHudPosition = "TEXT_000_UI_GAMEOPTIONS_166";

    /// <summary>"Main Menu Character Display Settings" (Screen Settings).</summary>
    public const string MainMenuCharacterDisplay = "TEXT_008_UI_GAMEOPTIONS_001";

    /// <summary>"Hide Other Player Names" (Screen Settings).</summary>
    public const string HideOtherPlayerNames = "TEXT_011_UI_STREAMERSETTINGS_001";

    /// <summary>"Change Player Name", the first row of Player Settings.</summary>
    public const string ChangePlayerName = "TEXT_000_UI_GAMEOPTIONS_242";

    /// <summary>"Subtitles" (Sound Settings), the row before Restore Default Settings.</summary>
    public const string Subtitles = "TEXT_000_UI_GAMEOPTIONS_056";

    /// <summary>"Display Opponent's Special Style UI", the row after Change Player Name (Player Settings).</summary>
    public const string DisplayOpponentSpecialStyle = "TEXT_010_UI_GAMEOPTIONS_006";
}
