using System.Runtime.InteropServices;
using Hemisphere.Host.Framework;

namespace Hemisphere.Host.Hooking;

/// <summary>A row of the Practice menu's left column, or an item of its second column: the game uses one layout for both.</summary>
[StructLayout(LayoutKind.Explicit, Size = 0x18)]
internal struct PracticeMenuRow
{
    [FieldOffset(0x00)] public nint LabelId;       // const char*
    [FieldOffset(0x08)] public nint DescriptionId; // const char*
    [FieldOffset(0x10)] public short Id;           // 0 ends the list
    [FieldOffset(0x12)] public byte Disabled;

    /// <summary>Ours, in bytes the game does not use, and for items only: 0 for an action, the index in
    /// <see cref="PracticeMenuLists.Selections"/> for a selection, -1 for an item that does nothing.</summary>
    [FieldOffset(0x14)] public int Selection;
}

/// <summary>An option in the list that the game opens for an item with a value.</summary>
[StructLayout(LayoutKind.Explicit, Size = 0x20)]
internal struct PracticeMenuOptionRow
{
    [FieldOffset(0x00)] public int Id;             // the game has the setting's value here
    [FieldOffset(0x08)] public nint LabelId;       // const char*
    [FieldOffset(0x10)] public nint DescriptionId; // const char*
    [FieldOffset(0x18)] public byte IsDefault;     // shown in blue
}

/// <summary>Ours: what the native dispatcher needs to open a selection's options.</summary>
[StructLayout(LayoutKind.Explicit, Size = 0x10)]
internal unsafe struct PracticeMenuSelectionRow
{
    [FieldOffset(0x00)] public PracticeMenuOptionRow* Options;
    [FieldOffset(0x08)] public int Count;
    [FieldOffset(0x0C)] public int Selected;
}

/// <summary>
/// The plugin rows of the Practice menu with their items and options, as they were at one moment, in the game's layout. It never
/// changes after <see cref="Create"/>, so nothing moves while the game reads it.
/// </summary>
internal sealed unsafe class PracticeMenuLists
{
    private readonly nint _memory;
    private readonly PracticeMenuRow*[] _items; // per row; null when it has none

    private PracticeMenuLists(int rowCount, int itemCount, int selectionCount, int optionCount)
    {
        Rows = new PracticeMenuRow[rowCount];
        _items = new PracticeMenuRow*[rowCount];

        // Each list of items has an end row, and selection 0 is not used.
        var itemBytes = (itemCount + rowCount) * sizeof(PracticeMenuRow);
        var selectionBytes = (selectionCount + 1) * sizeof(PracticeMenuSelectionRow);
        var size = itemBytes + selectionBytes + optionCount * sizeof(PracticeMenuOptionRow);
        _memory = Marshal.AllocHGlobal(size);
        new Span<byte>((void*)_memory, size).Clear();
        Selections = (PracticeMenuSelectionRow*)(_memory + itemBytes);
    }

    public static PracticeMenuLists Empty { get; } = new(0, 0, 0, 0);

    public PracticeMenuRow[] Rows { get; }

    public PracticeMenuSelectionRow* Selections { get; }

    /// <summary>The next one of those waiting to be freed.</summary>
    public PracticeMenuLists? Next { get; set; }

    /// <summary>The items of a row by its ID, or null when it has none or is not in here. Runs inside the menu's fiber.</summary>
    public PracticeMenuRow* ItemsOf(int rowId)
    {
        for (var i = 0; i < Rows.Length; i++)
        {
            if (Rows[i].Id == rowId)
            {
                return _items[i];
            }
        }

        return null;
    }

