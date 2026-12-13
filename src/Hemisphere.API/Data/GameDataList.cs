using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Hemisphere.Data;

/// <summary>A list read from the game's own data, in the game's order, looked up by <see cref="GameDataEntry.Code"/>.</summary>
/// <remarks>Empty until the game has loaded its data, shortly after it starts; see <see cref="IsLoaded"/>. The list then
/// fills in and doesn't change again. Can be used from any thread.</remarks>
public sealed class GameDataList<T> : IReadOnlyCollection<T> where T : GameDataEntry
{
    private readonly string _kind;
    private volatile Contents? _contents;

    internal GameDataList(string kind) => _kind = kind;

    /// <summary>Whether the game's data is loaded. False during the first moments of the game, which can include a
    /// plugin's <c>Initialize</c>, and on game versions Hemisphere can't read it from.</summary>
    public bool IsLoaded => _contents is not null;

    /// <inheritdoc/>
    public int Count => _contents?.Entries.Length ?? 0;

    /// <summary>The entry with this code. Upper and lower case are the same.</summary>
    /// <exception cref="KeyNotFoundException">There is no such code; the message names it.</exception>
    /// <exception cref="InvalidOperationException">The list is not loaded.</exception>
    public T this[string code]
    {
        get
        {
            ArgumentNullException.ThrowIfNull(code);
            var contents = _contents ?? throw new InvalidOperationException(
                $"The {_kind} list is not loaded, so '{code}' can't be looked up. Look it up when it is needed, such as when a menu entry is chosen, or check IsLoaded.");
            return contents.ByCode.TryGetValue(code, out var entry) ? entry : throw new KeyNotFoundException(
                $"There is no {_kind} with the code '{code}'. The codes are: {string.Join(", ", contents.Entries.Select(static e => e.Code))}.");
        }
    }

    /// <summary>Gets the entry with this code; false when there is none or the list is not loaded.</summary>
    public bool TryGet(string code, [NotNullWhen(true)] out T? entry)
    {
        entry = null;
        return _contents is { } contents && contents.ByCode.TryGetValue(code, out entry);
    }

    /// <summary>Gets the entry with this <see cref="GameDataEntry.Id"/>, for numbers read from the game; false when there is
    /// none or the list is not loaded.</summary>
    public bool TryGetById(int id, [NotNullWhen(true)] out T? entry)
    {
        entry = null;
        return _contents is { } contents && contents.ById.TryGetValue(id, out entry);
    }

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)(_contents?.Entries ?? [])).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Fills the list. IDs and codes have to be unique.</summary>
    internal void Load(IEnumerable<T> entries) => _contents = new Contents([.. entries]);

    private sealed class Contents(T[] entries)
    {
        public T[] Entries { get; } = entries;

        public Dictionary<string, T> ByCode { get; } = entries.ToDictionary(static e => e.Code, StringComparer.OrdinalIgnoreCase);

        public Dictionary<int, T> ById { get; } = entries.ToDictionary(static e => e.Id);
    }
}
