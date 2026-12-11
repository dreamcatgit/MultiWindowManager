using System.Globalization;
using System.Text;

namespace WinMux.Core.Session;

/// <summary>
/// TOML scalar formatting shared by the session writer and the script catalog.
///
/// The session writer was the only caller until the script catalog needed the same escaping.
/// Keeping one implementation matters: a second copy would drift, and a path that is safe in
/// one file but not the other is a data-loss bug waiting for a backslash.
/// </summary>
internal static class TomlScalar
{
    /// <summary>
    /// A TOML string, preferring the literal form so Windows paths keep their backslashes.
    /// Falls back to a basic string with escapes when the literal form cannot represent the value.
    /// </summary>
    public static string Str(string? value)
    {
        value ??= string.Empty;

        var literalSafe = !value.Contains('\'') && !value.Any(c => c is '\n' or '\r' || char.IsControl(c));
        if (literalSafe) return "'" + value + "'";

        var sb = new StringBuilder("\"");
        foreach (var c in value)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (char.IsControl(c)) sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    /// <summary>A TOML array of strings.</summary>
    public static string StrArray(IEnumerable<string> values) =>
        "[" + string.Join(", ", values.Select(Str)) + "]";

    /// <summary>A bare key where TOML allows it, a quoted key otherwise.</summary>
    public static string Key(string key) =>
        key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            ? key
            : Str(key).StartsWith('\'') ? "\"" + key.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"" : Str(key);
}
