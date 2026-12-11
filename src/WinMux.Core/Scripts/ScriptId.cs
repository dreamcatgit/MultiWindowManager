namespace WinMux.Core.Scripts;

/// <summary>
/// Stable identifier for a script catalog entry.
///
/// ASCII-only and hyphen-separated, because the same value travels in a CLI action name
/// (<c>run-script:&lt;id&gt;</c>) where a space, colon, or non-ASCII character would be rejected or
/// ambiguous. Names are user-facing; ids are not.
/// </summary>
public readonly record struct ScriptId
{
    /// <summary>Longest id accepted; keeps the CLI action name well below the pipe limit.</summary>
    public const int MaximumLength = 64;

    private readonly string? _value;

    /// <summary>The normalized id.</summary>
    /// <exception cref="InvalidOperationException">The value is an uninitialized default.</exception>
    public string Value => _value
        ?? throw new InvalidOperationException("The default ScriptId value is not valid.");

    /// <summary>Whether this value was constructed from a valid id.</summary>
    public bool IsValid => _value is not null;

    private ScriptId(string value) => _value = value;

    /// <summary>Creates an id, throwing when the value is not ASCII-safe.</summary>
    /// <exception cref="ArgumentException">The value is empty, too long, or not stable ASCII.</exception>
    public static ScriptId Create(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var normalized = value.ToLowerInvariant();
        if (!IsStable(normalized))
            throw new ArgumentException(
                $"Script id \"{value}\" must be 1-{MaximumLength} ASCII letters or digits, " +
                "optionally separated by single '-' characters.",
                nameof(value));

        return new ScriptId(normalized);
    }

    /// <summary>Attempts to create an id without throwing.</summary>
    public static bool TryCreate(string? value, out ScriptId id)
    {
        if (value is not null)
        {
            var normalized = value.ToLowerInvariant();
            if (IsStable(normalized))
            {
                id = new ScriptId(normalized);
                return true;
            }
        }

        id = default;
        return false;
    }

    /// <summary>
    /// Turns a display name into a candidate id. Non-ASCII letters are dropped rather than kept,
    /// so a Chinese display name does not produce an id the CLI cannot carry. The caller resolves
    /// collisions against the catalog.
    /// </summary>
    public static string Make(string? name)
    {
        var source = name ?? string.Empty;
        var builder = new System.Text.StringBuilder(source.Length);
        foreach (var c in source.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c)) builder.Append(c);
            else if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
        }

        var id = builder.ToString().Trim('-');
        if (id.Length > MaximumLength) id = id[..MaximumLength].TrimEnd('-');
        return id.Length == 0 ? "script" : id;
    }

    /// <inheritdoc />
    public override string ToString() => _value ?? string.Empty;

    private static bool IsStable(string value)
    {
        if (value.Length is 0 or > MaximumLength) return false;

        var previousWasSeparator = false;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsAsciiLetterOrDigit(c))
            {
                previousWasSeparator = false;
                continue;
            }

            if (c != '-' || i == 0 || i == value.Length - 1 || previousWasSeparator) return false;
            previousWasSeparator = true;
        }

        return true;
    }
}
