using System.Collections.ObjectModel;
using System.Text;

namespace HomeCommandAgent.Shared;

public sealed record ParsedCommand(
    string Name,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string?> Options);

public static class CommandParser
{
    public static ParsedCommand Parse(string rawCommand)
    {
        var tokens = Tokenize(rawCommand);
        if (tokens.Count == 0)
        {
            throw new ArgumentException("Command cannot be empty.", nameof(rawCommand));
        }

        var arguments = new List<string>();
        var options = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        for (var i = 1; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.StartsWith("--", StringComparison.Ordinal) && token.Length > 2)
            {
                var keyValue = token[2..].Split('=', 2);
                var key = keyValue[0];
                if (string.IsNullOrWhiteSpace(key))
                {
                    throw new ArgumentException($"Invalid option '{token}'.", nameof(rawCommand));
                }

                if (keyValue.Length == 2)
                {
                    options[key] = keyValue[1];
                }
                else if (i + 1 < tokens.Count && !tokens[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    options[key] = tokens[++i];
                }
                else
                {
                    options[key] = null;
                }
            }
            else
            {
                arguments.Add(token);
            }
        }

        return new ParsedCommand(
            tokens[0].ToLowerInvariant(),
            new ReadOnlyCollection<string>(arguments),
            new ReadOnlyDictionary<string, string?>(options));
    }

    public static IReadOnlyList<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        var quote = '\0';

        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (inQuotes)
            {
                if (ch == '\\' && i + 1 < input.Length && (input[i + 1] == quote || input[i + 1] == '\\'))
                {
                    current.Append(input[++i]);
                    continue;
                }

                if (ch == quote)
                {
                    inQuotes = false;
                }
                else
                {
                    current.Append(ch);
                }

                continue;
            }

            if (ch is '"' or '\'')
            {
                inQuotes = true;
                quote = ch;
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                Flush();
                continue;
            }

            current.Append(ch);
        }

        if (inQuotes)
        {
            throw new ArgumentException("Command contains an unterminated quote.", nameof(input));
        }

        Flush();
        return tokens;

        void Flush()
        {
            if (current.Length == 0)
            {
                return;
            }

            tokens.Add(current.ToString());
            current.Clear();
        }
    }
}
