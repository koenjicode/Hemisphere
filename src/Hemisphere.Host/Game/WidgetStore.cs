using System.Globalization;
using System.Numerics;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Unreal.Core;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Finds the game's widgets and changes them, for <see cref="Widgets"/> and Hemisphere's own screens, and remembers how the game
/// had each changed one.
/// <para>
/// Tekken 8 has fields of its own in Unreal's widget classes, so no widget field is read at a fixed place: everything goes through
/// the game's functions by name. The one value without a function to read it, the position, is looked for in memory, see
/// <see cref="FindTranslation"/>.
/// </para>
/// Game thread only.
/// </summary>
internal sealed unsafe class WidgetStore(Framework framework)
{
    private const uint ArchetypeFlags = 0x30;       // RF_ClassDefaultObject, RF_ArchetypeObject
    private const uint DestroyedFlags = 0x18000;    // RF_BeginDestroyed, RF_FinishDestroyed
    private const int GoneItemFlags = 0x30200000;   // what the game's weak pointers check (+31DA4B0)
    private const int SearchedWidgetBytes = 0x120;  // less than the size of UWidget, 0x150
    private const int NotSearched = -2;
    private const int NotFound = -1;

    private readonly Dictionary<nint, Change> _changes = [];
    private UClass* _class;
    private UClass* _widgetClass;
    private UClass* _userWidgetClass;
    private UClass* _panelClass;
    private UClass* _treeClass;
    private int _translationOffset = NotSearched;

    private static bool IsAvailable =>
        FUObjectArray.Addresses.Instance.Value != 0 && FName.Addresses.Ctor.Value != 0
        && UClass.Addresses.FindFunctionByName.Value != 0 && FNamePool.Addresses.Instance.Value != 0;

    /// <summary>Throws when widgets can't be used here and now.</summary>
    public void CheckUsable()
    {
        if (!framework.IsGameThread)
        {
            throw new InvalidOperationException("Widgets can only be used on the game thread. Use IFramework.RunOnGameThread.");
        }

        if (!IsAvailable || !FindClasses())
        {
            throw new InvalidOperationException("The game's widgets are not available on this game version.");
        }
    }

    public static Ref ToRef(UObject* widget) => new((nint)widget, widget->InternalIndex, widget->NamePrivate);

    public bool IsAlive(Ref widget) => widget.Address != 0 && framework.IsGameThread && GetAlive(widget.Index) == widget.Object
        && widget.Object->NamePrivate == widget.Name;

    public bool IsAnimating(Ref widget) => IsAlive(widget) && widget.CallBool("IsAnyAnimationPlaying");

