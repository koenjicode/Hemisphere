using System.Reflection;

namespace Hemisphere.Host.Plugins;

/// <summary>A scoped service that can say how much of the game it holds for its plugin (hooks, menu entries, option
/// rows...). Counted before a plugin unloads, for the log, and again after, where anything not zero was left behind.</summary>
internal interface IOwnedReport
{
    void Report(OwnedReport report);
}

/// <summary>A plugin's event handlers on one host event; see <see cref="Framework.ScopedEvent{T}"/>.</summary>
internal interface IScopedEvent
{
    string EventName { get; }

    int Count { get; }

    /// <summary>Removes every handler, leaving the event usable.</summary>
    void Clear();
}

/// <summary>Helpers over a service's <see cref="IScopedEvent"/> fields.</summary>
internal static class ScopedEvents
{
    /// <summary>Clears every scoped event field of <paramref name="service"/> (its <c>UnbindAll</c>).</summary>
    public static void ClearAll(object service)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var field in service.GetType().GetFields(flags))
        {
            if (typeof(IScopedEvent).IsAssignableFrom(field.FieldType) && field.GetValue(service) is IScopedEvent scoped)
            {
                scoped.Clear();
            }
        }
    }
}

/// <summary>Counts of what a plugin's services hold, by kind ("hook", "option row", "Update handler").</summary>
internal sealed class OwnedReport
{
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];

    public int Total => _counts.Values.Sum();

    /// <param name="what">The singular noun, such as "hook".</param>
    /// <param name="count">How many; zero or less adds nothing.</param>
    public void Add(string what, int count)
    {
        if (count <= 0)
        {
            return;
        }

        if (!_counts.TryAdd(what, count))
        {
            _counts[what] += count;
        }
        else
        {
            _order.Add(what);
        }
    }

    /// <summary>Counts every service: its <see cref="IOwnedReport"/>, and the handlers in its scoped event fields.</summary>
    public static OwnedReport Of(IEnumerable<object> services)
    {
        var report = new OwnedReport();
        foreach (var service in services)
        {
            if (service is IOwnedReport owned)
            {
                owned.Report(report);
            }

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var field in service.GetType().GetFields(flags))
            {
                if (typeof(IScopedEvent).IsAssignableFrom(field.FieldType) && field.GetValue(service) is IScopedEvent scoped)
                {
                    report.Add($"{scoped.EventName} handler", scoped.Count);
                }
            }
        }

        return report;
    }

    /// <summary>"1 hook, 2 option rows, 3 Update handlers", or "nothing".</summary>
    public override string ToString() =>
        _order.Count == 0
            ? "nothing"
            : string.Join(", ", _order.Select(w => $"{_counts[w]} {(_counts[w] == 1 ? w : w + "s")}"));
}
