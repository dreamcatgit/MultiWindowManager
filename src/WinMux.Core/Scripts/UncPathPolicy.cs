namespace WinMux.Core.Scripts;

/// <summary>
/// Detects UNC paths (<c>\\server\share</c>) and produces guidance, because PowerShell started with
/// a UNC working directory often fails or runs with an unexpected <c>$PWD</c>.
///
/// String-only and platform-free: on non-Windows hosts a leading <c>\\</c> is rare enough that
/// flagging it is harmless, and the check never touches the file system.
/// </summary>
public static class UncPathPolicy
{
    /// <summary>True when <paramref name="path"/> is a UNC path (starts with <c>\\</c> or <c>//</c>).</summary>
    public static bool IsUnc(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var trimmed = path.AsSpan().TrimStart();
        return trimmed.StartsWith(@"\\") || trimmed.StartsWith("//");
    }

    /// <summary>
    /// A short, user-facing warning when <paramref name="path"/> is a UNC working directory, or
    /// null when the path is fine. Suggests mapping the share to a drive letter or copying the
    /// script to a local directory — the two fixes that actually help.
    /// </summary>
    public static string? DescribeWorkingDirectory(string? path) =>
        IsUnc(path)
            ? "Working directory is a UNC path (\\\\server\\share). PowerShell may refuse to start here. " +
              "Map the share to a drive letter, or run the script from a local directory."
            : null;
}
