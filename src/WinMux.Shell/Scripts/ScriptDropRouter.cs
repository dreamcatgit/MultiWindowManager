using Avalonia.Input;
using Avalonia.Platform.Storage;
using WinMux.Core.Scripts;

namespace WinMux.Shell.Scripts;

/// <summary>
/// Extracts runnable script paths from a system file drag.
///
/// The shell has two drop surfaces (the window canvas and a tab strip) and both need the same
/// filtering: real local paths only, <c>.ps1</c> only, no duplicates. Keeping that in one place
/// stops the two surfaces from disagreeing about what is droppable.
/// </summary>
internal static class ScriptDropRouter
{
    public static bool TryGetScriptPaths(DragEventArgs e, out IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(e);

        paths = [];
        if (e.DataTransfer?.TryGetFiles() is not { Length: > 0 } files) return false;

        var candidates = new List<string?>(files.Length);
        foreach (var file in files) candidates.Add(file.TryGetLocalPath());

        paths = FilterPaths(candidates);
        return paths.Count > 0;
    }

    /// <summary>
    /// Keeps existing local <c>.ps1</c> files, removes duplicates, and preserves drop order.
    /// Separate from Avalonia events so the rule can be tested without a drag session.
    /// </summary>
    internal static IReadOnlyList<string> FilterPaths(IEnumerable<string?> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        var comparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        var result = new List<string>();

        foreach (var path in candidates)
        {
            if (string.IsNullOrWhiteSpace(path) || !ScriptLaunchSpec.IsRunnable(path)) continue;
            if (!File.Exists(path)) continue;

            var fullPath = Path.GetFullPath(path);
            if (seen.Add(fullPath)) result.Add(fullPath);
        }

        return result;
    }
}
