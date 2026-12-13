using System.Reflection;

namespace WinMux.Shell;

/// <summary>读取构建时写入的产品显示名称。</summary>
internal static class ProductIdentity
{
    /// <summary>会话中保存的默认标题，品牌名称改变后仍可识别。</summary>
    public const string DefaultWindowTitle = "WinMux";

    /// <summary>主窗口和关于窗口使用的产品名称。</summary>
    public static string DisplayName { get; } =
        typeof(ProductIdentity).Assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? DefaultWindowTitle;

    /// <summary>将空白标题和旧的默认标题替换为当前产品名称。</summary>
    public static string WindowTitle(string? savedTitle) =>
        string.IsNullOrWhiteSpace(savedTitle) || savedTitle == DefaultWindowTitle ? DisplayName : savedTitle;
}
