using FluentASM.Lsp.Protocol;
using FluentASM_IDE.Common.Services;

namespace FluentASM_IDE.Editing;

/// <summary>Resultado de alternar el comentario de línea sobre un rango.</summary>
/// <param name="Text">Texto normalizado sobre el que se calcularon las ediciones.</param>
/// <param name="Edits">Ediciones mínimas y ordenadas, sin solapamientos.</param>
/// <param name="Scope">Etiqueta legible del sentido aplicado.</param>
/// <param name="CaretStart">Inicio coherente del caret/selección tras aplicarlas.</param>
/// <param name="CaretEnd">Fin coherente del caret/selección tras aplicarlas.</param>
internal sealed record CommentToggleResult(
    string Text,
    IReadOnlyList<TextEdit> Edits,
    string Scope,
    int CaretStart,
    int CaretEnd);

/// <summary>
/// Alterna el comentario canónico <c>//</c> de la línea del caret o de todas
/// las líneas completas cubiertas por una selección. Las líneas vacías o con
/// solo espacios no se modifican y no alteran la decisión de comentar/descomentar.
/// </summary>
internal static class LineCommentToggle
{
    private const string CommentPrefix = "// ";

    public static CommentToggleResult Toggle(string text, int selectionStart, int selectionLength)
    {
        ArgumentNullException.ThrowIfNull(text);

        int start = Math.Clamp(selectionStart, 0, text.Length);
        int end = Math.Clamp(start + Math.Max(0, selectionLength), start, text.Length);
        int[] lineStarts = GetLineStarts(text);
        int firstLine = LineOf(lineStarts, text, start);
        int lastLine = LineOf(lineStarts, text, end);

        // Una selección que termina justo al inicio de la siguiente línea
        // cubre únicamente hasta el final de la línea anterior.
        if (end > start && lastLine > firstLine && end == lineStarts[lastLine])
        {
            lastLine--;
        }

        var candidates = new List<(int ContentStart, int LineEnd, bool Commented)>();
        int nonBlankLines = 0;
        int commentedLines = 0;

        for (int line = firstLine; line <= lastLine; line++)
        {
            int lineStart = lineStarts[line];
            int lineEnd = line + 1 < lineStarts.Length ? lineStarts[line + 1] - 1 : text.Length;
            int contentStart = lineStart;
            while (contentStart < lineEnd && (text[contentStart] == ' ' || text[contentStart] == '\t'))
            {
                contentStart++;
            }

            if (contentStart >= lineEnd)
            {
                continue;
            }

            bool commented = IsCommented(text, contentStart, lineEnd);
            nonBlankLines++;
            if (commented)
            {
                commentedLines++;
            }

            candidates.Add((contentStart, lineEnd, commented));
        }

        if (nonBlankLines == 0)
        {
            return new CommentToggleResult(text, [], string.Empty, start, end);
        }

        bool uncomment = commentedLines == nonBlankLines;
        var applied = new List<(int Start, int End, string Text)>(candidates.Count);
        var edits = new List<TextEdit>(candidates.Count);
        foreach ((int contentStart, int lineEnd, _) in candidates)
        {
            int editStart = contentStart;
            int editEnd = uncomment ? GetUncommentEnd(text, contentStart, lineEnd) : contentStart;
            string replacement = uncomment ? string.Empty : CommentPrefix;
            applied.Add((editStart, editEnd, replacement));
            edits.Add(new TextEdit(
                new LspRange(ToPosition(text, editStart), ToPosition(text, editEnd)),
                replacement));
        }

        int caretStart = MapOffset(start, applied);
        int caretEnd = Math.Max(caretStart, MapOffset(end, applied));
        return new CommentToggleResult(
            text,
            edits,
            uncomment ? "descomentar" : "comentar",
            caretStart,
            caretEnd);
    }

    private static int GetUncommentEnd(string text, int contentStart, int lineEnd)
    {
        int afterSlashes = contentStart + 2;
        return afterSlashes < lineEnd && text[afterSlashes] == ' '
            ? afterSlashes + 1
            : afterSlashes;
    }

    private static bool IsCommented(string text, int contentStart, int lineEnd) =>
        lineEnd - contentStart >= CommentPrefix.Length
        && text[contentStart] == '/'
        && text[contentStart + 1] == '/';

    private static int[] GetLineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '\n')
            {
                starts.Add(index + 1);
            }
        }

        return [.. starts];
    }

    private static int LineOf(int[] lineStarts, string text, int offset)
    {
        int line = Array.BinarySearch(lineStarts, offset);
        if (line < 0)
        {
            line = ~line - 1;
        }

        // El caret al final de un archivo terminado en salto de línea pertenece
        // a la última línea real, no a una línea vacía posterior inexistente.
        if (line == lineStarts.Length - 1
            && offset == text.Length
            && text.Length > 0
            && text[^1] == '\n'
            && line > 0)
        {
            line--;
        }

        return Math.Clamp(line, 0, lineStarts.Length - 1);
    }

    private static Position ToPosition(string text, int offset)
    {
        (int line, int character) = DocumentText.ToLineCharacter(text, offset);
        return new Position(line, character);
    }

    private static int MapOffset(int offset, IReadOnlyList<(int Start, int End, string Text)> edits)
    {
        int mapped = offset;
        foreach ((int start, int end, string replacement) in edits)
        {
            int delta = replacement.Length - (end - start);
            if (mapped >= end)
            {
                mapped += delta;
            }
            else if (mapped > start || (end == start && mapped == start))
            {
                mapped = start + replacement.Length;
            }
        }

        return Math.Max(0, mapped);
    }
}
