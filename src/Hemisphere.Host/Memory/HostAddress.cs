namespace Hemisphere.Host.Memory;

/// <summary>Names of the addresses only Hemisphere's own hooks use. Plugins get the ones in
/// <see cref="Hemisphere.Hooking.GameAddress"/>.</summary>
internal static class HostAddress
{
    public const string VersusMenuCall = "Host.Battle.VersusMenuCall";
    public const string ArcadeMenu = "Host.Battle.ArcadeMenu";
    public const string SetAfterBattleChoice = "Host.Battle.SetAfterBattleChoice";
    public const string GetAfterBattleChoice = "Host.Battle.GetAfterBattleChoice";
    public const string Rematch = "Host.Battle.Rematch";
    public const string GetBattleRules = "Host.Battle.GetBattleRules";
    public const string BackPromptJump = "Host.CharacterSelect.BackPromptJump";
    public const string EndMenuListCall = "Host.EndMenu.ListCall";
    public const string EndMenuTextCall = "Host.EndMenu.TextCall";
    public const string EndMenuPickCall = "Host.EndMenu.PickCall";
    public const string PauseRowCount = "Host.PauseMenu.RowCount";
    public const string PauseItemTable = "Host.PauseMenu.ItemTable";
    public const string PauseRestart = "Host.PauseMenu.Restart";
    public const string PracticeMenuVtable = "Host.PracticeMenu.Vtable";
    public const string PracticeMenuDrawRows = "Host.PracticeMenu.DrawRows";
    public const string PracticeMenuSelectItem = "Host.PracticeMenu.SelectItem";
    public const string PracticeMenuBuildItems = "Host.PracticeMenu.BuildItems";
    public const string PracticeMenuShowDescription = "Host.PracticeMenu.ShowDescription";
}
