using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Hemisphere.Utility;

/// <summary>Checks on the methods that plugins hand over.</summary>
internal static class Handlers
{
    /// <summary>Refuses an <c>async</c> method where a normal one is expected. It would run as <c>async void</c>: nobody can wait
    /// for it, and an error after its first await would end the game.</summary>
    /// <param name="handler">The handler, returned as it is.</param>
    /// <param name="asyncName">Where an async handler belongs; null when there is no such place.</param>
    /// <param name="name">What the handler was given to.</param>
    /// <exception cref="ArgumentException">The handler is an <c>async</c> lambda or method.</exception>
    [return: NotNullIfNotNull(nameof(handler))]
    public static T? CheckNotAsync<T>(T? handler, string? asyncName, [CallerMemberName] string name = "")
        where T : Delegate
    {
        if (IsAsyncVoid(handler))
        {
            throw new ArgumentException(
                asyncName is null ? $"{name} can't take an async method." : $"An async method belongs in {asyncName}, not in {name}.", name);
        }

        return handler;
    }

    /// <summary>The same check, for a place that also takes methods that return a task.</summary>
    public static void CheckNotAsyncVoid(Delegate handler, string name)
    {
        if (IsAsyncVoid(handler))
        {
            throw new ArgumentException($"The method {handler.Method.Name} is async void. Make it return a Task: async Task.", name);
        }
    }

    private static bool IsAsyncVoid(Delegate? handler) =>
        handler is not null && handler.Method.ReturnType == typeof(void)
        && handler.Method.IsDefined(typeof(AsyncStateMachineAttribute), false);

    /// <summary>A normal method as one that returns a task, which is done when the method is.</summary>
    public static Func<Task> ToTask(Action handler, [CallerArgumentExpression(nameof(handler))] string name = "")
    {
        ArgumentNullException.ThrowIfNull(handler, name);
        CheckNotAsyncVoid(handler, name);
        return () =>
        {
            handler();
            return Task.CompletedTask;
        };
    }
}
