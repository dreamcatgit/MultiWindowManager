namespace WinMux.Panes;

/// <summary>
/// Optional capability of a pane runtime backed by a process that can report run state and be
/// stopped.
///
/// Kept out of <see cref="IPaneRuntime"/> so non-process panes (file browsers, foreign windows)
/// are unaffected: a shell casts to this interface only when it wants run state or a stop button.
/// The implementer raises the ordinary <see cref="IPaneRuntime.StateChanged"/> event when the
/// process exits, which is what refreshes the tab badge — no separate event is needed here.
/// </summary>
public interface ITerminalRunControl
{
    /// <summary>True while the process has started and not yet exited.</summary>
    bool IsRunning { get; }

    /// <summary>The exit code once the process has exited, or null while it is still running.</summary>
    int? LastExitCode { get; }

    /// <summary>
    /// Asks the process to stop. Sends an interrupt first so a well-behaved script can clean up;
    /// if it does not exit in time the process tree is terminated. Safe to call when already
    /// stopped — it then does nothing.
    /// </summary>
    ValueTask StopAsync(CancellationToken cancellationToken = default);
}
