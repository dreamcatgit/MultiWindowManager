namespace WinMux.Core.Scripts;

/// <summary>
/// The resolved command needed to run a script in a terminal pane.
/// </summary>
/// <param name="Program">Absolute shell path, resolved by the shell layer.</param>
/// <param name="Arguments">One list item per argument; the PTY layer adds Windows quoting.</param>
/// <param name="WorkingDirectory">Absolute directory, or empty to inherit the focused pane's.</param>
public readonly record struct ScriptLaunchPlan(
    string Program,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory);

/// <summary>
/// Builds the command line for a script pane.
///
/// This type is deliberately platform-free: it formats strings only. Finding the shell, checking
/// the file system, and starting the process belong to the shell layer. Arguments stay a list
/// because <c>PtySession</c> already quotes each Windows argument; joining them here would make a
/// path with a space depend on our own quoting being right.
/// </summary>
public static class ScriptLaunchSpec
{
    /// <summary>The extension <c>-File</c> can run.</summary>
    public const string ScriptExtension = ".ps1";

    /// <summary>A module is run by importing it, not by <c>-File</c>.</summary>
    public const string ModuleExtension = ".psm1";

    /// <summary>Whether a path names something this launcher can run (<c>.ps1</c> or <c>.psm1</c>).</summary>
    public static bool IsRunnable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var extension = Path.GetExtension(path);
        return string.Equals(extension, ScriptExtension, StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ModuleExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the path is a module that must be imported rather than dot-sourced.</summary>
    public static bool IsModule(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        string.Equals(Path.GetExtension(path), ModuleExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Builds the launch plan. The order is load-bearing: <c>-ExecutionPolicy</c> and
    /// <c>-NoExit</c> must precede the target, and everything after <c>-File &lt;script&gt;</c>
    /// belongs to the script.
    ///
    /// <c>.ps1</c> runs with <c>-File</c> and receives <paramref name="runtimeArguments"/>; a
    /// <c>.psm1</c> is a module, so it is imported with <c>-Command "Import-Module …"</c> instead
    /// (its functions then live in the <c>-NoExit</c> session), and <paramref name="runtimeArguments"/>
    /// are ignored because module import does not forward them.
    /// </summary>
    /// <exception cref="ArgumentException">The shell or script path is missing, or the path is not a <c>.ps1</c>/<c>.psm1</c>.</exception>
    public static ScriptLaunchPlan Build(
        ScriptEntry entry,
        IReadOnlyList<string> runtimeArguments,
        string resolvedShellProgram,
        string? inheritedWorkingDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(runtimeArguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(resolvedShellProgram);

        if (!IsRunnable(entry.Path))
            throw new ArgumentException(
                $"\"{entry.Path}\" is not a {ScriptExtension} or {ModuleExtension} file.",
                nameof(entry));

        var arguments = new List<string> { "-NoLogo" };
        if (!entry.LoadProfile) arguments.Add("-NoProfile");

        var policy = entry.ExecutionPolicy switch
        {
            ScriptExecutionPolicy.Bypass => "Bypass",
            ScriptExecutionPolicy.RemoteSigned => "RemoteSigned",
            _ => null,
        };
        if (policy is not null)
        {
            arguments.Add("-ExecutionPolicy");
            arguments.Add(policy);
        }

        if (entry.KeepOpen) arguments.Add("-NoExit");

        if (IsModule(entry.Path))
        {
            // One argument: the whole command line PowerShell parses. Single-quote the module path
            // so spaces survive; paths containing a literal single quote are out of scope (matching
            // the documented -File limitations).
            arguments.Add("-Command");
            arguments.Add($"Import-Module '{entry.Path}'");
        }
        else
        {
            arguments.Add("-File");
            arguments.Add(entry.Path);
            arguments.AddRange(runtimeArguments);
        }

        var workingDirectory = entry.WorkingDirectory;
        if (string.IsNullOrWhiteSpace(workingDirectory))
            workingDirectory = Path.GetDirectoryName(entry.Path) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(workingDirectory))
            workingDirectory = inheritedWorkingDirectory ?? string.Empty;

        return new ScriptLaunchPlan(resolvedShellProgram, arguments, workingDirectory);
    }
}
