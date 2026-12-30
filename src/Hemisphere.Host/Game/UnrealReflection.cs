using System.Runtime.InteropServices;
using Hemisphere.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.UI;
using PolarisStructs.Unreal.Core;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Calls Unreal functions and reads and writes variables by name, with the parameters laid out from the game's own reflection
/// data, for <see cref="IWidget.Call"/>, <see cref="IWidget.Get{T}"/> and <see cref="IWidget.Set{T}"/>.
/// <para>
/// The layout (3.03, from <c>UObject::ProcessEvent</c> at +31A6970): a struct's properties start at +0x50, a property has its
/// field class at +0x08, the next property at +0x20, its name at +0x28, its array size at +0x38, its size at +0x3C, its flags
/// at +0x40 and its place at +0x4C; a function has the size of its parameters at +0xB6. The layout is checked once on
/// <c>SetVisibility</c>, whose one parameter is known, before anything is called with it.
/// </para>
/// Game thread only.
/// </summary>
internal static unsafe class UnrealReflection
{
    private const int ChildPropertiesOffset = 0x50;
    private const int FieldClassOffset = 0x08;
    private const int FieldNextOffset = 0x20;
    private const int FieldNameOffset = 0x28;
    private const int ArrayDimOffset = 0x38;
    private const int ElementSizeOffset = 0x3C;
    private const int PropertyFlagsOffset = 0x40;
    private const int PropertyOffsetOffset = 0x4C;
    private const int BoolFieldSizeOffset = 0x78; // FBoolProperty: field size, byte offset, byte mask, field mask
    private const int ParmsSizeOffset = 0xB6;

    private const ulong ConstParmFlag = 0x2;
    private const ulong ParmFlag = 0x80;
    private const ulong OutParmFlag = 0x100;
    private const ulong ReturnParmFlag = 0x400;

    private static delegate* unmanaged<void*, void> _free;
    private static bool? _isLayoutRight;
    private static UObject* _textLibrary;
    private static UObject* _systemLibrary;

    /// <summary>A variable or parameter, as the game describes it.</summary>
    internal readonly record struct Property(nint Address, string Name, string Kind, int Offset, int Size, ulong Flags)
    {
        public bool IsParameter => (Flags & ParmFlag) != 0;

        public bool IsReturn => (Flags & ReturnParmFlag) != 0;

        /// <summary>A parameter the function writes to (a non-const reference), not one it reads.</summary>
        public bool IsOutput => (Flags & OutParmFlag) != 0 && (Flags & ConstParmFlag) == 0 && !IsReturn;

        public bool IsText => Kind is "StrProperty" or "TextProperty";
    }

    public static void Install(GameAddresses addresses)
    {
        if (addresses.TryGet(GameAddress.MemoryFree, out var free))
        {
            _free = (delegate* unmanaged<void*, void>)free;
        }
        else
        {
            Logger.Warning("No FMemory.Free: widget functions that give back a string can't be called.");
        }
    }

    /// <summary>Throws when the reflection layout is not the one this build expects, checked on <paramref name="widget"/>'s
    /// <c>SetVisibility</c>, or the base widget class's when <paramref name="widget"/> is some other object.</summary>
    public static void CheckLayout(UObject* widget)
    {
        if (_isLayoutRight is null)
        {
            // Any object can be called once the layout is known: check it on the widget class's default object otherwise.
            var function = (UStruct*)widget->FindFunction("SetVisibility");
            var defaultWidget = function == null ? WidgetHost.FindObject("Default__UserWidget") : null;
            if (defaultWidget != null)
            {
                function = (UStruct*)defaultWidget->FindFunction("SetVisibility");
            }

            if (function == null)
            {
                throw new InvalidOperationException($"'{widget->GetName()}' is not a widget.");
            }

            var parameters = GetProperties(function, includeParents: false);
            _isLayoutRight = parameters.Count == 1 && parameters[0] is { Name: "InVisibility", Offset: 0, Size: 1, IsParameter: true }
                && *(ushort*)((byte*)function + ParmsSizeOffset) == 1;
            if (_isLayoutRight == true)
            {
                Logger.Info($"Widgets: the reflection layout is right (SetVisibility takes a {parameters[0].Kind}).");
            }
            else
            {
                Logger.Warning("Widgets: the game's reflection layout is not the expected one, so widget functions can't be called "
                    + "with parameters and variables can't be read: "
                    + string.Join(", ", parameters.Select(static p => $"{p.Name} {p.Kind} +0x{p.Offset:X} ({p.Size})")));
            }
        }

        if (_isLayoutRight != true)
        {
            throw new InvalidOperationException("Widget functions and variables are not available on this game version.");
        }
    }

