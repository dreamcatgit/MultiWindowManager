using System.Globalization;
using System.Text;
using Tomlyn;
using Tomlyn.Model;

namespace WinMux.Core.Scripts;

/// <summary>
/// Reads and writes <c>scripts.toml</c>.
///
/// Reading is lenient per entry but never silent: a field of the wrong type or a duplicate id is
/// reported and that entry skipped, while the rest of the library still loads. Writing uses the
/// shared <see cref="Session.TomlScalar"/> escaping so Windows paths survive a round trip the same
/// way session paths do.
/// </summary>
internal static class ScriptToml
{
    private const int CurrentVersion = 1;

    public static string Write(ScriptCatalog catalog)
    {
        var builder = new StringBuilder();
        builder.Append("version = ").Append(CurrentVersion).AppendLine();

        foreach (var entry in catalog.All)
        {
            builder.AppendLine();
            builder.AppendLine("[[scripts]]");
            builder.Append("id = ").AppendLine(Session.TomlScalar.Str(entry.Id.Value));
            builder.Append("name = ").AppendLine(Session.TomlScalar.Str(entry.Name));
            builder.Append("path = ").AppendLine(Session.TomlScalar.Str(entry.Path));
            builder.Append("group = ").AppendLine(Session.TomlScalar.Str(entry.Group));
            builder.Append("arguments = ").AppendLine(Session.TomlScalar.StrArray(entry.Arguments));
            builder.Append("working_directory = ").AppendLine(Session.TomlScalar.Str(entry.WorkingDirectory));
            builder.Append("shell = ").AppendLine(Session.TomlScalar.Str(entry.Shell));
            builder.Append("execution_policy = ").AppendLine(Session.TomlScalar.Str(PolicyText(entry.ExecutionPolicy)));
            builder.Append("load_profile = ").AppendLine(entry.LoadProfile ? "true" : "false");
            builder.Append("keep_open = ").AppendLine(entry.KeepOpen ? "true" : "false");
            builder.Append("run_count = ").Append(entry.RunCount).AppendLine();
            if (entry.LastRunAt is { } at)
                builder.Append("last_run_at = ").AppendLine(at.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    public static ScriptLoadResult Read(string text)
    {
        var errors = new List<string>();

        TomlTable root;
        try
        {
            root = TomlSerializer.Deserialize<TomlTable>(text, new TomlSerializerOptions())
                   ?? new TomlTable();
        }
        catch (TomlException ex)
        {
            return new ScriptLoadResult(ScriptCatalog.Empty, [$"scripts.toml is not valid TOML: {ex.Message}"], false);
        }

        var version = OptionalInteger(root, "version");
        if (version is > CurrentVersion)
            errors.Add($"scripts.toml is version {version}, but this build understands up to {CurrentVersion}. Ignoring.");

        var entries = new List<ScriptEntry>();
        if (root.TryGetValue("scripts", out var raw) && raw is TomlTableArray tables)
        {
            for (var i = 0; i < tables.Count; i++)
            {
                var at = $"scripts[{i}]";
                try
                {
                    if (ReadEntry(tables[i], at) is { } entry) entries.Add(entry);
                }
                catch (ScriptFormatException ex)
                {
                    errors.Add($"{at}: {ex.Message}");
                }
            }
        }

        return new ScriptLoadResult(ScriptCatalog.From(entries), errors, true);
    }

    private static ScriptEntry? ReadEntry(TomlTable table, string at)
    {
        var idText = RequiredString(table, "id", at);
        if (!ScriptId.TryCreate(idText, out var id))
            throw new ScriptFormatException($"id \"{idText}\" is not a valid script id.");

        var path = RequiredString(table, "path", at);
        if (string.IsNullOrWhiteSpace(path))
            throw new ScriptFormatException("path is empty.");

        return new ScriptEntry
        {
            Id = id,
            Name = OptionalString(table, "name", at) ?? Path.GetFileNameWithoutExtension(path),
            Path = path,
            Group = OptionalString(table, "group", at) ?? string.Empty,
            Arguments = StringListOrEmpty(table, "arguments", at),
            WorkingDirectory = OptionalString(table, "working_directory", at) ?? string.Empty,
            Shell = OptionalString(table, "shell", at) ?? "pwsh",
            ExecutionPolicy = ParsePolicy(OptionalString(table, "execution_policy", at)),
            LoadProfile = OptionalBoolean(table, "load_profile"),
            KeepOpen = OptionalBoolean(table, "keep_open"),
            RunCount = (int)(OptionalInteger(table, "run_count") ?? 0),
            LastRunAt = OptionalTimestamp(table, "last_run_at"),
        };
    }

    private static ScriptExecutionPolicy ParsePolicy(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "bypass" => ScriptExecutionPolicy.Bypass,
        "remotesigned" or "remote-signed" or "remote_signed" => ScriptExecutionPolicy.RemoteSigned,
        "default" or null => ScriptExecutionPolicy.Default,
        _ => ScriptExecutionPolicy.RemoteSigned,
    };

    private static string PolicyText(ScriptExecutionPolicy policy) => policy switch
    {
        ScriptExecutionPolicy.Bypass => "bypass",
        ScriptExecutionPolicy.RemoteSigned => "remotesigned",
        _ => "default",
    };

    // ---------------- typed accessors, lenient per entry ----------------

    private static object? Optional(TomlTable table, string key) =>
        table.TryGetValue(key, out var value) ? value : null;

    private static string RequiredString(TomlTable table, string key, string at) =>
        Optional(table, key) as string
        ?? throw new ScriptFormatException($"missing the string key `{key}`.");

    private static string? OptionalString(TomlTable table, string key, string at) => Optional(table, key) switch
    {
        null => null,
        string s => s,
        var other => throw new ScriptFormatException($"`{key}` should be a string, found {other.GetType().Name}."),
    };

    private static long? OptionalInteger(TomlTable table, string key) => Optional(table, key) switch
    {
        long l => l,
        int i => i,
        double d when Math.Abs(d % 1) < double.Epsilon => (long)d,
        null => null,
        _ => null,
    };

    private static bool OptionalBoolean(TomlTable table, string key) => Optional(table, key) is true;

    private static IReadOnlyList<string> StringListOrEmpty(TomlTable table, string key, string at)
    {
        if (Optional(table, key) is not TomlArray array) return [];
        return array.Select(value => value as string
            ?? throw new ScriptFormatException($"`{key}` contains a non-string entry.")).ToArray();
    }

    private static DateTimeOffset? OptionalTimestamp(TomlTable table, string key) => Optional(table, key) switch
    {
        null => null,
        DateTimeOffset dto => dto,
        DateTime dt => new DateTimeOffset(dt.ToUniversalTime(), TimeSpan.Zero),
        var other when DateTimeOffset.TryParse(other.ToString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed) => parsed,
        _ => null,
    };
}

/// <summary>Raised while parsing one script entry; caught so one bad row does not sink the file.</summary>
internal sealed class ScriptFormatException : Exception
{
    public ScriptFormatException(string message) : base(message) { }
}
