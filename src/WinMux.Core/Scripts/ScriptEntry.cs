namespace WinMux.Core.Scripts;

/// <summary>
/// A saved script the user can run in a terminal pane.
///
/// This is catalog data, not a pane kind: running an entry produces an ordinary terminal pane
/// whose program is PowerShell and whose arguments point at the script. The catalog therefore
/// never needs the layout tree or a provider to change.
/// </summary>
public sealed record ScriptEntry
{
    /// <summary>Stable ASCII identifier used by settings and the CLI.</summary>
    public required ScriptId Id { get; init; }

    /// <summary>The label shown in the script library and as the initial tab title.</summary>
    public required string Name { get; init; }

    /// <summary>Absolute path to a <c>.ps1</c> file.</summary>
    public required string Path { get; init; }

    /// <summary>Optional grouping label; empty means ungrouped.</summary>
    public string Group { get; init; } = string.Empty;

    /// <summary>Arguments passed to the script, one list item per argument.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Empty means the script's own directory.</summary>
    public string WorkingDirectory { get; init; } = string.Empty;

    /// <summary><c>pwsh</c>, <c>windows-powershell</c>, or an absolute shell path.</summary>
    public string Shell { get; init; } = "pwsh";

    public ScriptExecutionPolicy ExecutionPolicy { get; init; } = ScriptExecutionPolicy.RemoteSigned;

    /// <summary>When true, the user's PowerShell profile is loaded. Default is a clean run.</summary>
    public bool LoadProfile { get; init; }

    /// <summary>When true, pass <c>-NoExit</c> so the pane stays open after the script ends.</summary>
    public bool KeepOpen { get; init; }

    /// <summary>Number of completed runs, shown in the library.</summary>
    public int RunCount { get; init; }

    /// <summary>When the script was last started, if ever.</summary>
    public DateTimeOffset? LastRunAt { get; init; }
}