    /// <summary>The properties of a struct, a class or a function's parameters, in order. A class's own come after its
    /// parents'.</summary>
    public static List<Property> GetProperties(UStruct* type, bool includeParents)
    {
        var chain = new List<nint>();
        for (var current = type; current != null; current = includeParents ? current->SuperStruct : null)
        {
            chain.Add((nint)current);
        }

        var properties = new List<Property>();
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            for (var field = *(byte**)(chain[i] + ChildPropertiesOffset); field != null; field = *(byte**)(field + FieldNextOffset))
            {
                var fieldClass = *(byte**)(field + FieldClassOffset);
                var kind = fieldClass == null ? "" : ((FName*)fieldClass)->ToString();
                var name = ((FName*)(field + FieldNameOffset))->ToString();
                var size = *(int*)(field + ElementSizeOffset) * Math.Max(1, *(int*)(field + ArrayDimOffset));
                properties.Add(new Property((nint)field, name, kind, *(int*)(field + PropertyOffsetOffset), size,
                    *(ulong*)(field + PropertyFlagsOffset)));
            }
        }

        return properties;
    }

    /// <summary>Calls <paramref name="function"/> on <paramref name="target"/> with <paramref name="arguments"/>.</summary>
    /// <param name="target">The object.</param>
    /// <param name="function">The function's name.</param>
    /// <param name="arguments">Its parameters in order.</param>
    /// <param name="returnType">The type to give the return value as; null to give nothing.</param>
    public static object? Call(UObject* target, string function, object?[] arguments, Type? returnType)
    {
        CheckLayout(target);
        var found = (UStruct*)target->FindFunction(function);
        if (found == null)
        {
            throw new InvalidOperationException($"'{target->GetName()}' has no function '{function}'.");
        }

        var properties = GetProperties(found, includeParents: false);
        var parameters = properties.Where(static p => p.IsParameter && !p.IsReturn).ToList();
        if (arguments.Length > parameters.Count)
        {
            throw new InvalidOperationException(
                $"'{function}' takes {parameters.Count} parameter{(parameters.Count == 1 ? "" : "s")}, not {arguments.Length}.");
        }

        Property? returned = null;
        if (returnType is not null)
        {
            returned = properties.FirstOrDefault(static p => p.IsReturn);
            if (returned.Value.Address == 0)
            {
                throw new InvalidOperationException($"'{function}' gives nothing back.");
            }

            CheckReadable(returned.Value, returnType, function);
        }

        var size = Math.Max(*(ushort*)((byte*)found + ParmsSizeOffset), properties.Count == 0 ? 0 : properties.Max(static p => p.Offset + p.Size));
        var block = (byte*)NativeMemory.AlignedAlloc((nuint)Math.Max(size, 16), 16);
        NativeMemory.Clear(block, (nuint)Math.Max(size, 16));
        using var arena = new Arena();
        try
        {
            for (var i = 0; i < arguments.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter.IsOutput && parameter.IsText)
                {
                    continue; // the function replaces it with one of its own, which would free ours
                }

                Write(block, parameter, arguments[i], arena, $"parameter {i + 1} ({parameter.Name}) of '{function}'");
            }

            target->ProcessEvent((UFunction*)found, block);

            var result = returned is { } value ? Read(block, value, returnType!, isOwned: true) : null;
            foreach (var output in properties.Where(static p => (p.IsOutput || p.IsReturn) && p.IsText))
            {
                if (returned is null || output.Address != returned.Value.Address)
                {
                    Read(block, output, typeof(string), isOwned: true); // frees what the function made
                }
            }

            return result;
        }
        finally
        {
            NativeMemory.AlignedFree(block);
        }
    }

    /// <summary>Reads a variable of <paramref name="target"/>.</summary>
    public static object? Get(UObject* target, string name, Type type)
    {
        var property = FindVariable(target, name);
        CheckReadable(property, type, name);
        return Read((byte*)target, property, type, isOwned: false);
    }

    /// <summary>Changes a variable of <paramref name="target"/>.</summary>
    public static void Set(UObject* target, string name, object? value)
    {
        var property = FindVariable(target, name);
        switch (property.Kind)
        {
            case "StrProperty":
                // The object owns its string: the game's library makes the copy, with the game's allocator.
                _systemLibrary = _systemLibrary != null ? _systemLibrary : WidgetHost.FindObject("Default__KismetSystemLibrary");
                if (_systemLibrary == null)
                {
                    throw new InvalidOperationException("The game's KismetSystemLibrary was not found.");
                }

                Call(_systemLibrary, "SetStringPropertyByName", [(nint)target, name, ToText(value, name)], null);
                return;
            case "TextProperty":
            {
                var text = MakeText(ToText(value, name));
                var at = (FText*)((byte*)target + property.Offset);
                var old = *at;
                *at = text;
                old.Release();
                return;
            }
        }

        using var arena = new Arena();
        Write((byte*)target, property, value, arena, $"variable '{name}'");
    }

    /// <summary>The objects in an array variable of <paramref name="target"/>, without the empty ones.</summary>
    public static List<nint> GetObjects(UObject* target, string name)
    {
        var array = FindObjectArray(target, name);
        var objects = new List<nint>(array->Num);
        for (var i = 0; i < array->Num; i++)
        {
            if (array->Data[i] != 0)
            {
                objects.Add(array->Data[i]);
            }
        }

        return objects;
    }

    /// <summary>Empties an array variable of objects. It keeps its memory for the next ones, which the game frees with it.</summary>
    public static void ClearObjects(UObject* target, string name) => FindObjectArray(target, name)->Num = 0;

    private static TArray<nint>* FindObjectArray(UObject* target, string name)
    {
        var property = FindVariable(target, name);
        if (property.Kind != "ArrayProperty" || property.Size != sizeof(TArray<nint>))
        {
            throw new InvalidOperationException($"'{name}' is a {property.Kind}, not an array.");
        }

        return (TArray<nint>*)((byte*)target + property.Offset);
    }

    /// <summary>The object in a variable of <paramref name="target"/>, or 0 when there is none or no such variable.</summary>
    public static nint FindObjectVariable(UObject* target, string name)
    {
        var property = LookUpVariable(target, name);
        return property is { Address: not 0, Kind: "ObjectProperty" } ? *(nint*)((byte*)target + property.Offset) : 0;
    }

    private static Property LookUpVariable(UObject* target, string name)
    {
        CheckLayout(target);
        // Unreal's names ignore case, and keep the spelling the game made first (the class's "friendList" reads "FriendList").
        return GetProperties((UStruct*)target->ClassPrivate, includeParents: true)
            .LastOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static Property FindVariable(UObject* target, string name)
    {
        var property = LookUpVariable(target, name);
        if (property.Address == 0)
        {
            throw new InvalidOperationException($"'{target->GetName()}' has no variable '{name}'.");
        }

        return property;
    }

    private static void CheckReadable(Property property, Type type, string what)
    {
        if (type == typeof(byte[]))
        {
            return;
        }

        var isReadable = property.Kind switch
        {
            "BoolProperty" => type == typeof(bool),
            "ByteProperty" or "EnumProperty" or "Int8Property" or "Int16Property" or "IntProperty" or "Int64Property"
                or "UInt16Property" or "UInt32Property" or "UInt64Property" => IsNumber(type) || type.IsEnum,
            "FloatProperty" or "DoubleProperty" => type == typeof(float) || type == typeof(double),
            "StrProperty" or "NameProperty" or "TextProperty" => type == typeof(string),
            "ObjectProperty" or "ClassProperty" => type == typeof(nint),
            _ => false,
        };
        if (!isReadable)
        {
            throw new InvalidOperationException($"'{what}' is a {property.Kind}, which can't be read as {type.Name}.");
        }
    }

    private static bool IsNumber(Type type) =>
        type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(sbyte) || type == typeof(byte)
        || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort) || type == typeof(float) || type == typeof(double);

    private static void Write(byte* container, Property property, object? value, Arena arena, string what)
    {
        var at = container + property.Offset;
        if (value is byte[] raw)
        {
            if (raw.Length != property.Size)
            {
                throw new InvalidOperationException($"The {what} is {property.Size} bytes, not {raw.Length}.");
            }

            raw.CopyTo(new Span<byte>(at, raw.Length));
            return;
        }

        try
        {
            switch (property.Kind)
            {
                case "BoolProperty":
                {
                    var isSet = Convert.ToBoolean(value ?? false);
                    var field = (byte*)property.Address + BoolFieldSizeOffset;
                    var mask = field[0] == 1 && field[3] != 0 ? field[3] : (byte)0xFF;
                    var target = at + (field[0] == 1 ? field[1] : 0);
                    *target = isSet ? (byte)(*target | mask) : (byte)(*target & ~mask);
                    return;
                }

                case "ByteProperty" or "EnumProperty" or "Int8Property" or "Int16Property" or "IntProperty" or "Int64Property"
                    or "UInt16Property" or "UInt32Property" or "UInt64Property":
                {
                    var number = value is null ? 0 : value is ulong big ? unchecked((long)big) : Convert.ToInt64(value);
                    switch (property.Size)
                    {
                        case 1: *at = unchecked((byte)number); break;
                        case 2: *(short*)at = unchecked((short)number); break;
                        case 4: *(int*)at = unchecked((int)number); break;
                        case 8: *(long*)at = number; break;
                        default: throw new InvalidOperationException($"The {what} has an unexpected size, {property.Size}.");
                    }

                    return;
                }

                case "FloatProperty":
                    *(float*)at = Convert.ToSingle(value ?? 0f);
                    return;
                case "DoubleProperty":
                    *(double*)at = Convert.ToDouble(value ?? 0d);
                    return;
                case "NameProperty":
                    *(FName*)at = FName.FromString(ToText(value, what));
                    return;
                case "StrProperty":
                    *(FString*)at = arena.String(ToText(value, what));
                    return;
                case "TextProperty":
                    *(FText*)at = arena.Text(ToText(value, what));
                    return;
                case "ObjectProperty" or "ClassProperty":
                    *(nint*)at = value switch
                    {
                        null => 0,
                        nint pointer => pointer,
                        _ => throw new InvalidOperationException($"The {what} takes a widget or null."),
                    };
                    return;
                default:
                    throw new InvalidOperationException(
                        $"The {what} is a {property.Kind}: pass it as a byte array of {property.Size} bytes.");
            }
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
        {
            throw new InvalidOperationException($"The {what} ({property.Kind}) can't be set from {value?.GetType().Name ?? "null"}.", ex);
        }
    }

    /// <param name="container">Where the property is.</param>
    /// <param name="property">The property.</param>
    /// <param name="type">The type to give it as.</param>
    /// <param name="isOwned">The value was made by a call for us, so its memory is ours to free.</param>
    private static object? Read(byte* container, Property property, Type type, bool isOwned)
    {
        var at = container + property.Offset;
        if (type == typeof(byte[]))
        {
            return new ReadOnlySpan<byte>(at, property.Size).ToArray();
        }

        switch (property.Kind)
        {
            case "BoolProperty":
            {
                var field = (byte*)property.Address + BoolFieldSizeOffset;
                var mask = field[0] == 1 && field[3] != 0 ? field[3] : (byte)0xFF;
                return (*(at + (field[0] == 1 ? field[1] : 0)) & mask) != 0;
            }

            case "FloatProperty":
                return ConvertNumber(*(float*)at, type);
            case "DoubleProperty":
                return ConvertNumber(*(double*)at, type);
            case "NameProperty":
                return ((FName*)at)->ToString();
            case "StrProperty":
            {
                var text = ((FString*)at)->ToString();
                if (isOwned && ((FString*)at)->Chars.Data != null && _free != null)
                {
                    _free(((FString*)at)->Chars.Data);
                    *(FString*)at = default;
                }

                return text;
            }

            case "TextProperty":
            {
                var text = TextToString((FText*)at);
                if (isOwned)
                {
                    ((FText*)at)->Release();
                }

                return text;
            }

            case "ObjectProperty" or "ClassProperty":
                return *(nint*)at;
            default:
            {
                var number = property.Size switch
                {
                    1 => property.Kind == "Int8Property" ? *(sbyte*)at : (long)*at,
                    2 => property.Kind == "UInt16Property" ? *(ushort*)at : (long)*(short*)at,
                    4 => property.Kind == "UInt32Property" ? *(uint*)at : (long)*(int*)at,
                    _ => *(long*)at,
                };
                return type.IsEnum ? Enum.ToObject(type, number) : ConvertNumber(number, type);
            }
        }
    }

    private static object ConvertNumber(double number, Type type) => Convert.ChangeType(number, type);

    private static object ConvertNumber(long number, Type type) => Convert.ChangeType(number, type);

    private static string ToText(object? value, string what) => value switch
    {
        null => "",
        string text => text,
        _ => throw new InvalidOperationException($"The {what} takes a string."),
    };

    /// <summary>Makes an FText the way Blueprints do, through <c>KismetTextLibrary.Conv_StringToText</c>. One reference is
    /// ours.</summary>
    private static FText MakeText(string text)
    {
        var library = TextLibrary();
        var block = stackalloc byte[0x30]; // FString InString, FText ReturnValue
        new Span<byte>(block, 0x30).Clear();
        fixed (char* data = text)
        {
            // The library copies the characters into the text, so they can stay in managed memory for the call.
            *(FString*)block = new FString { Chars = new TArray<char> { Data = data, Num = text.Length + 1, Max = text.Length + 1 } };
            library->ProcessEvent(library->FindFunction("Conv_StringToText"), block);
        }

        return *(FText*)(block + 0x10);
    }

    private static string TextToString(FText* text)
    {
        if (text->Data == null)
        {
            return "";
        }

        var library = TextLibrary();
        var block = stackalloc byte[0x30]; // FText InText, FString ReturnValue
        new Span<byte>(block, 0x30).Clear();
        *(FText*)block = *text; // a copy without a reference of its own: the library only reads it
        library->ProcessEvent(library->FindFunction("Conv_TextToString"), block);
        var result = (FString*)(block + 0x18);
        var value = result->ToString();
        if (result->Chars.Data != null && _free != null)
        {
            _free(result->Chars.Data);
        }

        return value;
    }

    private static UObject* TextLibrary()
    {
        _textLibrary = _textLibrary != null ? _textLibrary : WidgetHost.FindObject("Default__KismetTextLibrary");
        if (_textLibrary == null)
        {
            throw new InvalidOperationException("The game's KismetTextLibrary was not found.");
        }

        return _textLibrary;
    }

    /// <summary>What a call needs for its length: strings in native memory, texts to let go of afterwards.</summary>
    private sealed class Arena : IDisposable
    {
        private readonly List<nint> _strings = [];
        private readonly List<FText> _texts = [];

        public FString String(string text)
        {
            var data = (char*)NativeMemory.Alloc((nuint)(text.Length + 1), sizeof(char));
            text.AsSpan().CopyTo(new Span<char>(data, text.Length));
            data[text.Length] = '\0';
            _strings.Add((nint)data);
            return new FString { Chars = new TArray<char> { Data = data, Num = text.Length + 1, Max = text.Length + 1 } };
        }

        public FText Text(string text)
        {
            var made = MakeText(text);
            _texts.Add(made);
            return made;
        }

        public void Dispose()
        {
            foreach (var data in _strings)
            {
                NativeMemory.Free((void*)data);
            }

            foreach (var text in _texts)
            {
                var copy = text;
                copy.Release();
            }
        }
    }
}
