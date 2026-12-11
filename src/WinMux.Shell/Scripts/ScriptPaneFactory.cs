using WinMux.Core.Model;
using WinMux.Core.Scripts;

namespace WinMux.Shell.Scripts;

/// <summary>
/// Turns a script into an ordinary terminal pane.
///
/// There is deliberately no script pane kind: the layout, providers, and session already know how
/// to host a terminal, and PowerShell running <c>-File &lt;script&gt;</c> is exactly that. The
/// descriptor keeps the script path and id in <c>Extras</c> so restore can pause instead of
/// re-running it, while the full command line lives only in <c>Args</c>.
/// </summary>
internal static class ScriptPaneFactory
{
    /// <summary>Creates a pane for a saved catalog entry, using its arguments and shell preference.</summary>
    public static Pane Create(ScriptEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var program = ScriptShellResolver.Resolve(entry.Shell);
        var plan = ScriptLaunchSpec.Build(entry, entry.Arguments, program);
        var descriptor = new RestoreDescriptor
        {
            Kind = PaneKind.Terminal,
            Title = entry.Name,
            // The script owns the tab's name. Without this a shell-reported title would replace it
            // on the first command the script runs.
            TitleIsCustom = true,
            Program = plan.Program,
            Args = plan.Arguments,
            Cwd = new WorkingDirectory(plan.WorkingDirectory, CwdSource.LaunchDirectory, DateTimeOffset.UtcNow),
            Extras = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [ScriptKeys.Path] = entry.Path,
                [ScriptKeys.Id] = entry.Id.Value,
            },
        };

        return new Pane(PaneId.New(), PaneKind.Terminal, entry.Name, descriptor);
    }

    /// <summary>
    /// Creates a pane for an unsaved script, such as one dragged in from the file manager. The
    /// script is not added to the catalog; it gets a generated id so the tab is still identifiable.
    /// </summary>
    public static Pane Create(string scriptPath, string? scriptId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptPath);

        var fullPath = Path.GetFullPath(scriptPath);
        var name = Path.GetFileNameWithoutExtension(fullPath);
        var id = ScriptId.TryCreate(scriptId, out var parsed)
            ? parsed
            : ScriptId.Create(ScriptId.Make(name));

        return Create(new ScriptEntry { Id = id, Name = name, Path = fullPath });
    }
}
