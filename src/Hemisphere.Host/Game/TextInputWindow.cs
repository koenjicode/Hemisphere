using System.Runtime.InteropServices;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Flow;
using PolarisStructs.Unreal.Core;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// One text entry modal: the game's "Session Name" dialog (<see cref="TextInputDialog"/>) with the plugin's title and limits.
/// <list type="bullet">
/// <item>Its texts are looked up by ID, so they are replaced in <see cref="MainMenuHooks"/>' text lookup hook while it is
/// open.</item>
/// <item>Its limits are fixed numbers in the script of its input box, which every such dialog shares. They are changed as soon
/// as the widget is there, and put back when it closes, so the game's own dialogs keep theirs.</item>
/// </list>
/// Game thread only, and not inside a screen's fiber.
/// </summary>
internal sealed unsafe class TextInputWindow
{
    private const string TitleTextId = "TEXT_000_UI_SESSION_116";   // "Enter a session name."
    private const string WarningTextId = "TEXT_000_UI_SESSION_142"; // "Enter a session name with 4-15 characters."
    private const string InputBoxName = "WBP_UI_PM_FormNoBGButton";
    private const string InputBoxScript = "ExecuteUbergraph_WBP_UI_PM_FormNoBGButton";
    private const string MaxLengthLabel = "TB_num2"; // the "/15" after the number of characters, a fixed text
    private const int LoadTimeoutTicks = 600;

    private enum Limit
    {
        MinLength,
        MaxLength,
        Digits,
    }

    /// <summary>A limit in the input box's script: a number passed to a library function, as in
    /// <c>LessEqual_IntInt(length, 15)</c>.</summary>
    /// <param name="Function">The input box's function whose script it is in.</param>
    /// <param name="Call">The library function.</param>
    /// <param name="GameValue">The number the game has there.</param>
    /// <param name="Limit">Which of the plugin's limits goes there.</param>
    /// <param name="IsRequired">Whether the modal can't work without it. The box also cuts off the text while the player types,
    /// but how often differs between versions of the widget, and the check on confirming covers it.</param>
    private readonly record struct ScriptLimit(string Function, string Call, int GameValue, Limit Limit, bool IsRequired);

    private static readonly ScriptLimit[] ScriptLimits =
    [
        new("IsEnableLength", "GreaterEqual_IntInt", 4, Limit.MinLength, true),
        new("IsEnableLength", "LessEqual_IntInt", 15, Limit.MaxLength, true),
        new("IsEnableNumber", "LessEqual_IntInt", 6, Limit.Digits, true),
        new(InputBoxScript, "LessEqual_IntInt", 15, Limit.MaxLength, false), // is the text too long
        new(InputBoxScript, "Left", 15, Limit.MaxLength, false),             // cuts it off
    ];

    // Such a call in a script: 68 <function> 00 <variable> 1D <number> 16.
    private const byte CallMath = 0x68;
    private const byte LocalVariable = 0x00;
    private const byte IntConst = 0x1D;
    private const byte EndFunctionParms = 0x16;
    private const int CallVariable = 9;
    private const int CallConst = 18;
    private const int CallNumber = 19;
    private const int CallEnd = 23;

    /// <summary>A number that was changed, with what is needed to tell that it is still the same one.</summary>
    private readonly record struct ChangedNumber(nint Function, int ObjectIndex, nint Script, int Offset, int GameValue, int Value);

    private static bool s_hasLoggedScript;

    private readonly TextInputOptions _options;
    private readonly MainMenuHooks _text;
    private readonly List<ChangedNumber> _changed = [];
    private TextInputDialog* _dialog;
    private bool _isReady;
    private int _loadTicks;

    /// <summary>Opens the dialog.</summary>
    public TextInputWindow(TextInputOptions options, MainMenuHooks text)
    {
        _options = options;
        _text = text;
        text.ReplaceText(TitleTextId, options.Title.Resolve());
        text.ReplaceText(WarningTextId, options.MinLength == options.MaxLength
            ? $"Enter {options.MinLength} characters."
            : $"Enter {options.MinLength}-{options.MaxLength} characters.");
        _dialog = TextInputDialog.Create();
        if (_dialog == null)
        {
            RestoreTexts();
            throw new InvalidOperationException("The game could not create a text entry dialog.");
        }
    }

