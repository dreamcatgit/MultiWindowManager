using WinMux.Core.Scripts;

namespace WinMux.Shell.Scripts;

/// <summary>
/// The single, app-wide owner of the in-memory script catalog.
///
/// Multiple <see cref="MainWindow"/>s share one instance so a script imported in one window is
/// immediately runnable from another. All persistence goes through <see cref="ScriptsFile"/>, whose
/// lock also guards edits made by the CLI from another process; after a CLI edit the shell calls
/// <see cref="ReloadAsync"/> to pick up the change.
///
/// Mutation is copy-on-write: the public <see cref="Current"/> is always a complete snapshot, and
/// the <see cref="Changed"/> event carries the new one. Subscribers must marshal to the UI thread
/// themselves, because persistence runs off the UI thread.
/// </summary>
internal sealed class ScriptCatalogService
{
    private readonly string _path;
    private readonly object _gate = new();
    private ScriptCatalog _current = ScriptCatalog.Empty;
    private ScriptLoadResult _lastLoad = ScriptLoadResult.Empty;

    public ScriptCatalogService(string? path = null) =>
        _path = string.IsNullOrWhiteSpace(path) ? ScriptsFile.DefaultPath : path;

    /// <summary>The current snapshot. Always complete; never mutated in place.</summary>
    public ScriptCatalog Current
    {
        get { lock (_gate) return _current; }
    }

    /// <summary>Errors from the most recent load, for display in the library window.</summary>
    public IReadOnlyList<string> LoadErrors
    {
        get { lock (_gate) return _lastLoad.Errors; }
    }

    /// <summary>Raised with the new catalog after any load, reload, or mutation.</summary>
    public event EventHandler<ScriptCatalog>? Changed;

    /// <summary>Loads the catalog from disk. Call once at startup.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var result = await ScriptsFile.LoadAsync(_path, cancellationToken).ConfigureAwait(false);
        Publish(result);
    }

    /// <summary>Re-reads the file from disk, e.g. after a CLI command edited it.</summary>
    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        var result = await ScriptsFile.LoadAsync(_path, cancellationToken).ConfigureAwait(false);
        Publish(result);
    }

    /// <summary>
    /// Imports a <c>.ps1</c> file as a new catalog entry, generating a unique id from its name.
    /// Returns the created entry.
    /// </summary>
    public async Task<ScriptEntry> ImportAsync(
        string scriptPath,
        string? name = null,
        string? group = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptPath);
        var fullPath = Path.GetFullPath(scriptPath);
        if (!ScriptLaunchSpec.IsRunnable(fullPath))
            throw new ArgumentException($"'{fullPath}' is not a .ps1 script.", nameof(scriptPath));

        ScriptEntry? created = null;
        var result = await ScriptsFile.MutateAsync(_path, catalog =>
        {
            var displayName = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(fullPath) : name;
            var id = catalog.MakeUniqueId(displayName);
            created = new ScriptEntry
            {
                Id = id,
                Name = displayName,
                Path = fullPath,
                Group = group ?? string.Empty,
            };
            return catalog.With(created);
        }, cancellationToken).ConfigureAwait(false);

        Publish(result);
        return created!;
    }

    /// <summary>Inserts or replaces a fully specified entry.</summary>
    public async Task<ScriptEntry> AddOrUpdateAsync(ScriptEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var result = await ScriptsFile.MutateAsync(_path, catalog => catalog.With(entry), cancellationToken)
            .ConfigureAwait(false);
        Publish(result);
        return entry;
    }

    /// <summary>Removes an entry by id; returns whether one existed.</summary>
    public async Task<bool> RemoveAsync(ScriptId id, CancellationToken cancellationToken = default)
    {
        var existed = false;
        var result = await ScriptsFile.MutateAsync(_path, catalog =>
        {
            existed = catalog.Contains(id);
            return catalog.Without(id);
        }, cancellationToken).ConfigureAwait(false);
        Publish(result);
        return existed;
    }

    /// <summary>Records that a script was run, bumping its count and last-run timestamp.</summary>
    public async Task MarkRunAsync(ScriptId id, CancellationToken cancellationToken = default)
    {
        var result = await ScriptsFile.MutateAsync(_path, catalog =>
        {
            if (catalog.Find(id) is not { } entry) return catalog;
            return catalog.With(entry with
            {
                RunCount = entry.RunCount + 1,
                LastRunAt = DateTimeOffset.UtcNow,
            });
        }, cancellationToken).ConfigureAwait(false);
        Publish(result);
    }

    private void Publish(ScriptLoadResult result)
    {
        ScriptCatalog snapshot;
        lock (_gate)
        {
            _current = result.Catalog;
            _lastLoad = result;
            snapshot = _current;
        }
        Changed?.Invoke(this, snapshot);
    }
}
