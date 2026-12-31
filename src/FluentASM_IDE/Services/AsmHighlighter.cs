using System;
using System.Collections.Generic;
using FluentASM.Lsp.Protocol;
using FluentASM_IDE.Common.Services;
using FluentASM_IDE.Helpers;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace FluentASM_IDE.Services;

/// <summary>
/// Resaltador de sintaxis para FluentASM en <see cref="RichEditBox"/>.
/// No conoce el lenguaje ni usa expresiones regulares: solo aplica los spans
/// clasificados que entrega <c>ILanguageService.GetHighlightTokens</c>.
/// </summary>
public static class AsmHighlighter
{
    /// <summary>Color por defecto del tema activo para la sintaxis.</summary>
    public static Color ColorDefault => ThemeResources.Color("SyntaxDefaultColor");

    /// <summary>
    /// Aplica el resaltado de la versión analizada. Los offsets de los tokens
    /// son absolutos sobre el texto normalizado; se traducen a offsets del
    /// <c>RichEditBox</c> con un único recorrido.
    /// </summary>
    /// <param name="editor">Editor destino.</param>
    /// <param name="tokens">Tokens clasificados por el LSP.</param>
    /// <param name="normalizedText">Texto normalizado al que pertenecen los tokens.</param>
    public static void Apply(RichEditBox editor, IReadOnlyList<HighlightToken> tokens, string normalizedText)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(normalizedText);

        editor.Document.GetText(TextGetOptions.None, out string editorText);
        if (string.IsNullOrEmpty(editorText))
        {
            return;
        }

        // Los spans solo son válidos si el texto no cambió desde el análisis.
        if (!string.Equals(DocumentText.Normalize(editorText), normalizedText, StringComparison.Ordinal))
        {
            return;
        }

        int[] map = DocumentText.BuildNormalizedToEditorMap(editorText);
        int editorLength = editorText.Length;

        var document = editor.Document;
        int selectionStart = document.Selection.StartPosition;
        int selectionEnd = document.Selection.EndPosition;

        document.BatchDisplayUpdates();
        try
        {
            var all = document.GetRange(0, editorLength).CharacterFormat;
            all.ForegroundColor = ColorDefault;
            all.Bold = FormatEffect.Off;
            all.Italic = FormatEffect.Off;

            foreach (var token in tokens)
            {
                int start = MapOffset(map, token.Start);
                int end = MapOffset(map, token.Start + token.Length);
                if (end <= start)
                {
                    continue;
                }

                var range = document.GetRange(start, Math.Min(end, editorLength));
                var format = range.CharacterFormat;
                format.ForegroundColor = GetColor(token.Kind);

                if (token.Kind == HighlightTokenKind.Comment)
                {
                    format.Italic = FormatEffect.On;
                }

                if (token.Kind is HighlightTokenKind.Keyword
                    or HighlightTokenKind.FlowConstructor
                    or HighlightTokenKind.Label)
                {
                    format.Bold = FormatEffect.On;
                }
            }
        }
        finally
        {
            document.Selection.SetRange(selectionStart, selectionEnd);
            document.ApplyDisplayUpdates();
        }
    }

    /// <summary>Color del tema actual para una categoría de token.</summary>
    /// <summary>Color del tema activo para una categoría de token, resuelto desde <c>App.xaml</c>.</summary>
    public static Color GetColor(HighlightTokenKind kind) => kind switch
    {
        HighlightTokenKind.Keyword or HighlightTokenKind.Verb => ThemeResources.Color("SyntaxKeywordColor"),
        HighlightTokenKind.Routine or HighlightTokenKind.Magnitude or HighlightTokenKind.Data => ThemeResources.Color("SyntaxTypeColor"),
        HighlightTokenKind.FlowConstructor or HighlightTokenKind.Label => ThemeResources.Color("SyntaxSectionColor"),
        HighlightTokenKind.Directive => ThemeResources.Color("SyntaxDirectiveColor"),
        HighlightTokenKind.Register or HighlightTokenKind.Flag => ThemeResources.Color("SyntaxRegisterColor"),
        HighlightTokenKind.Number => ThemeResources.Color("SyntaxNumberColor"),
        HighlightTokenKind.String => ThemeResources.Color("SyntaxStringColor"),
        HighlightTokenKind.Comment => ThemeResources.Color("SyntaxCommentColor"),
        HighlightTokenKind.Operator or HighlightTokenKind.Punctuation => ThemeResources.Color("SyntaxOperatorColor"),
        _ => ColorDefault,
    };

    private static int MapOffset(int[] map, int normalizedOffset)
    {
        if (map.Length == 0)
        {
            return 0;
        }

        int index = Math.Clamp(normalizedOffset, 0, map.Length - 1);
        return map[index];
    }
}
