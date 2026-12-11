using System.Collections.Concurrent;
using System.Text;

namespace WinMux.Core.IO;

/// <summary>
/// Writes a text file atomically: a unique temporary sibling is flushed to disk, then replaced
/// into place with a short retry loop for the collision Windows reports while another WinMux
/// process is doing the same replace.
///
/// Extracted from <c>SessionFile.Save</c> so user data written elsewhere - the script catalog -
/// inherits the same guarantee instead of growing a second, subtly different copy.
/// </summary>
public static class AtomicTextFile
{
    private static readonly ConcurrentDictionary<string, object> ReplaceLocks = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Write <paramref name="text"/> to <paramref name="path"/>, replacing any existing file.</summary>
    /// <exception cref="ArgumentException">The path is empty or has no parent directory.</exception>
    public static void Write(string path, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new ArgumentException("The file path has no parent directory.", nameof(path));
        Directory.CreateDirectory(directory);

        // Every writer gets its own sibling. A fixed `*.tmp` lets two writers share the same stream
        // and then race to rename it, which can corrupt or lose both attempts.
        var temp = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(
                       temp,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 16 * 1024,
                       FileOptions.WriteThrough))
            {
                using var writer = new StreamWriter(
                    stream,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                    bufferSize: 16 * 1024,
                    leaveOpen: true);
                writer.Write(text);
                writer.Flush();

                // The rename protects the old file from a torn write; flushing the temporary file
                // first protects the newly renamed file from buffered data loss.
                stream.Flush(flushToDisk: true);
            }

            lock (ReplaceLocks.GetOrAdd(fullPath, static _ => new object()))
            {
                ReplaceWithRetry(temp, fullPath);
            }
        }
        finally
        {
            // File.Delete is a no-op after the successful move. On failure, make the best possible
            // effort to avoid accumulating temporary files without masking the original error.
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void ReplaceWithRetry(string temp, string destination)
    {
        const int attempts = 6;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temp, destination, overwrite: true);
                return;
            }
            catch (Exception ex) when (
                attempt < attempts - 1 && ex is IOException or UnauthorizedAccessException)
            {
                // A different WinMux process can be in its own atomic replace. Windows reports
                // that short collision as sharing/access denied; retain the complete temp file
                // and retry the rename rather than failing or rewriting it.
                Thread.Sleep(1 << attempt);
            }
        }
    }
}
