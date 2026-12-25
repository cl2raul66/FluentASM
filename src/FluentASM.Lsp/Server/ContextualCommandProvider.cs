using FluentASM.Core.Catalog;
using FluentASM.Core.Diagnostics;
using FluentASM.Core.Semantics;
using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;
using FluentASM.Lsp.Protocol;

namespace FluentASM.Lsp.Server;

/// <summary>Resuelve comandos de paleta que dependen del elemento bajo el caret.</summary>
internal static class ContextualCommandProvider
{
    public const string GenerateRoutineFromReference = "/generate-routine-from-reference";

    public static IReadOnlyList<ContextualCommand> GetCommands(DocumentSnapshot snapshot, Position position)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.SemanticResult is not { } semantic
            || !TryGetNamedRoutinesBody(snapshot, out var body))
        {
            return Array.Empty<ContextualCommand>();
        }

        int caret = snapshot.Lines.ToOffset(position);
        foreach (RoutineDefinitionSyntax routine in snapshot.ParseResult.Root.Execute?.Routines ?? [])
        {
            foreach (ActionStatementSyntax action in routine.Body.OfType<ActionStatementSyntax>())
            {
                if (!FlowContracts.TryRead(action, out var contract)
                    || contract.Target is not { Kind: TokenKind.Identifier } target
                    || caret < target.Span.Start
                    || caret > target.Span.End
                    || semantic.Symbols.TryGetRoutine(target.Text, out _)
                    || semantic.Symbols.TryGetData(target.Text, out _)
                    || IsReservedTarget(target.Text)
                    || !HasMissingRoutineDiagnostic(snapshot, target)
                    || !TryCreateRoutineBody(snapshot, contract, out var generatedBody)
                    || !TryGetInsertion(snapshot, body, generatedBody, out var edit))
                {
                    continue;
                }

                return
                [
                    new ContextualCommand(
                        GenerateRoutineFromReference,
                        $"Generar rutina '{target.Text}'",
                        edit,
                        snapshot.Version),
                ];
            }
        }

        return Array.Empty<ContextualCommand>();
    }

    private static bool HasMissingRoutineDiagnostic(DocumentSnapshot snapshot, Token target)
    {
        foreach (LspDiagnostic diagnostic in snapshot.Diagnostics)
        {
            if (!string.Equals(diagnostic.Code, DiagnosticIds.CallTargetNotFound, StringComparison.Ordinal))
            {
                continue;
            }

            if (snapshot.Lines.ToOffset(diagnostic.Range.Start) == target.Span.Start
                && snapshot.Lines.ToOffset(diagnostic.Range.End) == target.Span.End)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsReservedTarget(string name) =>
        RegisterModel.TryGetGprIndex(name, out _)
        || RegisterModel.TryGetLegacySuggestion(name, out _)
        || LanguageCatalog.Units.Any(unit => string.Equals(unit.Name, name, StringComparison.Ordinal))
        || LanguageCatalog.Gprs.Any(gpr => string.Equals(gpr.Name, name, StringComparison.Ordinal))
        || LanguageCatalog.ContextualKeywords.Any(keyword => string.Equals(keyword.Name, name, StringComparison.Ordinal));

    private static bool TryCreateRoutineBody(
        DocumentSnapshot snapshot,
        FlowCallContract contract,
        out string generated)
    {
        generated = string.Empty;
        if (contract.Target is not { } target)
        {
            return false;
        }

        IReadOnlyList<ExpressionSyntax> inputs = contract.Inputs ?? [];
        if (inputs.Count > RegisterModel.MaxParameters)
        {
            return false;
        }

        var parameters = new List<string>(inputs.Count);
        for (int index = 0; index < inputs.Count; index++)
        {
            if (!RegisterModel.TryResolve(inputs[index], out RegisterReference register)
                || !register.IsGpr
                || register.View == RegisterView.Invalid
                || register.Index != RegisterModel.InputRegister(index)
                || !TryGetByteMagnitude(register.Bits, out string magnitude))
            {
                return false;
            }

            parameters.Add($"arg{index + 1}<{magnitude}>");
        }

        string? outputText = null;
        if (contract.Output is { } output)
        {
            if (!RegisterModel.TryResolve(output, out RegisterReference register)
                || !register.IsGpr
                || register.View == RegisterView.Invalid)
            {
                return false;
            }

            outputText = GetSourceText(snapshot.Text, output.Span);
            if (string.IsNullOrWhiteSpace(outputText))
            {
                return false;
            }
        }

        var lines = new List<string>
        {
            $"rt.define(d -> {{",
            $"    d.id({target.Text})",
        };

        if (outputText is not null)
        {
            lines.Add($"    d.returns({outputText})");
        }

        string signature = parameters.Count == 0
            ? "()"
            : $"({string.Join(", ", parameters)})";
        lines.Add($"    d.run({signature} -> {{");
        if (outputText is not null)
        {
            lines.Add($"        {outputText}.copy(defaultValue)");
        }

        lines.Add("        ipr.flowStackJump()");
        lines.Add("    })");
        lines.Add("})");
        generated = string.Join("\n", lines);
        return true;
    }

    private static bool TryGetByteMagnitude(int bits, out string magnitude)
    {
        magnitude = bits switch
        {
            8 => "byte:1",
            16 => "byte:2",
            32 => "byte:4",
            64 => "byte:8",
            _ => string.Empty,
        };
        return magnitude.Length > 0;
    }

    private static string GetSourceText(string text, TextSpan span) =>
        span.Start >= 0 && span.End <= text.Length
            ? text.Substring(span.Start, span.Length)
            : string.Empty;

    private static bool TryGetNamedRoutinesBody(
        DocumentSnapshot snapshot,
        out BlockBodySyntax body)
    {
        body = null!;
        if (snapshot.ParseResult.Root.Execute?.Content?.Body is not BlockBodySyntax executeBody)
        {
            return false;
        }

        ActionStatementSyntax? routines = executeBody.Statements
            .OfType<ActionStatementSyntax>()
            .FirstOrDefault(action => action.Verb.Text == "routines"
                && action.Receiver is IdentifierExpressionSyntax);
        if (routines is null
            || routines.Arguments.Count != 1
            || routines.Arguments[0] is not LambdaExpressionSyntax lambda
            || lambda.Parameters.Count != 1
            || lambda.Parameters[0].Name.Text == "_"
            || lambda.Body is not BlockBodySyntax routinesBody)
        {
            return false;
        }

        body = routinesBody;
        return true;
    }

    private static bool TryGetInsertion(
        DocumentSnapshot snapshot,
        BlockBodySyntax routinesBody,
        string generatedBody,
        out LspTextEdit edit)
    {
        edit = null!;
        int depth = 0;
        Token? closeBrace = null;
        foreach (Token token in snapshot.LexResult.Tokens)
        {
            if (token.Span.Start < routinesBody.Span.Start || token.Span.End > routinesBody.Span.End)
            {
                continue;
            }

            if (token.Kind == TokenKind.OpenBrace)
            {
                depth++;
            }
            else if (token.Kind == TokenKind.CloseBrace && --depth == 0)
            {
                closeBrace = token;
                break;
            }
        }

        if (closeBrace is null || depth != 0)
        {
            return false;
        }

        int lineStart = snapshot.Text.LastIndexOf('\n', Math.Max(0, closeBrace.Span.Start - 1));
        lineStart = lineStart < 0 ? 0 : lineStart + 1;
        string existingIndent = snapshot.Text[lineStart..closeBrace.Span.Start];
        if (existingIndent.Any(character => character is not (' ' or '\t')))
        {
            return false;
        }

        string newline = snapshot.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string childIndent = existingIndent + "    ";
        string insertionText = childIndent
            + generatedBody.Replace("\n", newline + childIndent, StringComparison.Ordinal)
            + newline;
        edit = new LspTextEdit(
            new LspRange(snapshot.Lines.ToPosition(lineStart), snapshot.Lines.ToPosition(lineStart)),
            insertionText);
        return true;
    }
}