    /// <summary>Whether both have the same entries in the same order, and the same ones greyed out. Runs inside the menu's fiber.</summary>
    public static bool HasSameRows(PracticeMenuLists a, PracticeMenuLists b)
    {
        if (a.Rows.Length != b.Rows.Length)
        {
            return false;
        }

        for (var i = 0; i < a.Rows.Length; i++)
        {
            if (a.Rows[i].Id != b.Rows[i].Id || a.Rows[i].Disabled != b.Rows[i].Disabled)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Where the cursor goes after a change: to the row it was on, or else to the first one after it that is still there
    /// and can be chosen, or else to the first that can be chosen. Runs inside the menu's fiber.</summary>
    /// <param name="oldIds">The IDs from before the change; 0 ends them.</param>
    /// <param name="cursor">The cursor from before the change.</param>
    /// <param name="rows">The rows or items now.</param>
    /// <param name="count">How many there are.</param>
    public static int Follow(ReadOnlySpan<short> oldIds, int cursor, PracticeMenuRow* rows, int count)
    {
        for (var old = Math.Max(cursor, 0); old < oldIds.Length && oldIds[old] != 0; old++)
        {
            for (var i = 0; i < count; i++)
            {
                if (rows[i].Id == oldIds[old] && rows[i].Disabled == 0)
                {
                    return i;
                }
            }
        }

        for (var i = 0; i < count; i++)
        {
            if (rows[i].Disabled == 0)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>Only when the game can't have pointers into it anymore.</summary>
    public void Free()
    {
        if (this != Empty)
        {
            Marshal.FreeHGlobal(_memory);
        }
    }

    /// <param name="entries">The entries to show, in order.</param>
    /// <param name="itemText">Gets the text IDs of an entry or sub entry.</param>
    /// <param name="optionText">Gets the text IDs of an option.</param>
    /// <param name="noText">An empty string that is never freed, for the end rows.</param>
    public static PracticeMenuLists Create(IReadOnlyList<PracticeMenuEntry> entries,
        Func<int, (nint Label, nint Description)> itemText, Func<int, (nint Label, nint Description)> optionText, nint noText)
    {
        // What is visible is read once, because the plugins can change it meanwhile.
        var content = entries.Select(static e => e.SubEntrySnapshot().Where(static s => s.Visible).Select(static s => (
            Item: s,
            Options: s is PracticeMenuSelection selection ? selection.Options.Where(static o => o.Visible).ToArray() : null))
            .ToArray()).ToArray();
        var all = content.SelectMany(static items => items).ToArray();
        var selectionCount = all.Count(static i => i.Options is not null);
        var lists = new PracticeMenuLists(entries.Count, all.Length, selectionCount, all.Sum(static i => i.Options?.Length ?? 0));

        var item = (PracticeMenuRow*)lists._memory;
        var option = (PracticeMenuOptionRow*)(lists.Selections + selectionCount + 1);
        var selectionIndex = 0;
        for (var row = 0; row < entries.Count; row++)
        {
            var items = content[row];
            var first = item;
            var hasEnabled = false;
            foreach (var (subEntry, options) in items)
            {
                var (label, description) = itemText(subEntry.ItemId);
                *item = new PracticeMenuRow { LabelId = label, DescriptionId = description, Id = (short)subEntry.ItemId };
                var isEnabled = subEntry.Enabled;
                if (options is not null)
                {
                    item->Selection = ++selectionIndex;
                    Fill(&lists.Selections[selectionIndex], option, (PracticeMenuSelection)subEntry, options, optionText);
                    option += options.Length;
                    isEnabled &= options.Length != 0;
                }

                item->Disabled = isEnabled ? (byte)0 : (byte)1;
                hasEnabled |= isEnabled;
                item++;
            }

            if (items.Length != 0)
            {
                lists._items[row] = first;
                if (!hasEnabled)
                {
                    // The game looks for an enabled item without an end. The row is greyed out, but a handler can also get
                    // here while the cursor is among the items.
                    first->Disabled = 0;
                    first->Selection = -1;
                }
            }

            *item++ = new PracticeMenuRow { LabelId = noText, DescriptionId = noText };

            var entry = entries[row];
            var (rowLabel, rowDescription) = itemText(entry.ItemId);
            lists.Rows[row] = new PracticeMenuRow
            {
                LabelId = rowLabel,
                DescriptionId = rowDescription,
                Id = (short)entry.ItemId,
                Disabled = entry.Enabled && (hasEnabled || items.Length == 0) ? (byte)0 : (byte)1,
            };
        }

        return lists;
    }

    private static void Fill(PracticeMenuSelectionRow* row, PracticeMenuOptionRow* rows, PracticeMenuSelection selection,
        PracticeMenuSelection.Option[] options, Func<int, (nint Label, nint Description)> optionText)
    {
        var selected = selection.SelectedOption;
        var selectedOption = selected < 0 ? null : selection.Options[selected];
        var defaultOption = selection.Options[selection.DefaultOption];
        row->Options = rows;
        row->Count = options.Length;
        for (var i = 0; i < options.Length; i++)
        {
            var (label, description) = optionText(options[i].Id);
            rows[i] = new PracticeMenuOptionRow
            {
                Id = options[i].Id,
                LabelId = label,
                DescriptionId = description,
                IsDefault = options[i] == defaultOption ? (byte)1 : (byte)0,
            };
            if (options[i] == selectedOption)
            {
                row->Selected = i;
            }
        }
    }
}
