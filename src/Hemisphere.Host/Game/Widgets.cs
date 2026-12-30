using System.Numerics;
using System.Text;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Plugins;
using Hemisphere.Plugin.Services;
using Hemisphere.UI;
using Hemisphere.Utility;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IWidgets"/>, over the host-wide <see cref="WidgetStore"/>. Disposing it undoes the plugin's
/// changes.</summary>
[ScopedService(typeof(IWidgets))]
internal sealed class Widgets : IWidgets, IDisposable, IOwnedReport
{

    public void Report(OwnedReport report) => report.Add("widget change", _store.CountOwnedBy(this));

    private readonly WidgetStore _store;
    private readonly Framework _framework;
    private readonly PluginScreens _screens;
    private readonly IPluginLog _log;
    private readonly string _directory; // where the paths of its pictures start
    private readonly CancellationTokenSource _unloading = new();

    [ServiceConstructor]
    public Widgets(WidgetStore store, Framework framework, PluginScreens screens, IPluginLog log, PluginIdentity plugin)
        : this(store, framework, screens, log, plugin.Directory)
    {
    }

    public Widgets(WidgetStore store, Framework framework, PluginScreens screens, IPluginLog log, string directory)
    {
        _store = store;
        _framework = framework;
        _screens = screens;
        _log = log;
        _directory = directory;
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

    public unsafe IWidget Create(string widgetClass)
    {
        ArgumentException.ThrowIfNullOrEmpty(widgetClass);
        _store.CheckUsable();
        var type = WidgetHost.LoadClass(widgetClass);
        if (type == null)
        {
            throw new InvalidOperationException($"The widget class '{widgetClass}' was not found.");
        }

        return WrapAddress((nint)WidgetHost.Create(type));
    }

    public Task<TResult?> Show<TResult>(PluginScreen<TResult> screen, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(screen);
        _store.CheckUsable();
        var linked = CancellationTokenSource.CreateLinkedTokenSource(_unloading.Token, cancellation);
        Task<TResult?> task;
        try
        {
            task = _screens.Show(screen, this, WrapAddress, _log, linked.Token);
        }
        catch
        {
            linked.Dispose();
            throw;
        }

        _ = task.ContinueWith(_ => linked.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return task;
    }

    public void Dispose()
    {
        _unloading.Cancel(); // open screens end on the next frame, without calling the plugin's code again
        _ = _framework.RunOnGameThread(() => _store.ResetAll(this));
    }

    private Widget Wrap(WidgetStore.Ref widget) => new(this, widget);

    private unsafe IWidget WrapAddress(nint address) => Wrap(WidgetStore.ToRef((UObject*)address));

    /// <summary>What reflection takes for a value: an <see cref="IWidget"/> becomes its object.</summary>
    private object? ToGame(object? value) => value switch
    {
        Widget widget when widget.IsValid => widget.Address,
        IWidget => throw new InvalidOperationException("The widget passed was deleted, or is not one of this plugin's."),
        _ => value,
    };

    private object? Call(WidgetStore.Ref widget, string function, object?[]? arguments, Type? returnType)
    {
        ArgumentException.ThrowIfNullOrEmpty(function);
        var converted = (arguments ?? []).Select(ToGame).ToArray();
        unsafe
        {
            return FromGame(UnrealReflection.Call(widget.Object, function, converted, ToGameType(returnType)), returnType);
        }
    }

    private unsafe bool SetImage(WidgetStore.Ref widget, HemisphereImage image, bool matchSize)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!widget.Object->IsA("Image"))
        {
            throw new InvalidOperationException($"'{widget.Object->GetName()}' is not an Image, so it can't show a picture.");
        }

        nint texture;
        try
        {
            texture = image.IsGame ? LoadGameTexture(image.Path) : LoadFile(image.Path);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or NotSupportedException)
        {
            _log.Warning($"The picture '{image}' can't be shown: {ex.Message}");
            return false;
        }

        // Right away: nothing else keeps the texture alive.
        UnrealReflection.Call(widget.Object, "SetBrushFromTexture", [texture, matchSize], null);
        return true;
    }

    private nint LoadFile(string path)
    {
        var file = Path.GetFullPath(path, _directory);
        if (!File.Exists(file))
        {
            throw new FileNotFoundException($"there is no file '{file}'.");
        }

        return WidgetHost.LoadImage(file) is var texture and not 0
            ? texture : throw new InvalidOperationException("the game can't read the file. Is it a PNG?");
    }

    private static unsafe nint LoadGameTexture(string path)
    {
        var asset = WidgetHost.LoadAsset(path, isClass: false);
        if (asset == null)
        {
            throw new InvalidOperationException("the game has no such texture.");
        }

        return asset->IsA("Texture2D")
            ? (nint)asset : throw new InvalidOperationException($"it is a {((UObject*)asset->ClassPrivate)->GetName()}, not a Texture2D.");
    }

    private static Type? ToGameType(Type? type) => type == typeof(IWidget) ? typeof(nint) : type;

    private object? FromGame(object? value, Type? type)
    {
        if (type != typeof(IWidget))
        {
            return value;
        }

        return value is nint address && address != 0 ? WrapAddress(address) : null;
    }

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

        public bool SetImage(HemisphereImage image, bool matchSize = false) => Use() && owner.SetImage(_widget, image, matchSize);

        public nint Address => _widget.Address;

        public void Call(string function, params object?[] arguments)
        {
            if (Use())
            {
                owner.Call(_widget, function, arguments, null);
            }
        }

        public T Call<T>(string function, params object?[] arguments)
        {
            if (!Use())
            {
                throw new InvalidOperationException("The widget was deleted.");
            }

            return (T)owner.Call(_widget, function, arguments, typeof(T))!;
        }

        public T Get<T>(string property)
        {
            ArgumentException.ThrowIfNullOrEmpty(property);
            if (!Use())
            {
                throw new InvalidOperationException("The widget was deleted.");
            }

            return (T)owner.FromGame(UnrealReflection.Get(_widget.Object, property, ToGameType(typeof(T))!), typeof(T))!;
        }

        public void Set<T>(string property, T value)
        {
            ArgumentException.ThrowIfNullOrEmpty(property);
            if (Use())
            {
                UnrealReflection.Set(_widget.Object, property, owner.ToGame(value));
            }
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
