using WinMux.Shell.Actions;
using WinMux.Shell.Keymap;
using WinMux.Shell.Localization;

namespace WinMux.Shell;

/// <summary>One row in the command palette.</summary>
/// <param name="Action">The named action to dispatch. The only part the rest of the shell knows.</param>
/// <param name="Label">What the row reads as.</param>
/// <param name="Shortcut">The key that also does it, or empty when nothing is bound.</param>
public sealed record PaletteCommand(string Action, string Label, string Shortcut);

/// <summary>
/// What the command palette shows, as data.
///
/// Separated from the window because it is the whole of the behaviour and none of the drawing, and
/// because the palette was listing raw action identifiers — <c>split-columns</c>, <c>new-tab-vertical</c>
/// — which is the internal name of a thing, not the name of a thing. A palette is the surface where
/// a user who does not know the keymap finds out what the application can do (CLAUDE.md section 6),
/// so it has to read as English and it has to teach the shortcut.
/// </summary>
public static class CommandPaletteModel
{
    /// <summary>Words the humaniser must not sentence-case, because they are not words.</summary>
    private static readonly IReadOnlyDictionary<string, string> Acronyms =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["cwd"] = "CWD",
            ["cli"] = "CLI",
        };

    /// <summary>
    /// What each action is called in Simplified Chinese, keyed by its stable action name.
    ///
    /// The English label is derived from the identifier, which cannot work in Chinese: the
    /// identifier is the internal name of a thing, not the name of a thing. An action with no
    /// entry here falls back to the English label rather than disappearing.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> ChineseLabels =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ShellActionNames.SplitColumns] = "拆分为列",
            [ShellActionNames.SplitRows] = "拆分为行",
            [ShellActionNames.FocusLeft] = "焦点左移",
            [ShellActionNames.FocusRight] = "焦点右移",
            [ShellActionNames.FocusUp] = "焦点上移",
            [ShellActionNames.FocusDown] = "焦点下移",
            [ShellActionNames.ClosePane] = "关闭窗格",
            [ShellActionNames.TogglePin] = "固定或取消固定窗格",
            [ShellActionNames.NewTab] = "新建标签",
            [ShellActionNames.NewTabGroup] = "新建标签组",
            [ShellActionNames.NewEmptyPane] = "新建空窗格",
            [ShellActionNames.RenamePane] = "重命名窗格",
            [ShellActionNames.NewTabVertical] = "新建纵向标签栏的标签组",
            [ShellActionNames.NextTab] = "下一个标签",
            [ShellActionNames.PreviousTab] = "上一个标签",
            [ShellActionNames.ShowSettings] = "打开设置",
            [ShellActionNames.ShowConnections] = "已保存的连接",
            [ShellActionNames.OpenSession] = "打开会话",
            [ShellActionNames.SaveSession] = "保存会话",
            [ShellActionNames.SaveSessionAs] = "会话另存为",
            [ShellActionNames.ResizeLeft] = "向左调整窗格",
            [ShellActionNames.ResizeRight] = "向右调整窗格",
            [ShellActionNames.ResizeUp] = "向上调整窗格",
            [ShellActionNames.ResizeDown] = "向下调整窗格",
            [ShellActionNames.ShowPalette] = "打开命令面板",
            [ShellActionNames.FindInPane] = "在窗格中查找",
            [ShellActionNames.MoveTabEarlier] = "标签前移",
            [ShellActionNames.MoveTabLater] = "标签后移",
            [ShellActionNames.ShowOpenWindows] = "显示已打开的窗口",
            [ShellActionNames.ShowAbout] = "关于 WinMux",
            [ShellActionNames.CheckForUpdates] = "检查更新",
            [ShellActionNames.InstallUpdate] = "安装更新",
            [ShellActionNames.OpenDocumentation] = "打开文档",
            [ShellActionNames.SendPrefix] = "发送前缀键",
            [ShellActionNames.NewTerminalCmd] = "新建命令提示符",
            [ShellActionNames.NewTerminalWindowsPowerShell] = "新建 Windows PowerShell",
            [ShellActionNames.NewTerminalPowerShell] = "新建 PowerShell",
            [ShellActionNames.NewTerminalWsl] = "新建 WSL 终端",
            [ShellActionNames.NewFileBrowser] = "新建文件浏览器",
            [ShellActionNames.OpenTerminalHere] = "在此处打开终端",
            [ShellActionNames.RunScriptFile] = "运行脚本文件",
            [ShellActionNames.ShowScripts] = "打开脚本库",
            [ShellActionNames.ReloadScripts] = "重新加载脚本",
            [ShellActionNames.StopScript] = "停止脚本",
            [ShellActionNames.RestartScript] = "重启脚本",
            [ShellActionNames.ConfigureCwdReporting] = "设置工作目录上报",
            [ShellActionNames.ToggleForeignHostStrategy] = "切换外部程序宿主策略",
            [ShellActionNames.MoveTabsTop] = "标签栏移到顶部",
            [ShellActionNames.MoveTabsBottom] = "标签栏移到底部",
            [ShellActionNames.MoveTabsLeft] = "标签栏移到左侧",
            [ShellActionNames.MoveTabsRight] = "标签栏移到右侧",
        };

    /// <summary>Every action, labelled, with the key that also invokes it.</summary>
    public static IReadOnlyList<PaletteCommand> Build(
        IEnumerable<string> actions,
        KeyBindingTable? bindings = null)
    {
        ArgumentNullException.ThrowIfNull(actions);

        return actions
            .Where(action => !string.IsNullOrWhiteSpace(action))
            .Select(action => new PaletteCommand(action, Label(action), ShortcutFor(action, bindings)))
            .OrderBy(command => command.Label, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>The label a row reads as, in the language the interface is drawn in.</summary>
    public static string Label(string action)
    {
        ArgumentNullException.ThrowIfNull(action);

        return Loc.IsChinese && ChineseLabels.TryGetValue(action, out var chinese)
            ? chinese
            : Humanize(action);
    }

    /// <summary>
    /// The rows matching <paramref name="query"/>, best first.
    ///
    /// Matching is on the label *and* the action name, so someone who knows the action still finds
    /// it by typing the identifier, and a rank puts a prefix match above a match buried in the
    /// middle of a longer name — otherwise typing "split" offers "toggle-split-direction" first.
    /// </summary>
    public static IReadOnlyList<PaletteCommand> Filter(
        IReadOnlyList<PaletteCommand> commands,
        string? query)
    {
        ArgumentNullException.ThrowIfNull(commands);

        var trimmed = query?.Trim() ?? "";
        if (trimmed.Length == 0) return commands;

        return commands
            .Select(command => (Command: command, Rank: Rank(command, trimmed)))
            .Where(scored => scored.Rank < int.MaxValue)
            .OrderBy(scored => scored.Rank)
            .ThenBy(scored => scored.Command.Label, StringComparer.OrdinalIgnoreCase)
            .Select(scored => scored.Command)
            .ToArray();
    }

    private static int Rank(PaletteCommand command, string query)
    {
        var label = command.Label.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        // The English label stays searchable in Chinese, so a query typed from muscle memory or
        // from the documentation still finds the row.
        var english = Humanize(command.Action).IndexOf(query, StringComparison.OrdinalIgnoreCase);
        var action = command.Action.IndexOf(query, StringComparison.OrdinalIgnoreCase);

        if (label == 0 || english == 0 || action == 0) return 0;
        if (label > 0) return 1;
        if (english > 0) return 1;
        if (action > 0) return 2;
        return int.MaxValue;
    }

    /// <summary>"split-columns" becomes "Split columns".</summary>
    public static string Humanize(string action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var words = action.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return action;

        var rendered = words.Select(word =>
            Acronyms.TryGetValue(word, out var acronym) ? acronym : word.ToLowerInvariant());

        var joined = string.Join(' ', rendered);
        return char.IsLower(joined[0]) ? char.ToUpperInvariant(joined[0]) + joined[1..] : joined;
    }

    private static string ShortcutFor(string action, KeyBindingTable? bindings)
    {
        if (bindings is null) return "";

        var binding = bindings.Bindings.FirstOrDefault(b =>
            string.Equals(b.ActionName, action, StringComparison.OrdinalIgnoreCase));
        if (binding is null) return "";

        // A prefixed binding is two gestures in sequence, and showing only the second would be
        // actively wrong: "%" alone does not split a pane, "Ctrl+B then %" does.
        return binding.Scope == KeyBindingScope.Prefixed && bindings.Prefix is { } prefix
            ? $"{prefix.Display()} then {binding.Gesture.Display()}"
            : binding.Gesture.Display();
    }
}