    /// <summary>The widget with this name that is on screen and visible, if any. Doesn't throw.</summary>
    public Ref? FindShown(string name)
    {
        try
        {
            CheckUsable();
            foreach (var found in Find(name))
            {
                if (CallBool(found.Object, "IsInViewport")
                    && GetVisibility(found) is not (WidgetVisibility.Collapsed or WidgetVisibility.Hidden))
                {
                    return found;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warning($"Looking for {name} failed: {ex.Message}");
        }

        return null;
    }

    /// <summary>The widgets with this name, the ones on screen first.</summary>
    public List<Ref> Find(string name)
    {
        var objectName = new NameMatch(name);
        var className = new NameMatch(name.EndsWith("_C", StringComparison.Ordinal) ? name : name + "_C");
        var found = new List<(Ref Widget, int Order)>();
        for (int i = 0, count = FUObjectArray.Instance()->Count; i < count; i++)
        {
            var candidate = GetAlive(i);
            if (candidate == null || candidate->ClassPrivate == null
                || (!objectName.Is(candidate) && !className.Is((UObject*)candidate->ClassPrivate))
                || !candidate->IsA(_widgetClass) || IsTemplate(candidate))
            {
                continue;
            }

            // An old one that waits to be deleted is never visible.
            var isInViewport = candidate->IsA(_userWidgetClass) && CallBool(candidate, "IsInViewport");
            found.Add((ToRef(candidate), isInViewport ? 0 : CallBool(candidate, "IsVisible") ? 1 : 2));
        }

        return [.. found.OrderBy(static f => f.Order).Select(static f => f.Widget)];
    }

    /// <summary>The closest widget with this name in another one.</summary>
    public Ref? FindPart(Ref widget, string name)
    {
        var partName = new NameMatch(name);
        Ref? closest = null;
        var closestDepth = int.MaxValue;
        for (int i = 0, count = FUObjectArray.Instance()->Count; i < count; i++)
        {
            var candidate = GetAlive(i);
            if (candidate == null || candidate == widget.Object || !partName.Is(candidate) || !candidate->IsA(_widgetClass)
                || IsTemplate(candidate))
            {
                continue;
            }

            var depth = 1;
            var parent = GetParent(candidate);
            while (parent != null && parent != widget.Object)
            {
                parent = GetParent(parent);
                depth++;
            }

            if (parent != null && depth < closestDepth)
            {
                closest = ToRef(candidate);
                closestDepth = depth;
            }
        }

        return closest;
    }

    public Ref? GetParent(Ref widget)
    {
        var parent = GetParent(widget.Object);
        return parent == null ? null : ToRef(parent);
    }

    public List<Ref> GetChildren(Ref widget)
    {
        var children = new List<Ref>();
        if (widget.Object->IsA(_panelClass))
        {
            for (int i = 0, count = GetChildCount(widget); i < count; i++)
            {
                if (GetChild(widget, i) is { } child)
                {
                    children.Add(child);
                }
            }
        }
        else if (widget.Object->IsA(_userWidgetClass))
        {
            var root = FindRoot(widget.Object);
            if (root != null)
            {
                children.Add(ToRef(root));
            }
        }

        return children;
    }

    public int GetChildCount(Ref panel)
    {
        var count = 0;
        Call(panel.Object, "GetChildrenCount", &count);
        return count;
    }

    public Ref? GetChild(Ref panel, int index)
    {
        var parameters = stackalloc nint[2]; // int index, UWidget* result
        parameters[0] = index;
        parameters[1] = 0;
        Call(panel.Object, "GetChildAt", parameters);
        var child = (UObject*)parameters[1];
        return child == null ? null : ToRef(child);
    }

    public Vector2 GetSize(Ref widget)
    {
        Translation size = default;
        Call(widget.Object, "GetDesiredSize", &size);
        return new Vector2((float)size.X, (float)size.Y);
    }

    public WidgetVisibility GetVisibility(Ref widget)
    {
        long value = 0;
        Call(widget.Object, "GetVisibility", &value);
        return (WidgetVisibility)(byte)value;
    }

    public void SetVisibility(Ref widget, WidgetVisibility visibility, object owner)
    {
        var change = GetChange(widget);
        change.GameVisibility ??= GetVisibility(widget);
        change.Owner = owner;
        ApplyVisibility(widget, visibility);
    }

    public Vector2 GetOffset(Ref widget) =>
        _changes.TryGetValue(widget.Address, out var change) && change.Widget == widget ? change.Offset : Vector2.Zero;

    public void SetOffset(Ref widget, Vector2 offset, object owner)
    {
        var change = GetChange(widget);
        var position = change.GamePosition ??= ReadTranslation(widget);
        change.Offset = offset;
        change.Owner = owner;
        ApplyTranslation(widget.Object, new Translation(position.X + offset.X, position.Y + offset.Y));
    }

    /// <summary>Puts a widget back to how the game had it.</summary>
    public void Reset(Ref widget)
    {
        if (!_changes.Remove(widget.Address, out var change) || change.Widget != widget || !IsAlive(widget))
        {
            return;
        }

        if (change.GamePosition is { } position)
        {
            ApplyTranslation(widget.Object, position);
        }

        if (change.GameVisibility is { } visibility)
        {
            ApplyVisibility(widget, visibility);
        }
    }

    /// <summary>Resets every widget that <paramref name="owner"/> was the last to change.</summary>
    /// <summary>How many widgets <paramref name="owner"/> has changed and not reset.</summary>
    public int CountOwnedBy(object owner) => _changes.Values.Count(c => c.Owner == owner);

    public void ResetAll(object owner)
    {
        foreach (var change in _changes.Values.Where(c => c.Owner == owner).ToArray())
        {
            Reset(change.Widget);
        }
    }

    public bool CallBool(UObject* target, string function)
    {
        long value = 0;
        Call(target, function, &value);
        return (byte)value != 0;
    }

    public void Call(UObject* target, string function, void* parameters)
    {
        var found = target->FindFunction(function);
        if (found == null)
        {
            throw new InvalidOperationException($"The game's widget '{target->GetName()}' has no '{function}' to call.");
        }

        target->ProcessEvent(found, parameters);
    }

    private void ApplyTranslation(UObject* widget, Translation translation) => Call(widget, "SetRenderTranslation", &translation);

    private void ApplyVisibility(Ref widget, WidgetVisibility visibility)
    {
        long value = (byte)visibility;
        Call(widget.Object, "SetVisibility", &value);
    }

    private Change GetChange(Ref widget)
    {
        if (_changes.TryGetValue(widget.Address, out var change) && change.Widget == widget)
        {
            return change;
        }

        foreach (var gone in _changes.Where(c => !IsAlive(c.Value.Widget)).Select(static c => c.Key).ToArray())
        {
            _changes.Remove(gone);
        }

        change = new Change(widget);
        _changes[widget.Address] = change;
        return change;
    }

    private Translation ReadTranslation(Ref widget)
    {
        if (_translationOffset == NotSearched)
        {
            _translationOffset = FindTranslation(widget.Object);
            if (_translationOffset == NotFound)
            {
                Logger.Warning("Widgets: the position field was not found, so a widget the game had moved itself jumps when it is changed.");
            }
            else
            {
                Logger.Info($"Widgets: the position is at +0x{_translationOffset:X}.");
            }
        }

        return _translationOffset == NotFound ? default : *(Translation*)(widget.Address + _translationOffset);
    }

    /// <summary>Finds where a widget keeps its position: sets one that nothing else has through the game's function, sees where it
    /// ended up, and puts the old one back. Nothing is drawn in between.</summary>
    private int FindTranslation(UObject* widget)
    {
        var before = new Span<byte>(widget, SearchedWidgetBytes).ToArray();
        var marker = new Translation(12345.6875, -54321.4375);
        ApplyTranslation(widget, marker);
        for (var offset = sizeof(UObject); offset + sizeof(Translation) <= SearchedWidgetBytes; offset += sizeof(double))
        {
            if (*(Translation*)((byte*)widget + offset) == marker)
            {
                fixed (byte* old = before)
                {
                    ApplyTranslation(widget, *(Translation*)(old + offset));
                }

                return offset;
            }
        }

        ApplyTranslation(widget, default);
        return NotFound;
    }

    /// <summary>The panel a widget is in, or the Blueprint widget it is the root of.</summary>
    private UObject* GetParent(UObject* widget)
    {
        UObject* parent = null;
        Call(widget, "GetParent", &parent);
        if (parent != null)
        {
            return parent;
        }

        // A root has no parent, but belongs to the tree object of its Blueprint widget.
        var tree = widget->OuterPrivate;
        return tree != null && tree->IsA(_treeClass) && tree->OuterPrivate != null && tree->OuterPrivate->IsA(_userWidgetClass)
            ? tree->OuterPrivate
            : null;
    }

    /// <summary>The top widget inside a Blueprint widget, or null when there is none.</summary>
    private UObject* FindRoot(UObject* widget)
    {
        for (int i = 0, count = FUObjectArray.Instance()->Count; i < count; i++)
        {
            var candidate = GetAlive(i);
            if (candidate != null && candidate->OuterPrivate != null && candidate->OuterPrivate->OuterPrivate == widget
                && candidate->IsA(_widgetClass) && GetParent(candidate) == widget)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Whether it is a part of a Blueprint class, from which the game makes the real ones.</summary>
    private bool IsTemplate(UObject* widget)
    {
        for (var current = widget; current != null; current = current->OuterPrivate)
        {
            if ((current->ObjectFlags & ArchetypeFlags) != 0 || current->IsA(_class))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The object at an index, or null when there is none or the game is deleting it.</summary>
    private static UObject* GetAlive(int index)
    {
        var item = FUObjectArray.Instance()->ObjObjects.GetItem(index);
        return item == null || item->Object == null || (item->Flags & GoneItemFlags) != 0
            || (item->Object->ObjectFlags & DestroyedFlags) != 0
            ? null
            : item->Object;
    }

    /// <summary>Looks up the engine's own classes, which stay for as long as the game runs.</summary>
    private bool FindClasses()
    {
        if (_class == null || _widgetClass == null || _userWidgetClass == null || _panelClass == null || _treeClass == null)
        {
            _class = FindClass("/Script/CoreUObject", "Class");
            _widgetClass = FindClass("/Script/UMG", "Widget");
            _userWidgetClass = FindClass("/Script/UMG", "UserWidget");
            _panelClass = FindClass("/Script/UMG", "PanelWidget");
            _treeClass = FindClass("/Script/UMG", "WidgetTree");
        }

        return _class != null && _widgetClass != null && _userWidgetClass != null && _panelClass != null && _treeClass != null;
    }

    private static UClass* FindClass(string package, string name)
    {
        var packageName = FName.FromString(package);
        var className = FName.FromString(name);
        for (int i = 0, count = FUObjectArray.Instance()->Count; i < count; i++)
        {
            var candidate = GetAlive(i);
            if (candidate != null && candidate->NamePrivate == className && candidate->OuterPrivate != null
                && candidate->OuterPrivate->NamePrivate == packageName)
            {
                return (UClass*)candidate;
            }
        }

        return null;
    }

    /// <summary>A widget, with what is needed to tell that it is still the same one.</summary>
    internal readonly record struct Ref(nint Address, int Index, FName Name)
    {
        public UObject* Object => (UObject*)Address;

        /// <summary>Calls one of its functions, without arguments. Only while it is alive.</summary>
        public void Call(string function) => UnrealReflection.Call(Object, function, [], null);

        /// <summary>Calls one of its functions that answers yes or no. Only while it is alive.</summary>
        public bool CallBool(string function, params object?[] arguments) =>
            (bool)UnrealReflection.Call(Object, function, arguments, typeof(bool))!;
    }

    /// <summary>Unreal's <c>FVector2D</c>.</summary>
    private readonly record struct Translation(double X, double Y);

    /// <summary>Compares names without reading their texts. The engine keeps a number at the end (<c>VerticalBox_133</c>) apart
    /// from the text, but a name can also have it as text.</summary>
    private readonly struct NameMatch
    {
        private readonly FName _whole;
        private readonly FName _split;

        public NameMatch(string name)
        {
            _whole = _split = FName.FromString(name);
            var cut = name.LastIndexOf('_');
            var digits = name.AsSpan(cut + 1);
            if (cut > 0 && digits.Length > 0 && (digits.Length == 1 || digits[0] != '0')
                && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                _split = FName.FromString(name[..cut]);
                _split.Number = (uint)number + 1;
            }
        }

        public bool Is(UObject* candidate) => candidate->NamePrivate == _split || candidate->NamePrivate == _whole;
    }

    private sealed class Change(Ref widget)
    {
        public Ref Widget { get; } = widget;

        /// <summary>Where the game had it. Null while it was not moved.</summary>
        public Translation? GamePosition { get; set; }

        public Vector2 Offset { get; set; }

        /// <summary>Null while it was not changed.</summary>
        public WidgetVisibility? GameVisibility { get; set; }

        /// <summary>Who changed it last.</summary>
        public object? Owner { get; set; }
    }
}
