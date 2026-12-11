namespace WinMux.Core.Scripts;

/// <summary>
/// The PowerShell execution policy a script pane requests.
///
/// <see cref="Default"/> leaves the machine policy alone. The catalog defaults to
/// <see cref="RemoteSigned"/>, which runs local scripts while still blocking downloaded ones;
/// <see cref="Bypass"/> is an explicit per-entry choice, not the product default.
/// A machine Group Policy can still override any value passed here.
/// </summary>
public enum ScriptExecutionPolicy
{
    /// <summary>Do not pass <c>-ExecutionPolicy</c>; the machine policy applies.</summary>
    Default,

    /// <summary>Local scripts run; downloaded scripts need a signature.</summary>
    RemoteSigned,

    /// <summary>No policy checks. Only for entries the user deliberately marked.</summary>
    Bypass,
}