    public static bool IsAvailable =>
        TextInputDialog.Addresses.Create.Value != 0 && FUObjectArray.Addresses.Instance.Value != 0
        && FName.Addresses.Ctor.Value != 0 && UClass.Addresses.FindFunctionByName.Value != 0;

    /// <summary>The confirmed text, or null when the player cancelled. Set once <see cref="Update"/> returns true.</summary>
    public string? Result { get; private set; }

    /// <summary>Call every tick. True once the dialog has closed; then call <see cref="Close"/>.</summary>
    public bool Update()
    {
        if (_dialog->HasClosed)
        {
            Result = _dialog->IsConfirmed ? _dialog->GetText()->ToString() : null;
            return true;
        }

        var widget = _dialog->Widget.Get();
        if (_isReady)
        {
            return widget == null; // gone without closing, as when the game unloads the level
        }

        if (widget != null)
        {
            Prepare(widget);
            _isReady = true;
        }
        else if (++_loadTicks == LoadTimeoutTicks)
        {
            throw new InvalidOperationException("The game did not load the text entry dialog.");
        }

        return false;
    }

    /// <summary>Puts the game's limits back and deletes the dialog, also when the player is not done with it.
    /// <see cref="RestoreTexts"/> has to follow.</summary>
    public void Close()
    {
        var dialog = _dialog;
        if (dialog == null)
        {
            return;
        }

        _dialog = null;
        RestoreLimits();
        var hasClosed = dialog->HasClosed;
        if (!hasClosed)
        {
            var widget = (TextInputWidget*)dialog->Widget.Get();
            if (widget != null)
            {
                widget->OnClose = 0; // it would call the deleted dialog
            }
        }

        dialog->Destroy(true);
        if (!hasClosed)
        {
            EndTyping();
        }
    }

    /// <summary>Gives the dialog's texts back to the game.</summary>
    public void RestoreTexts()
    {
        _text.ReplaceText(TitleTextId, null);
        _text.ReplaceText(WarningTextId, null);
    }

    /// <summary>Sets the limits and the starting text. The widget is on screen from this tick.</summary>
    private void Prepare(UObject* widget)
    {
        var inputBox = FindPart(widget, InputBoxName);
        if (inputBox == null)
        {
            throw new InvalidOperationException("The text entry dialog has no input box that Hemisphere knows.");
        }

        ChangeLimits(inputBox);
        ShowMaxLength(inputBox);
        if (_options.Text.Length != 0)
        {
            fixed (char* text = _options.Text)
            {
                var value = ToFString(text, _options.Text.Length);
                Call(widget, "SetSessionName", &value);
            }
        }
    }

    /// <summary>Puts the plugin's limit in the counter. Only this dialog's own label changes, so there is nothing to put back.</summary>
    private void ShowMaxLength(UObject* inputBox)
    {
        var label = FindPart(inputBox, MaxLengthLabel);
        var library = Find("Default__KismetTextLibrary");
        if (label == null || library == null)
        {
            Logger.Warning("Text entry: the counter's label was not found, so it shows the game's limit.");
            return;
        }

        var value = $"/{_options.MaxLength}";
        fixed (char* text = value)
        {
            var convert = new StringToTextParams { String = ToFString(text, value.Length) };
            Call(library, "Conv_StringToText", &convert);
            Call(label, "SetText", &convert.ReturnValue); // the label takes a reference of its own
            convert.ReturnValue.Release();
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 0x28)]
    private struct StringToTextParams
    {
        [FieldOffset(0x0)] public FString String;
        [FieldOffset(0x10)] public FText ReturnValue;
    }

    /// <summary>A view of a .NET string, which ends with a null character too.</summary>
    private static FString ToFString(char* text, int length) =>
        new() { Chars = new TArray<char> { Data = text, Num = length + 1, Max = length + 1 } };

    /// <summary>The part of a widget with this name. The widget's class has templates with the same names.</summary>
    private static UObject* FindPart(UObject* widget, string name)
    {
        var wanted = FName.FromString(name);
        var objects = FUObjectArray.Instance();
        for (int i = 0, count = objects->Count; i < count; i++)
        {
            var candidate = objects->GetObject(i);
            if (candidate != null && candidate->NamePrivate == wanted && candidate->OuterPrivate != null
                && candidate->OuterPrivate->OuterPrivate == widget)
            {
                return candidate;
            }
        }

        return null;
    }

