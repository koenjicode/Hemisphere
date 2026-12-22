using System.Text;
using Hemisphere.Helper;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Flow;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// A custom mode's own post menu (<see cref="FinishedMatch.PostMenu"/>): the game's list dialog, which Arcade also uses after
/// a lost match. Arcade opens it and waits for it inside the battle task's fiber; here the scene update does both, while the
/// match end function waits in the fiber. Game thread only.
/// </summary>
internal sealed unsafe partial class GameFlowHooks
{
    private const string OptionTextIdPrefix = "HEMI_OPTION_";

    private sealed class PostMenu(HemisphereText[] texts, int cursor)
    {
        public HemisphereText[] Texts { get; } = texts;

        public int Cursor { get; } = cursor;

        /// <summary>The open dialog; null until the next scene update opens it.</summary>
        public ListDialog* Dialog { get; set; }

        // Asynchronous: the plugin's binds must not run inside the game's scene update.
        public TaskCompletionSource<int> Picked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>The texts of the last menu; the text ID of each is <see cref="FirstId"/> plus its index.</summary>
    private sealed record OptionTexts(int FirstId, HemisphereText?[] Texts);

    private PostMenu? _postMenu;
    private int _nextOptionTextId;
    private volatile OptionTexts? _optionTexts;

    private void InstallPostMenu(MainMenuHooks text)
    {
        if (ListDialog.Addresses.Create.Value == 0)
        {
            Logger.Warning("No list dialog on this game version: custom modes always get the original post menu.");
            return;
        }

        text.AddTextSource(OptionTextIdPrefix, id => _optionTexts is { } current && id >= current.FirstId
            && id - current.FirstId < current.Texts.Length ? current.Texts[id - current.FirstId].Resolve() : null);
    }

    /// <summary>Shows a menu. The result is the index of the picked option, or -1 when the menu could not be shown or was
    /// closed.</summary>
    private Task<int> ShowPostMenu(DecidedMatch match, IReadOnlyList<SelectableOption> options, int cursor)
    {
        return match == _decidedMatch
            ? ShowDialog([.. options.Select(static o => o.Text)], cursor)
            : Task.FromResult(-1); // the match is already over
    }

    /// <summary>As <see cref="ShowPostMenu"/>, for any texts. <see cref="UpdatePostMenu"/> has to run while it is open.</summary>
    private Task<int> ShowDialog(HemisphereText[] texts, int cursor)
    {
        if (ListDialog.Addresses.Create.Value == 0)
        {
            return Task.FromResult(-1);
        }

        ClosePostMenu();
        _postMenu = new PostMenu(texts, cursor);
        return _postMenu.Picked.Task;
    }

    /// <summary>Opens the menu that was asked for, or checks whether the player has picked.</summary>
    private void UpdatePostMenu()
    {
        if (_postMenu is not { } menu)
        {
            return;
        }

        if (menu.Dialog == null)
        {
            OpenPostMenu(menu);
            return;
        }

        if (!menu.Dialog->IsDecided())
        {
            return;
        }

        var picked = menu.Dialog->GetCursor();
        menu.Dialog->Destroy(true);
        _postMenu = null;
        menu.Picked.TrySetResult(picked >= 0 && picked < menu.Texts.Length ? picked : -1);
    }

    private void OpenPostMenu(PostMenu menu)
    {
        var dialog = ListDialog.Create(0);
        if (dialog == null)
        {
            ClosePostMenu();
            return;
        }

        menu.Dialog = dialog;
        _optionTexts = new OptionTexts(_nextOptionTextId, menu.Texts);
        for (var i = 0; i < menu.Texts.Length; i++)
        {
            // The dialog copies the ID.
            fixed (byte* textId = Encoding.ASCII.GetBytes($"{OptionTextIdPrefix}{_nextOptionTextId++}\0"))
            {
                dialog->AddEntry(textId, i, 0, -1, true);
            }
        }

        dialog->HideBackground();
        dialog->SetCursor(menu.Cursor);
        dialog->Open(false, 3, true);
    }

    /// <summary>Removes the menu, if any, without a pick.</summary>
    private void ClosePostMenu()
    {
        if (_postMenu is not { } menu)
        {
            return;
        }

        _postMenu = null;
        if (menu.Dialog != null)
        {
            menu.Dialog->Destroy(true);
        }

        menu.Picked.TrySetResult(-1);
    }
}
