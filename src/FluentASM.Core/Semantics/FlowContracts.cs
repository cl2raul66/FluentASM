using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;

namespace FluentASM.Core.Semantics;

/// <summary>Contrato resuelto de una llamada a rutina mediante <c>ipr.flowCall</c>.</summary>
/// <param name="Target">Identificador de rutina llamado; es nulo si la forma larga está incompleta.</param>
/// <param name="Inputs">Fuentes de entrada; nulo en la forma corta, vacía si se declara <c>.inputs()</c>.</param>
/// <param name="Output">Destino de retorno declarado con <c>.output(...)</c>, si existe.</param>
/// <param name="ShortForm">Indica si la llamada usa directamente <c>ipr.flowCall(rutina)</c>.</param>
public readonly record struct FlowCallContract(
    Token? Target,
    IReadOnlyList<ExpressionSyntax>? Inputs,
    ExpressionSyntax? Output,
    bool ShortForm);

/// <summary>
/// Lectura compartida del contrato sintáctico de <c>ipr.flowCall(...)</c>, para
/// que las herramientas que dependen de la firma no repliquen su interpretación.
/// </summary>
public static class FlowContracts
{
    /// <summary>
    /// Intenta leer el contrato de una acción <c>flowCall</c> en forma corta o larga.
    /// </summary>
    public static bool TryRead(ActionStatementSyntax action, out FlowCallContract contract)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action.Verb.Text != "flowCall" || action.Arguments.Count != 1)
        {
            contract = default;
            return false;
        }

        return TryRead(action.Arguments[0], out contract);
    }

    /// <summary>Intenta leer la expresión que constituye el argumento de <c>flowCall</c>.</summary>
    public static bool TryRead(ExpressionSyntax expression, out FlowCallContract contract)
    {
        ArgumentNullException.ThrowIfNull(expression);

        switch (expression)
        {
            case IdentifierExpressionSyntax identifier:
                contract = new FlowCallContract(identifier.Identifier, null, null, ShortForm: true);
                return true;

            case LambdaExpressionSyntax { Body: FluentChainBodySyntax chain }:
                Token? target = null;
                IReadOnlyList<ExpressionSyntax>? inputs = null;
                ExpressionSyntax? output = null;

                foreach (var call in chain.Calls)
                {
                    switch (call.Name.Text)
                    {
                        case "target" when call.Arguments.Count == 1
                            && call.Arguments[0] is IdentifierExpressionSyntax name:
                            target = name.Identifier;
                            break;

                        case "inputs":
                            inputs = call.Arguments;
                            break;

                        case "output" when call.Arguments.Count == 1:
                            output = call.Arguments[0];
                            break;

                        default:
                            break;
                    }
                }

                contract = new FlowCallContract(target, inputs, output, ShortForm: false);
                return target is not null;

            default:
                contract = default;
                return false;
        }
    }
}
