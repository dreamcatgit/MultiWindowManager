namespace WinMux.Core.Scripts;

/// <summary>
/// Keys written into <see cref="Model.RestoreDescriptor.Extras"/> for a script pane.
///
/// Only identity and path live here. The command line already lives in <c>Args</c>, and a second
/// copy would be one more thing that can disagree after an edit.
/// </summary>
public static class ScriptKeys
{
    /// <summary>Absolute path to the <c>.ps1</c> file.</summary>
    public const string Path = "script_path";

    /// <summary>Catalog id, absent for a script dragged in without being saved first.</summary>
    public const string Id = "script_id";
}
