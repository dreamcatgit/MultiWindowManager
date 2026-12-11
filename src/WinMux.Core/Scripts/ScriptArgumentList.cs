using System.Text;

namespace WinMux.Core.Scripts;

/// <summary>
/// Parses the single-line argument field shown in the script library into a list, and formats a
/// list back for editing.
///
/// The list, not this text, is what gets launched. Parsing follows the Windows command-line rules
/// that the PTY layer also uses for quoting, so a user who types <c>"C:\My Scripts\a b"</c> gets
/// one argument rather than two. Single quotes are ordinary characters, matching Windows rather
/// than PowerShell's own grammar.
/// </summary>
public static class ScriptArgumentList
{
    /// <summary>Splits a command-line argument string into individual arguments.</summary>
    public static IReadOnlyList<string> Parse(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return [];

        var arguments = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        var hasToken = false;

        for (var i = 0; i < commandLine.Length; i++)
        {
            var c = commandLine[i];

            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken)
                {
                    arguments.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
                continue;
            }

            hasToken = true;

            if (c == '\\')
            {
                var backslashes = 0;
                while (i < commandLine.Length && commandLine[i] == '\\')
                {
                    backslashes++;
                    i++;
                }

                if (i < commandLine.Length && commandLine[i] == '"')
                {
                    current.Append('\\', backslashes / 2);
                    if (backslashes % 2 == 0)
                    {
                        inQuotes = !inQuotes;
                    }
                    else
                    {
                        current.Append('"');
                    }
                }
                else
                {
                    current.Append('\\', backslashes);
                    i--; // The loop consumes the character that stopped the backslash run.
                }
                continue;
            }

            if (c == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            current.Append(c);
        }

        if (hasToken) arguments.Add(current.ToString());
        return arguments;
    }

    /// <summary>Formats arguments for the single-line editor, quoting only where required.</summary>
    public static string Format(IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return string.Join(" ", arguments.Select(Quote));
    }

    /// <summary>Quotes one argument using the Windows backslash-before-quote rule.</summary>
    public static string Quote(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);

        if (argument.Length > 0 && !argument.Any(char.IsWhiteSpace) && !argument.Contains('"'))
            return argument;

        var builder = new StringBuilder("\"");
        for (var i = 0; i < argument.Length; i++)
        {
            var backslashes = 0;
            while (i < argument.Length && argument[i] == '\\')
            {
                backslashes++;
                i++;
            }

            if (i == argument.Length)
            {
                builder.Append('\\', backslashes * 2);
                break;
            }

            if (argument[i] == '"')
            {
                builder.Append('\\', backslashes * 2 + 1).Append('"');
            }
            else
            {
                builder.Append('\\', backslashes).Append(argument[i]);
            }
        }

        return builder.Append('"').ToString();
    }
}
