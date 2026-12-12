using System.Collections.Concurrent;
using System.Text;
using WinMux.Core.IO;

namespace WinMux.Core.Scripts;

/// <summary>
/// Loads and saves the script catalog at a known path.
///
/// <para>
/// Two writers can race: the desktop shell holds the catalog in memory and a CLI command edits the
/// same file from another process. All access therefore takes a process-internal semaphore plus a
/// cross-process exclusive lock on a sibling <c>.lock</c> file, with a short backoff. The lock is
/// held across a read-modify-write so two simultaneous imports cannot drop each other's entries.
/// </para>
/// <para>
/// The lock is acquired asynchronously; nothing here blocks the UI thread. A missing file loads as
/// an empty catalog, so first run does not need the file to pre-exist.
/// </para>
/// </summary>
public static class ScriptsFile
{
    /// <summary>The file name inside the WinMux data directory.</summary>
    public const string FileName = "scripts.toml";

    /// <summary>The default catalog location, shared by the shell and the CLI.</summary>
    public static string DefaultPath => Path.Combine(WinMuxDataDirectory.RoamingPath, FileName);

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Semaphores = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Loads the catalog. A missing file returns an empty, error-free result.</summary>
    public static async Task<ScriptLoadResult> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        using var _ = await EnterAsync(path, cancellationToken).ConfigureAwait(false);
        return await LoadCoreAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Saves a catalog atomically, creating the directory if needed.</summary>
    public static async Task SaveAsync(string path, ScriptCatalog catalog, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        using var _ = await EnterAsync(path, cancellationToken).ConfigureAwait(false);
        SaveCore(path, catalog);
    }

    /// <summary>
    /// Reads the catalog, applies <paramref name="mutate"/>, and writes the result under one lock,
    /// so a concurrent CLI edit cannot be lost. Returns the post-mutation catalog with any load
    /// errors preserved.
    /// </summary>
    public static async Task<ScriptLoadResult> MutateAsync(
        string path,
        Func<ScriptCatalog, ScriptCatalog> mutate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        using var _ = await EnterAsync(path, cancellationToken).ConfigureAwait(false);

        var loaded = await LoadCoreAsync(path, cancellationToken).ConfigureAwait(false);
        var next = mutate(loaded.Catalog);
        SaveCore(path, next);
        return new ScriptLoadResult(next, loaded.Errors, loaded.Loaded);
    }

    private static async Task<ScriptLoadResult> LoadCoreAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return ScriptLoadResult.Empty;

        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        return ScriptToml.Read(text);
    }

    private static void SaveCore(string path, ScriptCatalog catalog)
    {
        AtomicTextFile.Write(Path.GetFullPath(path), ScriptToml.Write(catalog));
    }

    /// <summary>取得进程内信号量和跨进程文件锁，首次运行时先准备目录。</summary>
    private static async Task<IDisposable> EnterAsync(string path, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(path);
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var semaphore = Semaphores.GetOrAdd(fullPath, static _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

        var lockPath = fullPath + ".lock";
        const int maxAttempts = 24;
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    var handle = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    return new LockHandle(semaphore, handle, lockPath);
                }
                catch (IOException) when (attempt < maxAttempts)
                {
                    await BackoffAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
                catch (UnauthorizedAccessException) when (attempt < maxAttempts)
                {
                    await BackoffAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            // 打开锁文件失败或等待被取消时，让下一次访问可以继续。
            semaphore.Release();
            throw;
        }
    }

    private static Task BackoffAsync(int attempt, CancellationToken cancellationToken)
    {
        var delay = Math.Min(1 << Math.Min(attempt, 8), 1000);
        return Task.Delay(delay, cancellationToken);
    }

    private sealed class LockHandle : IDisposable
    {
        private readonly SemaphoreSlim _semaphore;
        private readonly FileStream _handle;
        private readonly string _lockPath;
        private int _disposed;

        public LockHandle(SemaphoreSlim semaphore, FileStream handle, string lockPath)
        {
            _semaphore = semaphore;
            _handle = handle;
            _lockPath = lockPath;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { _handle.Dispose(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            try { File.Delete(_lockPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            _semaphore.Release();
        }
    }
}
