using System.Collections;

namespace Hemisphere.Plugin.Services;

/// <summary>The options of one of the game's battle menus, from top to bottom: an <see cref="EndMenu"/> or a
/// <see cref="PauseMenu"/>.</summary>
/// <typeparam name="TOption">An option of that menu.</typeparam>
/// <remarks>
/// An option is in the menu once. Adding or inserting one that is already there moves it, and it keeps its action when the new
/// one has none. Options of the plugin's own are found by their <see cref="SelectableOption"/> object, so keep that to move or
/// remove them later. Change the menu on the game thread.
/// </remarks>
public abstract class BattleMenuOptions<TOption> : IReadOnlyList<TOption>
    where TOption : class
{
    private readonly List<TOption> _options = [];

    private protected BattleMenuOptions()
    {
    }

    public int Count => _options.Count;

    public TOption this[int index] => _options[index];

    /// <summary>The position of the option, or -1 when it is not in the menu.</summary>
    public int IndexOf(TOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        return _options.FindIndex(other => IsSame(option, other));
    }

    /// <summary>Whether the option is in the menu.</summary>
    public bool Contains(TOption option) => IndexOf(option) >= 0;

    /// <summary>Puts the option at the bottom.</summary>
    public void Add(TOption option) => _options.Add(Take(option));

    /// <summary>Puts the option at a position, 0 for the top. A position past the bottom is the bottom.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative.</exception>
    public void Insert(int index, TOption option)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var taken = Take(option);
        _options.Insert(Math.Min(index, _options.Count), taken);
    }

    /// <summary>Puts the option right above another one, or at the bottom when <paramref name="anchor"/> is not in the
    /// menu.</summary>
    public void InsertBefore(TOption anchor, TOption option) => InsertNextTo(anchor, option, 0);

    /// <summary>Puts the option right below another one, or at the bottom when <paramref name="anchor"/> is not in the
    /// menu.</summary>
    public void InsertAfter(TOption anchor, TOption option) => InsertNextTo(anchor, option, 1);

    /// <summary>Moves an option to the top. Nothing happens when it is not in the menu.</summary>
    /// <returns>Whether it is in the menu.</returns>
    public bool MoveToTop(TOption option)
    {
        if (!Contains(option))
        {
            return false;
        }

        Insert(0, option);
        return true;
    }

    /// <summary>Moves an option to the bottom. Nothing happens when it is not in the menu.</summary>
    /// <returns>Whether it is in the menu.</returns>
    public bool MoveToBottom(TOption option)
    {
        if (!Contains(option))
        {
            return false;
        }

        Add(option);
        return true;
    }

    /// <summary>Removes an option. Nothing happens when it is not in the menu.</summary>
    /// <returns>Whether it was in the menu.</returns>
    public bool Remove(TOption option)
    {
        var index = IndexOf(option);
        if (index < 0)
        {
            return false;
        }

        _options.RemoveAt(index);
        return true;
    }

    /// <summary>Removes all options. The game shows its own menu when none are added after it.</summary>
    public void Clear() => _options.Clear();

    public IEnumerator<TOption> GetEnumerator() => _options.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Whether both stand for the same option, with any action.</summary>
    private protected abstract bool IsSame(TOption option, TOption other);

    /// <summary>Whether the option has an action of the plugin's.</summary>
    private protected abstract bool HasBind(TOption option);

    private protected bool Replace(TOption option)
    {
        var index = IndexOf(option);
        if (index < 0)
        {
            return false;
        }

        _options[index] = option;
        return true;
    }

    private void InsertNextTo(TOption anchor, TOption option, int offset)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(option);
        if (IsSame(option, anchor))
        {
            return;
        }

        var taken = Take(option);
        var index = IndexOf(anchor);
        _options.Insert(index < 0 ? _options.Count : index + offset, taken);
    }

    /// <summary>Removes the option if it is in the menu. Returns the one to put in its new place.</summary>
    private TOption Take(TOption option)
    {
        var index = IndexOf(option);
        if (index < 0)
        {
            return option;
        }

        var current = _options[index];
        _options.RemoveAt(index);
        return !HasBind(option) ? current : option;
    }
}
