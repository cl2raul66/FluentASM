using System.Text;

namespace FluentASM_IDE.Editing;

/// <summary>
/// Resuelve marcadores de snippet LSP (<c>$0</c>, <c>$1</c>,
/// <c>${n:predeterminado}</c>) en texto insertable, caret y selección inicial.
/// </summary>
internal static class SnippetTemplate
{
    public static (string Text, int CaretOffset, int SelectionLength) Resolve(
        string template,
        int? caretOffsetHint,
        string? indentation = null)
    {
        ArgumentNullException.ThrowIfNull(template);

        string indented = ApplyIndentation(template, indentation);
        if (!indented.Contains('$', StringComparison.Ordinal))
        {
            return (indented, Clamp(caretOffsetHint ?? indented.Length, indented.Length), 0);
        }

        var output = new StringBuilder(indented.Length);
        var placeholders = new List<(int Index, int Start, int Length)>();

        for (int index = 0; index < indented.Length; index++)
        {
            char current = indented[index];
            if (current != '$')
            {
                output.Append(current);
                continue;
            }

            if (index + 1 < indented.Length && indented[index + 1] == '{')
            {
                int close = indented.IndexOf('}', index + 2);
                if (close > index + 2)
                {
                    string body = indented[(index + 2)..close];
                    int colon = body.IndexOf(':');
                    if (int.TryParse(colon < 0 ? body : body[..colon], out int number)
                        && number is >= 0 and <= 9)
                    {
                        string defaultValue = colon < 0 ? string.Empty : body[(colon + 1)..];
                        placeholders.Add((number, output.Length, defaultValue.Length));
                        output.Append(defaultValue);
                        index = close;
                        continue;
                    }
                }
            }

            if (index + 1 < indented.Length && char.IsAsciiDigit(indented[index + 1]))
            {
                int number = indented[index + 1] - '0';
                placeholders.Add((number, output.Length, 0));
                index++;
                continue;
            }

            output.Append(current);
        }

        if (placeholders.Count == 0)
        {
            return (output.ToString(), Clamp(caretOffsetHint ?? output.Length, output.Length), 0);
        }

        (int caret, int selection) = ChooseCaret(placeholders);
        return (output.ToString(), caret, selection);
    }

    private static (int Caret, int SelectionLength) ChooseCaret(
        IReadOnlyList<(int Index, int Start, int Length)> placeholders)
    {
        foreach (int preferred in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 0 })
        {
            foreach ((int index, int start, int length) in placeholders)
            {
                if (index == preferred)
                {
                    return (start, length);
                }
            }
        }

        var first = placeholders[0];
        return (first.Start, first.Length);
    }

    private static string ApplyIndentation(string template, string? indentation)
    {
        if (string.IsNullOrEmpty(indentation) || !template.Contains('\n', StringComparison.Ordinal))
        {
            return template;
        }

        string[] lines = template.Split('\n');
        for (int index = 1; index < lines.Length; index++)
        {
            lines[index] = indentation + lines[index];
        }

        return string.Join('\n', lines);
    }

    private static int Clamp(int value, int length) => Math.Clamp(value, 0, length);
}
