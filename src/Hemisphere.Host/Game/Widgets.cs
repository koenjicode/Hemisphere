using System.Numerics;
using System.Text;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Plugins;
using Hemisphere.Plugin.Services;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IWidgets"/>, over the host-wide <see cref="WidgetStore"/>. Disposing it undoes the plugin's
/// changes.</summary>
[ScopedService(typeof(IWidgets))]
internal sealed class Widgets : IWidgets, IDisposable, IOwnedReport, IPluginCleanup
{
    void IPluginCleanup.CleanUp() => ResetAll();

    public void Report(OwnedReport report) => report.Add("widget change", _store.CountOwnedBy(this));

    private readonly WidgetStore _store;
    private readonly Framework _framework;
    private readonly IPluginLog _log;

    [ServiceConstructor]
    public Widgets(WidgetStore store, Framework framework, IPluginLog log)
    {
        _store = store;
        _framework = framework;
        _log = log;
    }

    public IWidget? Find(string name)
    {
        var found = FindAll(name);
        return found.Count == 0 ? null : found[0];
    }

    public IReadOnlyList<IWidget> FindAll(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _store.CheckUsable();
        return [.. _store.Find(name).Select(Wrap)];
    }

    public void LogTree(IWidget widget)
    {
        ArgumentNullException.ThrowIfNull(widget);
        _store.CheckUsable();
        var text = new StringBuilder("Widget tree:");
        AddToTree(text, widget, 1);
        _log.Info(text.ToString());
    }

    public void ResetAll() => _ = _framework.RunOnGameThread(() => _store.ResetAll(this));

    public void Dispose() => ResetAll();

    private Widget Wrap(WidgetStore.Ref widget) => new(this, widget);

    private static void AddToTree(StringBuilder text, IWidget widget, int depth)
    {
        var size = widget.Size;
        text.AppendLine().Append(' ', depth * 2)
            .Append($"{widget.Name} ({widget.TypeName}), {widget.Visibility}, size {size.X:0} x {size.Y:0}");
        foreach (var child in widget.Children)
        {
            AddToTree(text, child, depth + 1);
        }
    }

    private sealed unsafe class Widget(Widgets owner, WidgetStore.Ref widget) : IWidget
    {
        private readonly WidgetStore.Ref _widget = widget;

        public bool IsValid => owner._store.IsAlive(_widget);

        public string Name => Use() ? _widget.Object->GetName() : "";

        public string TypeName => Use() ? ((UObject*)_widget.Object->ClassPrivate)->GetName() : "";

        public IWidget? Parent => Use() && owner._store.GetParent(_widget) is { } parent ? owner.Wrap(parent) : null;

        public IReadOnlyList<IWidget> Children => Use() ? [.. owner._store.GetChildren(_widget).Select(owner.Wrap)] : [];

        public Vector2 Size => Use() ? owner._store.GetSize(_widget) : Vector2.Zero;

        public WidgetVisibility Visibility
        {
            get => Use() ? owner._store.GetVisibility(_widget) : WidgetVisibility.Collapsed;
            set
            {
                if (!Enum.IsDefined(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Not a visibility.");
                }

                if (Use())
                {
                    owner._store.SetVisibility(_widget, value, owner);
                }
            }
        }

        public Vector2 Offset
        {
            get => Use() ? owner._store.GetOffset(_widget) : Vector2.Zero;
            set
            {
                if (!float.IsFinite(value.X) || !float.IsFinite(value.Y))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Not a position.");
                }

                if (Use())
                {
                    owner._store.SetOffset(_widget, value, owner);
                }
            }
        }

        public void Reset()
        {
            if (Use())
            {
                owner._store.Reset(_widget);
            }
        }

        public IWidget? FindPart(string name)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            return Use() && owner._store.FindPart(_widget, name) is { } part ? owner.Wrap(part) : null;
        }

        public bool Equals(IWidget? other) => other is Widget widget && widget._widget == _widget;

        public override bool Equals(object? obj) => Equals(obj as IWidget);

        public override int GetHashCode() => _widget.GetHashCode();

        public override string ToString() => IsValid ? $"{Name} ({TypeName})" : "(deleted widget)";

        /// <summary>Whether the widget is still there. Throws on another thread.</summary>
        private bool Use()
        {
            owner._store.CheckUsable();
            return IsValid;
        }
    }
}
