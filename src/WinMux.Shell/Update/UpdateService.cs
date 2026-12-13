using WinMux.Core.Update;
using WinMux.Shell.Localization;

namespace WinMux.Shell.Update;

/// <summary>读取根目录产品配置生成的项目链接。</summary>
internal static class Links
{
    public static string Repo { get; } = ProductIdentity.GetMetadata("RepositoryUrl");
    public static string Source { get; } = ProductIdentity.GetMetadata("SourceUrl");
    public static string Documentation { get; } = ProductIdentity.GetMetadata("DocumentationUrl");
    public static string Releases { get; } = ProductIdentity.GetMetadata("ReleasesUrl");
    public static string Issues { get; } = ProductIdentity.GetMetadata("IssuesUrl");
    public static string Licence { get; } = ProductIdentity.GetMetadata("LicenseUrl");

    /// <summary>
    /// 使用系统浏览器打开 HTTPS 链接。
    /// </summary>
    public static bool Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;

        try
        {
            using var process = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}

/// <summary>
/// Checking GitHub for a newer WinMux, and installing one when asked.
///
/// The judgement lives in <see cref="UpdateCheck"/> in Core and is unit-tested; this is the wiring
/// that gives it a network and a running application to act on.
/// </summary>
internal static class UpdateService
{
    /// <summary>读取产品配置中是否允许使用内置更新。</summary>
    public static bool Enabled { get; } = bool.TryParse(ProductIdentity.GetMetadata("UpdatesEnabled"), out var enabled) && enabled;

    /// <summary>
    /// The running version, including any prerelease suffix.
    ///
    /// <para>
    /// It used to come from the assembly version, which has four numbers and nowhere to put
    /// <c>-test.8</c>. A test build therefore believed it was <c>0.7.8</c>, and since SemVer puts
    /// every <c>0.7.8-…</c> prerelease <em>before</em> <c>0.7.8</c>, no later test build was ever
    /// newer than it: the updater on the prerelease channel never offered anything.
    /// </para>
    /// </summary>
    public static ReleaseVersion Current { get; } = RunningVersion(
        typeof(UpdateService).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion,
        typeof(UpdateService).Assembly.GetName().Version);

    /// <summary>
    /// The product version as built: the informational version, which carries the suffix (and
    /// build metadata after <c>+</c>, which ordering ignores), else the assembly version.
    /// </summary>
    internal static ReleaseVersion RunningVersion(string? informational, Version? assembly)
    {
        if (ReleaseVersion.TryParse(informational, out var full)) return full;
        return ReleaseVersion.TryParse(assembly?.ToString(3), out var numbers)
            ? numbers
            : new ReleaseVersion(0, 0, 0, "");
    }

    /// <summary>
    /// Ask GitHub what is published. Always goes to the network: whether to check <em>on start</em>
    /// is the caller's decision, and a check the user asked for by hand must never answer "up to
    /// date" merely because automatic checks are off — which is what it used to do.
    /// </summary>
    public static async Task<UpdateDecision> CheckAsync(
        UpdateChannel channel,
        CancellationToken cancellationToken = default)
    {
        using var http = GitHubReleases.CreateClient();
        var releases = await CreateReleaseFeed(http)
            .ListAsync(cancellationToken);

        return UpdateCheck.Decide(releases, Current, channel);
    }

    /// <summary>Download and verify an update, leaving it staged for the next restart.</summary>
    public static async Task<UpdateStageResult> StageAsync(
        UpdateDecision decision,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (UpdateInstaller.InstallDirectoryProblem() is { } problem)
            return new UpdateStageResult(false, null, problem);

        using var http = GitHubReleases.CreateClient();
        var installer = new UpdateInstaller(CreateReleaseFeed(http));
        return await installer.StageAsync(decision, progress, cancellationToken);
    }

    /// <summary>从产品配置的 GitHub 仓库地址创建更新源。</summary>
    private static GitHubReleases CreateReleaseFeed(HttpClient client)
    {
        var address = ProductIdentity.GetMetadata("UpdateRepositoryUrl");
        if (Uri.TryCreate(address, UriKind.Absolute, out var url) &&
            url.Scheme == Uri.UriSchemeHttps && url.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            var parts = url.AbsolutePath.Trim('/').Split('/');
            if (parts.Length == 2 && parts.All(part => part.Length > 0))
                return new GitHubReleases(client, parts[0], parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1]);
        }

        throw new InvalidOperationException(Loc.T("The configured update URL must be a GitHub repository address.",
            "配置的更新源必须是 GitHub 仓库地址。"));
    }
}
