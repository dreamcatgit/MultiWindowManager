namespace WinMux.Core.Scripts;

/// <summary>
/// An immutable snapshot of the saved scripts.
///
/// Mutations return a new catalog rather than editing in place, so the shell can keep one shared
/// current value and notify every window when it changes, without risking a half-mutated read.
/// Identity is by <see cref="ScriptId"/>; a later duplicate replaces the earlier entry at the same
/// position so a re-save does not reorder the user's list.
/// </summary>
public sealed class ScriptCatalog
{
    /// <summary>A catalog with no entries.</summary>
    public static ScriptCatalog Empty { get; } = new([]);

    private readonly Dictionary<ScriptId, ScriptEntry> _byId;

    private ScriptCatalog(IEnumerable<ScriptEntry> entries)
    {
        var ordered = new List<ScriptEntry>();
        _byId = new Dictionary<ScriptId, ScriptEntry>();

        foreach (var entry in entries)
        {
            if (_byId.TryGetValue(entry.Id, out var existing))
            {
                var index = ordered.IndexOf(existing);
                ordered[index] = entry;
                _byId[entry.Id] = entry;
            }
            else
            {
                _byId[entry.Id] = entry;
                ordered.Add(entry);
            }
        }

        All = ordered;
    }

    /// <summary>Builds a catalog from entries, keeping the last copy of any duplicate id.</summary>
    public static ScriptCatalog From(IEnumerable<ScriptEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return new ScriptCatalog(entries);
    }

    /// <summary>All entries in their stored order.</summary>
    public IReadOnlyList<ScriptEntry> All { get; }

    /// <summary>Whether an entry with this id exists.</summary>
    public bool Contains(ScriptId id) => _byId.ContainsKey(id);

    /// <summary>Returns the entry for an id, or null when absent.</summary>
    public ScriptEntry? Find(ScriptId id) => _byId.TryGetValue(id, out var entry) ? entry : null;

    /// <summary>Inserts or replaces an entry, preserving position on update.</summary>
    public ScriptCatalog With(ScriptEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var next = new List<ScriptEntry>(All.Count + 1);
        var replaced = false;
        foreach (var existing in All)
        {
            if (existing.Id == entry.Id)
            {
                next.Add(entry);
                replaced = true;
            }
            else
            {
                next.Add(existing);
            }
        }

        if (!replaced) next.Add(entry);
        return new ScriptCatalog(next);
    }

    /// <summary>Removes the entry with this id; unknown ids are a no-op.</summary>
    public ScriptCatalog Without(ScriptId id) => new(All.Where(entry => entry.Id != id));

    /// <summary>Entries grouped by their <see cref="ScriptEntry.Group"/>; empty group is first.</summary>
    public IEnumerable<IGrouping<string, ScriptEntry>> Grouped()
    {
        var groups = All.GroupBy(
            entry => string.IsNullOrWhiteSpace(entry.Group) ? string.Empty : entry.Group,
            StringComparer.Ordinal);
        return groups.OrderBy(group => group.Key.Length == 0 ? 0 : 1)
            .ThenBy(group => group.Key, StringComparer.Ordinal);
    }

    /// <summary>Filters entries by name, path, or group; a blank query returns everything.</summary>
    public IEnumerable<ScriptEntry> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return All;

        var text = query.Trim();
        return All.Where(entry =>
            entry.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            entry.Path.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            entry.Group.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Produces an id that is not already taken, derived from a display name. Repeated names gain a
    /// <c>-2</c>, <c>-3</c>, … suffix rather than failing, so importing a folder never errors on a
    /// duplicate the user cannot fix at the command line.
    /// </summary>
    public ScriptId MakeUniqueId(string? name)
    {
        var baseId = ScriptId.Make(name);
        if (TryCreateUnique(baseId, out var id)) return id;

        for (var n = 2; ; n++)
        {
            var candidate = $"{baseId}-{n}";
            if (candidate.Length > ScriptId.MaximumLength)
                candidate = candidate[..ScriptId.MaximumLength].TrimEnd('-');
            if (candidate.Length == 0) candidate = "script";
            if (TryCreateUnique(candidate, out id)) return id;
        }
    }

    private bool TryCreateUnique(string candidate, out ScriptId id)
    {
        if (ScriptId.TryCreate(candidate, out id) && !Contains(id)) return true;
        id = default;
        return false;
    }
}
