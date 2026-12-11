namespace WinMux.Core.Scripts;

/// <summary>
/// The outcome of reading the script catalog from disk.
///
/// Reading never throws on bad data: a typo in one entry must not wipe the rest, and a corrupt
/// file must never be overwritten by an empty catalog. Callers get a catalog plus the list of
/// problems, and decide whether saving is appropriate.
/// </summary>
public sealed record ScriptLoadResult(
    ScriptCatalog Catalog,
    IReadOnlyList<string> Errors,
    bool Loaded)
{
    /// <summary>What a missing file means: an empty library, no errors, loaded cleanly.</summary>
    public static ScriptLoadResult Empty { get; } = new(Scripts.ScriptCatalog.Empty, [], true);
}
