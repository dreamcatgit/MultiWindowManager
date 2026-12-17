using WinMux.Platform;
using WinMux.Shell.Localization;

namespace WinMux.Shell.Panes;

/// <summary>
/// A close-time check, not a polling loop. Call off the UI thread with a fresh process snapshot:
/// a stale cwd cache can miss a program started just before the user clicks close.
/// </summary>
internal static class TerminalCloseProtection
{
    /// <summary>关闭检查的结论和当前语言的任务说明。</summary>
    internal sealed record Assessment(bool RequiresConfirmation, string Description);

    /// <summary>统一生成关闭确认正文，供窗口展示和语言回归验证。</summary>
    internal static string ConfirmationMessage(string details) =>
        Loc.T("Closing will end these terminal sessions and may interrupt their work.",
            "关闭后，这些终端会话将结束，正在运行的任务可能会中断。") +
        Environment.NewLine + Environment.NewLine + details;

    /// <summary>检查进程是否仍在运行，并生成当前界面语言的关闭提示。</summary>
    internal static IReadOnlyDictionary<int, Assessment> Inspect(
        IEnumerable<int> roots, IProcessInspector inspector)
    {
        var ids = roots.Distinct().ToArray();
        if (ids.Length == 0) return new Dictionary<int, Assessment>();
        try
        {
            var snapshot = inspector.SnapshotProcesses(out var error);
            return ids.ToDictionary(id => id, id => string.IsNullOrWhiteSpace(error)
                ? Assess(id, snapshot)
                : InspectionFailed(error));
        }
        catch (Exception ex)
        {
            return ids.ToDictionary(id => id,
                _ => InspectionFailed(ex.Message));
        }
    }

    /// <summary>由一次进程快照判断终端是否需要关闭确认。</summary>
    internal static Assessment Assess(int root, IReadOnlyList<ProcessSnapshotEntry> snapshot)
    {
        var process = snapshot.FirstOrDefault(entry => entry.ProcessId == root);
        // A successful fresh snapshot that no longer contains the process means it exited.
        if (process.ProcessId == 0) return new(false, Loc.T("terminal has exited", "终端已退出"));

        var children = snapshot.GroupBy(entry => entry.ParentProcessId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var visited = new HashSet<int> { root };
        var pending = new Queue<int>();
        var programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        pending.Enqueue(root);
        while (pending.TryDequeue(out var parent))
        {
            if (!children.TryGetValue(parent, out var descendants)) continue;
            foreach (var child in descendants)
            {
                if (!visited.Add(child.ProcessId)) continue;
                // Include GUI children too: a process tree does not establish whether their
                // work is independent of the shell. Only known console infrastructure is ignored.
                pending.Enqueue(child.ProcessId);
                if (!Infrastructure(child.ExecutableName)) programs.Add(child.ExecutableName);
            }
        }

        // A program launched directly in a terminal (ssh, node, claude, etc.) has no shell child.
        // WSL's Linux children cannot be seen in this snapshot; protect WSL conservatively too.
        if (!IdleShell(process.ExecutableName)) programs.Add(process.ExecutableName);
        if (process.ExecutableName.Equals("wsl.exe", StringComparison.OrdinalIgnoreCase))
            return new(true, Loc.T("wsl.exe session (Linux programs cannot be checked from Windows)",
                "wsl.exe 会话（Windows 无法检查其中运行的 Linux 程序）"));
        return programs.Count == 0
            ? new(false, Loc.T("shell has no running child programs", "Shell 中没有正在运行的子程序"))
            : new(true, Loc.T("running programs: ", "正在运行的程序：") +
                string.Join(Loc.T(", ", "、"), programs.Order(StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>检查失败时保留原始错误详情，并要求用户确认关闭。</summary>
    private static Assessment InspectionFailed(string detail) =>
        new(true, Loc.T("could not check running programs: ", "无法检查正在运行的程序：") + detail);

    private static bool IdleShell(string name) =>
        name.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase);

    private static bool Infrastructure(string name) =>
        name.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("OpenConsole.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("WindowsTerminal.exe", StringComparison.OrdinalIgnoreCase);
}
