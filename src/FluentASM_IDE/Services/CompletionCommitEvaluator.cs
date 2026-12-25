using FluentASM.Lsp.Protocol;
using FluentASM_IDE.Editing;

namespace FluentASM_IDE.Services;

/// <summary>Motivo por el que una opción de IntelliSense no puede confirmarse.</summary>
internal enum CompletionCommitFailure
{
    None,
    NoItem,
    EmptyInsertion,
    UnknownFormat,
    SessionMismatch,
    MissingRange,
    InvalidRange,
    CaretOutsideRange,
}

/// <summary>Resultado puro del contrato de commit de IntelliSense.</summary>
internal readonly record struct CompletionCommitResult(
    CompletionCommitFailure Failure,
    int ReplaceStart,
    int ReplaceEnd,
    string Insertion,
    int InsertionCaretOffset,
    int InsertionSelectionLength = 0)
{
    public bool IsAccepted => Failure == CompletionCommitFailure.None;
}

/// <summary>
/// Valida el commit de IntelliSense sin depender de WinUI ni de RichEditBox.
/// Recibe el texto/caret vigentes y la opción propuesta por el LSP, y devuelve
/// el rango y la inserción normalizados que la vista puede aplicar.
/// </summary>
internal static class CompletionCommitEvaluator
{
    public static CompletionCommitResult Evaluate(
        string publishedText,
        Position publishedCaret,
        bool sessionOpen,
        string currentText,
        int currentCaretOffset,
        Position currentCaret,
        string? itemLabel,
        string? itemInsertText,
        bool hasExplicitInsertText,
        InsertTextFormat format,
        int? requestedCaretOffset,
        LspRange? replaceRange,
        Func<string, int, int, int> resolveOffset)
    {
        ArgumentNullException.ThrowIfNull(publishedText);
        ArgumentNullException.ThrowIfNull(currentText);
        ArgumentNullException.ThrowIfNull(resolveOffset);

        if (!sessionOpen
            || !string.Equals(publishedText, currentText, StringComparison.Ordinal)
            || publishedCaret != currentCaret)
        {
            return new CompletionCommitResult(
                CompletionCommitFailure.SessionMismatch,
                0,
                currentCaretOffset,
                string.Empty,
                0);
        }

        if (replaceRange is not { } range)
        {
            return new CompletionCommitResult(
                CompletionCommitFailure.MissingRange,
                0,
                currentCaretOffset,
                string.Empty,
                0);
        }

        int replaceStart;
        int replaceEnd;
        try
        {
            replaceStart = resolveOffset(currentText, range.Start.Line, range.Start.Character);
            replaceEnd = resolveOffset(currentText, range.End.Line, range.End.Character);
        }
        catch (ArgumentOutOfRangeException)
        {
            return new CompletionCommitResult(
                CompletionCommitFailure.InvalidRange,
                0,
                currentCaretOffset,
                string.Empty,
                0);
        }

        if (replaceEnd < replaceStart
            || replaceStart < 0
            || replaceEnd > currentText.Length)
        {
            return new CompletionCommitResult(
                CompletionCommitFailure.InvalidRange,
                replaceStart,
                replaceEnd,
                string.Empty,
                0);
        }

        if (replaceEnd != currentCaretOffset)
        {
            return new CompletionCommitResult(
                CompletionCommitFailure.CaretOutsideRange,
                replaceStart,
                replaceEnd,
                string.Empty,
                0);
        }

        if (format is not (InsertTextFormat.PlainText or InsertTextFormat.Snippet))
        {
            return new CompletionCommitResult(
                CompletionCommitFailure.UnknownFormat,
                replaceStart,
                replaceEnd,
                string.Empty,
                0);
        }

        string insertion = hasExplicitInsertText
            ? itemInsertText ?? string.Empty
            : itemLabel ?? string.Empty;
        if (string.IsNullOrEmpty(insertion))
        {
            return new CompletionCommitResult(
                CompletionCommitFailure.EmptyInsertion,
                replaceStart,
                replaceEnd,
                string.Empty,
                0);
        }

        string resolved;
        int insertionCaretOffset;
        int insertionSelectionLength = 0;
        if (format == InsertTextFormat.PlainText)
        {
            resolved = insertion;
            insertionCaretOffset = Math.Clamp(requestedCaretOffset ?? resolved.Length, 0, resolved.Length);
        }
        else
        {
            (resolved, insertionCaretOffset, insertionSelectionLength) =
                SnippetTemplate.Resolve(insertion, requestedCaretOffset);
        }

        return new CompletionCommitResult(
            CompletionCommitFailure.None,
            replaceStart,
            replaceEnd,
            resolved,
            insertionCaretOffset,
            insertionSelectionLength);
    }
}
