using WinMux.Core.Model;
using WinMux.Shell.Localization;

namespace WinMux.Shell;

/// <summary>How loudly a status message should read.</summary>
public enum StatusMessageKind
{
    Info,
    Error,
}

/// <summary>The three segments of the status bar, already worded.</summary>
/// <param name="Location">The focused pane and where it is, which is the product's headline claim.</param>
/// <param name="Session">Which session file is in use, and whether it is saved.</param>
/// <param name="Prefix">The prefix key, or the keys available while it is armed.</param>
public readonly record struct StatusBarText(string Location, string Session, string Prefix);

/// <summary>
/// What the status bar says.
///
/// It used to be one line of debug output — "4 panes   focus: ABC   Ctrl+B then a key" — with
/// messages appended after a pipe in the same grey. Two problems. "4 panes" is a fact nobody wants;
/// "focus: ABC" existed only because nothing on screen showed which pane had focus, which the
/// accent ring now does. And the two facts that would show this product works at all — the captured
/// working directory with the strategy that captured it (CLAUDE.md section 4, the single most
/// important field), and whether the session is actually saved — were nowhere in the interface.
/// </summary>
public static class StatusBarModel
{
    /// <summary>显示已捕获的工作目录及其来源。</summary>
    public static string Describe(WorkingDirectory cwd)
    {
        ArgumentNullException.ThrowIfNull(cwd);
        if (!cwd.IsKnown) return Loc.T("directory not captured", "未获取工作目录");

        var how = cwd.Source switch
        {
            CwdSource.ShellReported => Loc.T("shell-reported", "由 Shell 报告"),
            CwdSource.ProcessDeepest => Loc.T("from the running program", "来自运行中的程序"),
            CwdSource.ProcessRoot => Loc.T("from the process", "来自进程"),
            CwdSource.LaunchDirectory => Loc.T("where it was launched", "启动目录"),
            _ => Loc.T("unknown", "来源未知"),
        };

        return $"{cwd.Path} · {how}";
    }

    /// <summary>显示当前窗格及其工作目录状态。</summary>
    public static string Location(string? paneTitle, WorkingDirectory? cwd) =>
        string.IsNullOrWhiteSpace(paneTitle)
            ? Loc.T("no pane", "无活动窗格")
            : $"{paneTitle}  ·  {Describe(cwd ?? WorkingDirectory.None)}";

    /// <summary>显示会话文件名及其保存状态。</summary>
    public static string Session(string? sessionPath, DateTimeOffset? savedAt, bool saving, DateTimeOffset now)
    {
        var name = string.IsNullOrWhiteSpace(sessionPath)
            ? Loc.T("unsaved session", "未保存的会话")
            : System.IO.Path.GetFileName(sessionPath);

        if (saving) return Loc.T($"{name} · saving…", $"{name} · 正在保存…");
        if (savedAt is not { } at) return Loc.T($"{name} · not saved yet", $"{name} · 尚未保存");

        var age = now - at;
        var when = age < TimeSpan.FromSeconds(10)
            ? Loc.T("just now", "刚刚")
            : age < TimeSpan.FromMinutes(1)
                ? Loc.T($"{(int)age.TotalSeconds}s ago", $"{(int)age.TotalSeconds} 秒前")
                : age < TimeSpan.FromHours(1)
                    ? Loc.T($"{(int)age.TotalMinutes}m ago", $"{(int)age.TotalMinutes} 分钟前")
                    : at.ToLocalTime().ToString("HH:mm");

        return Loc.T($"{name} · saved {when}", $"{name} · {when}已保存");
    }

    /// <summary>显示前缀快捷键或前缀模式下可用的操作。</summary>
    public static string Prefix(string prefixGesture, bool armed) =>
        armed
            ? Loc.T("%  \"  split      ←↑↓→  focus      x  close      c  tab      :  commands",
                "%  \"  拆分      ←↑↓→  切换焦点      x  关闭      c  新建标签      :  命令")
            : prefixGesture;

    /// <summary>生成状态栏的三段文字。</summary>
    public static StatusBarText Build(
        string? paneTitle,
        WorkingDirectory? cwd,
        string? sessionPath,
        DateTimeOffset? savedAt,
        bool saving,
        string prefixGesture,
        bool armed,
        DateTimeOffset now) =>
        new(
            Location(paneTitle, cwd),
            Session(sessionPath, savedAt, saving, now),
            Prefix(prefixGesture, armed));
}