    private static UObject* Find(string name)
    {
        var wanted = FName.FromString(name);
        var objects = FUObjectArray.Instance();
        for (int i = 0, count = objects->Count; i < count; i++)
        {
            var candidate = objects->GetObject(i);
            if (candidate != null && candidate->NamePrivate == wanted)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Changes all limits, or none of them when one that is needed is not there.</summary>
    private void ChangeLimits(UObject* inputBox)
    {
        var changes = new List<ChangedNumber>();
        foreach (var limit in ScriptLimits)
        {
            var function = inputBox->FindFunction(limit.Function);
            if (function == null)
            {
                throw new InvalidOperationException($"The text entry dialog has no function '{limit.Function}'.");
            }

            var script = function->Script;
            var value = limit.Limit switch
            {
                Limit.MinLength => _options.MinLength,
                Limit.MaxLength => _options.MaxLength,
                _ => int.MaxValue,
            };
            var count = 0;
            for (var i = 0; script.Data != null && i + CallEnd < script.Num; i++)
            {
                if (IsCall(script.Data + i, limit))
                {
                    count++;
                    changes.Add(new ChangedNumber(
                        (nint)function, ((UObject*)function)->InternalIndex, (nint)script.Data, i + CallNumber, limit.GameValue, value));
                }
            }

            if (count != 0)
            {
                continue;
            }

            var problem = $"{limit.Function} has no {limit.Call} with {limit.GameValue} (script size {script.Num})";
            if (limit.IsRequired)
            {
                throw new InvalidOperationException($"The script of the text entry dialog has changed: {problem}.");
            }

            if (!s_hasLoggedScript)
            {
                s_hasLoggedScript = true;
                Logger.Warning($"Text entry: {problem}, so the box may not cut off long text where it should. "
                    + $"Script: {Convert.ToHexString(script.AsSpan())}");
            }
        }

        Logger.Info($"Text entry: changing {changes.Count} limits, at {string.Join(", ", changes.Select(static c => c.Offset))}.");
        foreach (var change in changes)
        {
            WriteNumber((byte*)change.Script, change.Offset, change.Value);
            _changed.Add(change);
        }
    }

    private static bool IsCall(byte* code, ScriptLimit limit) =>
        code[0] == CallMath && code[CallVariable] == LocalVariable && code[CallConst] == IntConst && code[CallEnd] == EndFunctionParms
        && ReadNumber(code, CallNumber) == limit.GameValue
        && (*(UObject**)(code + 1))->GetName() == limit.Call;

    private void RestoreLimits()
    {
        foreach (var change in _changed)
        {
            // When the game has unloaded the widget, the numbers went with it: it loads them anew next time.
            var function = (UFunction*)FUObjectArray.Instance()->GetObject(change.ObjectIndex);
            if ((nint)function == change.Function && (nint)function->Script.Data == change.Script
                && ReadNumber(function->Script.Data, change.Offset) == change.Value)
            {
                WriteNumber(function->Script.Data, change.Offset, change.GameValue);
            }
        }

        _changed.Clear();
    }

    // The numbers are not aligned.
    private static int ReadNumber(byte* script, int offset) => MemoryMarshal.Read<int>(new ReadOnlySpan<byte>(script + offset, sizeof(int)));

    private static void WriteNumber(byte* script, int offset, int value) =>
        MemoryMarshal.Write(new Span<byte>(script + offset, sizeof(int)), in value);

    /// <summary>The keyboard doesn't work as a pad while the player types. The widget turns that back on when typing ends, so
    /// this does it when the dialog has to go before that.</summary>
    private static void EndTyping()
    {
        var library = Find("Default__LobbyBlueprintFunctionLibrary");
        if (library == null)
        {
            Logger.Warning("Text entry: could not turn the keyboard back into a pad.");
            return;
        }

        var value = true;
        Call(library, "LobbyTreatKeyboardAsGamepad", &value);
    }

    private static void Call(UObject* target, string function, void* parameters)
    {
        var found = target->FindFunction(function);
        if (found == null)
        {
            throw new InvalidOperationException($"The game has no '{function}' to call.");
        }

        target->ProcessEvent(found, parameters);
    }
}
