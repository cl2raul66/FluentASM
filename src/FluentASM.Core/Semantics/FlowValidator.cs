using FluentASM.Core.Diagnostics;
using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;

namespace FluentASM.Core.Semantics;

/// <summary>
/// Valida los contratos de <c>ipr.flowCall(...)</c>, la invalidación lógica de
/// las entradas, el balance de pila y el cierre explícito de cada rutina
/// (<c>FLUENT_SYNTAX.md</c> §6 y <c>FLUENT_SYNTAX_X64.md</c> §4).
/// </summary>
internal sealed class FlowValidator
{
    private static readonly HashSet<string> WriteOnlyReceivers = new(StringComparer.Ordinal)
    {
        "copy", "pop",
    };

    private static readonly HashSet<string> WritesReceiver = new(StringComparer.Ordinal)
    {
        "copy", "exchange", "conditionalCopy",
        "add", "sub", "addWithCarry", "subWithBorrow", "increment", "decrement", "negate",
        "multiply", "and", "or", "xor", "not",
        "shiftLeft", "shiftRightLogical",
        "rotateLeft", "rotateRight", "testBit", "setBit", "clearBit", "toggleBit",
        "bitExtract",
        "pop",
    };

    private readonly DiagnosticBag diagnostics;
    private readonly SymbolTable symbols;
    private readonly RoutineSymbol routine;
    private readonly HashSet<int> invalidated = [];
    private readonly HashSet<int> loaded = [];

    private int stackDepth;
    private bool reportedImbalance;
    private int verifiedContracts;

    /// <summary>Crea el validador de flujo de una rutina.</summary>
    public FlowValidator(DiagnosticBag diagnostics, SymbolTable symbols, RoutineSymbol routine)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(routine);

        this.diagnostics = diagnostics;
        this.symbols = symbols;
        this.routine = routine;

        foreach (var parameter in routine.Parameters)
        {
            loaded.Add(parameter.RegisterIndex);
        }
    }

    /// <summary>Contratos de llamada verificados correctamente en la rutina.</summary>
    public int VerifiedContracts => verifiedContracts;

    /// <summary>Procesa una acción del cuerpo respecto de lecturas, pila y llamadas.</summary>
    public void ValidateAction(ActionStatementSyntax action)
    {
        ArgumentNullException.ThrowIfNull(action);

        CheckInvalidatedReads(action);

        if (action.Verb.Text == "test")
        {
            ValidateTestOperandsLoaded(action);
        }

        if (action.Verb.Text == "compare")
        {
            ValidateCompareOperandsLoaded(action);
        }

        if (action.Verb.Text == "add")
        {
            ValidateAddOperandsLoaded(action);
        }

        if (action.Verb.Text is "outputIO" or "inputIO")
        {
            ValidatePortIoOperands(action);
        }

        if (action.Verb.Text == "flowLoop")
        {
            ValidateFlowLoopCounter(action);
        }

        if (action.Verb.Text == "flowCall")
        {
            var outcome = ValidateFlowCall(action);
            if (outcome.Found)
            {
                foreach (var index in outcome.Inputs)
                {
                    invalidated.Add(index);
                    loaded.Remove(index);
                }

                if (outcome.OutputIndex >= 0)
                {
                    Load(outcome.OutputIndex);
                }

                if (outcome.Valid)
                {
                    verifiedContracts++;
                }
            }
        }

        TraceStack(action);
        TraceWrites(action);
    }

    /// <summary>Valida el cierre explícito y el balance final de la pila.</summary>
    public void ValidateClosure()
    {
        if (stackDepth != 0 && !reportedImbalance)
        {
            diagnostics.Error(
                DiagnosticIds.StackImbalance,
                $"La rutina '{routine.DisplayName}' termina con {stackDepth} byte(s) de desbalance en Stack.",
                routine.Definition.Name?.Location,
                routine.Definition.Span);
        }

        var last = routine.Definition.Body.OfType<ActionStatementSyntax>().LastOrDefault();
        if (last is null)
        {
            ReportNotClosed("La rutina no contiene instrucciones y no cierra ningún camino.");
            return;
        }

        if (IsClosingAction(last))
        {
            return;
        }

        ReportNotClosed(
            "La rutina debe cerrar cada camino con ipr.flowStackJump() o cpu.halt(); "
            + $"la última instrucción es '{last.Verb.Text}'.");
    }

    private void ReportNotClosed(string message) =>
        diagnostics.Error(
            DiagnosticIds.RoutineNotClosed,
            message,
            routine.Definition.Name?.Location,
            routine.Definition.Span);

    private static bool IsClosingAction(ActionStatementSyntax action)
    {
        if (action.Receiver is not IdentifierExpressionSyntax receiver)
        {
            return false;
        }

        return (receiver.Identifier.Text == "ipr" && action.Verb.Text == "flowStackJump")
            || (receiver.Identifier.Text == "cpu" && action.Verb.Text == "halt")
            || (receiver.Identifier.Text == "ipr"
                && action.Verb.Text == "flowJump"
                && action.Arguments.Count == 1
                && action.Arguments[0] is LabelReferenceSyntax or IdentifierExpressionSyntax);
    }

    private CallOutcome ValidateFlowCall(ActionStatementSyntax action)
    {
        var inputs = new List<int>();

        if (!FlowContracts.TryRead(action.Arguments[0], out var contract))
        {
            Report(
                DiagnosticIds.CallContractMismatch,
                "ipr.flowCall exige 'c -> c.target(rutina).inputs(...).output(...)' o el nombre de una rutina.",
                action.Arguments[0]);
            return new CallOutcome(Found: false, Valid: false, inputs, OutputIndex: -1);
        }

        if (contract.Target is null)
        {
            Report(
                DiagnosticIds.CallContractMismatch,
                "El contrato de ipr.flowCall debe declarar .target(rutina).",
                action.Arguments[0]);
            return new CallOutcome(Found: false, Valid: false, inputs, OutputIndex: -1);
        }

        if (!symbols.TryGetRoutine(contract.Target.Text, out var target))
        {
            ReportToken(
                DiagnosticIds.CallTargetNotFound,
                $"La rutina destino '{contract.Target.Text}' no existe.",
                contract.Target);
            return new CallOutcome(Found: false, Valid: false, inputs, OutputIndex: -1);
        }

        var valid = true;

        if (contract.ShortForm)
        {
            if (target.Parameters.Count > 0 || target.Returns is not null)
            {
                ReportToken(
                    DiagnosticIds.CallContractMismatch,
                    $"'{target.DisplayName}' recibe entradas o devuelve valor; usa la forma completa con "
                    + ".target(...).inputs(...).output(...).",
                    contract.Target);
                valid = false;
            }

            return new CallOutcome(Found: true, valid, inputs, OutputIndex: -1);
        }

        if (contract.Inputs is null)
        {
            if (target.Parameters.Count > 0)
            {
                ReportToken(
                    DiagnosticIds.CallContractMismatch,
                    $"'{target.DisplayName}' espera {target.Parameters.Count} entrada(s) y el contrato no declara .inputs(...).",
                    contract.Target);
                valid = false;
            }
        }
        else
        {
            if (contract.Inputs.Count != target.Parameters.Count)
            {
                ReportToken(
                    DiagnosticIds.CallContractMismatch,
                    $"'{target.DisplayName}' espera {target.Parameters.Count} entrada(s) y el contrato declara {contract.Inputs.Count}.",
                    contract.Target);
                valid = false;
            }

            var count = Math.Min(contract.Inputs.Count, target.Parameters.Count);
            for (var index = 0; index < count; index++)
            {
                if (!ValidateInput(target, index, contract.Inputs[index], inputs))
                {
                    valid = false;
                }
            }
        }

        var outputIndex = ValidateOutput(target, contract.Output, action.Arguments[0], ref valid);
        return new CallOutcome(Found: true, valid, inputs, outputIndex);
    }

    private bool ValidateInput(
        RoutineSymbol target,
        int index,
        ExpressionSyntax expression,
        List<int> inputs)
    {
        var parameter = target.Parameters[index];

        if (!RegisterModel.TryResolve(expression, out var reference) || !reference.IsGpr)
        {
            Report(
                DiagnosticIds.CallContractMismatch,
                $"La entrada {index + 1} de '{target.DisplayName}' debe ser un registro gpr.",
                expression);
            return false;
        }

        inputs.Add(reference.Index);
        var valid = true;

        if (reference.Index != parameter.RegisterIndex)
        {
            Report(
                DiagnosticIds.CallContractMismatch,
                $"La entrada {index + 1} de '{target.DisplayName}' corresponde a gpr{parameter.RegisterIndex}, "
                + $"no a {reference.Display}.",
                expression);
            valid = false;
        }

        if (reference.Bits != parameter.Magnitude.Bits)
        {
            Report(
                DiagnosticIds.CallContractMismatch,
                $"La entrada {index + 1} de '{target.DisplayName}' ocupa {parameter.Magnitude.Bits} bits y "
                + $"{reference.Display} ocupa {reference.Bits} bits.",
                expression);
            valid = false;
        }

        if (invalidated.Contains(reference.Index))
        {
            return false;
        }

        if (!loaded.Contains(reference.Index))
        {
            Report(
                DiagnosticIds.CallInputNotLoaded,
                $"La entrada '{reference.Display}' de '{target.DisplayName}' se usa antes de ser cargada.",
                expression);
            valid = false;
        }

        return valid;
    }

    private int ValidateOutput(
        RoutineSymbol target,
        ExpressionSyntax? output,
        ExpressionSyntax callExpression,
        ref bool valid)
    {
        if (target.Returns is not { } expected)
        {
            if (output is not null)
            {
                Report(
                    DiagnosticIds.CallContractMismatch,
                    $"'{target.DisplayName}' no declara d.returns(...) y el contrato sí declara .output(...).",
                    output);
                valid = false;
            }

            return -1;
        }

        if (output is null)
        {
            Report(
                DiagnosticIds.CallContractMismatch,
                $"'{target.DisplayName}' devuelve {expected.Display} y el contrato no declara .output(...).",
                callExpression);
            valid = false;
            return -1;
        }

        if (!RegisterModel.TryResolve(output, out var actual) || !SameRegister(actual, expected))
        {
            Report(
                DiagnosticIds.CallContractMismatch,
                $"El .output(...) debe coincidir con d.returns({expected.Display}) de '{target.DisplayName}'.",
                output);
            valid = false;
            return -1;
        }

        return actual.Index;
    }

    private static bool SameRegister(RegisterReference left, RegisterReference right) =>
        left.Unit == right.Unit
        && left.Index == right.Index
        && left.View == right.View
        && string.Equals(left.Member, right.Member, StringComparison.Ordinal);

    private void ValidateTestOperandsLoaded(ActionStatementSyntax action)
    {
        foreach (var operand in action.Arguments)
        {
            if (!RegisterModel.TryResolve(operand, out var reference) || !reference.IsGpr
                || invalidated.Contains(reference.Index)
                || loaded.Contains(reference.Index))
            {
                continue;
            }

            var token = SyntaxTraversal.FirstToken(operand);
            diagnostics.Error(
                DiagnosticIds.CallInputNotLoaded,
                $"El operando '{reference.Display}' de 'test' se usa antes de ser cargado; inicialízalo antes de la prueba.",
                token?.Location,
                operand.Span);
        }
    }

    /// <summary>
    /// Exige que ambos operandos de <c>compare</c> estén cargados antes de la
    /// comparación (FASM5006). La lectura de un registro invalidado por
    /// <c>ipr.flowCall(...)</c> ya la reporta <see cref="CheckInvalidatedReads"/>
    /// (FASM5003) y no se duplica.
    /// </summary>
    private void ValidateCompareOperandsLoaded(ActionStatementSyntax action)
    {
        if (action.Arguments.Count != 2)
        {
            return;
        }

        foreach (var operand in action.Arguments)
        {
            if (!RegisterModel.TryResolve(operand, out var reference) || !reference.IsGpr
                || invalidated.Contains(reference.Index)
                || loaded.Contains(reference.Index))
            {
                continue;
            }

            var token = SyntaxTraversal.FirstToken(operand);
            diagnostics.Error(
                DiagnosticIds.CallInputNotLoaded,
                $"El operando '{reference.Display}' de 'compare' se usa antes de ser cargado; "
                + "inicialízalo antes de la comparación.",
                token?.Location,
                operand.Span);
        }
    }

    /// <summary>
    /// Exige que los operandos GPR de <c>add</c> estén cargados antes de la
    /// suma (FASM5006). La lectura de un registro invalidado por
    /// <c>ipr.flowCall(...)</c> ya la reporta <see cref="CheckInvalidatedReads"/>
    /// (FASM5003) y no se duplica.
    /// </summary>
    private void ValidateAddOperandsLoaded(ActionStatementSyntax action)
    {
        if (action.Arguments.Count < 2)
        {
            return;
        }

        foreach (var operand in action.Arguments.Take(2))
        {
            if (!RegisterModel.TryResolve(operand, out var reference) || !reference.IsGpr
                || reference.Index == 4
                || invalidated.Contains(reference.Index)
                || loaded.Contains(reference.Index))
            {
                continue;
            }

            var token = SyntaxTraversal.FirstToken(operand);
            diagnostics.Error(
                DiagnosticIds.CallInputNotLoaded,
                $"El operando '{reference.Display}' de 'add' se usa antes de ser cargado; "
                + "inicialízalo antes de la suma.",
                token?.Location,
                operand.Span);
        }
    }

    private void CheckInvalidatedReads(ActionStatementSyntax action)
    {
        var references = new List<RegisterReference>();

        if (TryGetFlowLoopCounter(action, out var counter))
        {
            if (RegisterModel.TryResolve(counter, out var counterReference) && counterReference.IsGpr)
            {
                references.Add(counterReference);
            }
        }
        else if (action.Verb.Text == "flowCall")
        {
            if (FlowContracts.TryRead(action.Arguments[0], out var contract) && contract.Inputs is { } inputs)
            {
                foreach (var input in inputs)
                {
                    if (RegisterModel.TryResolve(input, out var reference) && reference.IsGpr)
                    {
                        references.Add(reference);
                    }
                }
            }
        }
        else
        {
            var readsReceiver = !WriteOnlyReceivers.Contains(action.Verb.Text)
                || action.Receiver is MemoryOperandSyntax or PortOperandSyntax;

            if (readsReceiver)
            {
                CollectRegisters(action.Receiver, references);
            }

            // En port.inputIO el operando 'into' es destino de escritura, no
            // lectura: solo se comprueban la dirección y los operandos previos.
            var argumentCount = action.Verb.Text == "inputIO"
                ? Math.Max(0, action.Arguments.Count - 1)
                : action.Arguments.Count;
            for (var argumentIndex = 0; argumentIndex < argumentCount; argumentIndex++)
            {
                CollectRegisters(action.Arguments[argumentIndex], references);
            }
        }

        var reported = new HashSet<int>();
        foreach (var reference in references)
        {
            if (invalidated.Contains(reference.Index) && reported.Add(reference.Index))
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidatedInputRead,
                    $"'{reference.Display}' quedó invalidado lógicamente tras ipr.flowCall(...) y se lee antes de recargarlo.",
                    reference.Token?.Location,
                    reference.Token?.Span);
            }
        }
    }

    private void CollectRegisters(ExpressionSyntax expression, List<RegisterReference> references)
    {
        switch (expression)
        {
            case RegisterPairSyntax pair:
                CollectRegisters(pair.High, references);
                CollectRegisters(pair.Low, references);
                break;

            case EffectTupleSyntax tuple:
                foreach (var member in tuple.Members)
                {
                    CollectRegisters(member, references);
                }

                break;

            case ConditionalExpressionSyntax conditional:
                CollectRegisters(conditional.Value, references);
                break;

            case MemoryOperandSyntax memory:
                CollectRegisters(memory.Address.Base, references);
                if (memory.Address.Index is { } index)
                {
                    CollectRegisters(index.Register, references);
                }

                break;

            case PortOperandSyntax port:
                CollectRegisters(port.Address, references);
                break;

            case SizedAccessSyntax sized:
                CollectRegisters(sized.Source, references);
                break;

            case NamedPortSyntax:
            case LambdaExpressionSyntax:
                break;

            default:
                if (RegisterModel.TryResolve(expression, out var reference) && reference.IsGpr)
                {
                    references.Add(reference);
                }

                break;
        }
    }

    private void TraceWrites(ActionStatementSyntax action)
    {
        var verb = action.Verb.Text;

        if (WritesReceiver.Contains(verb)
            && RegisterModel.TryResolve(action.Receiver, out var receiver)
            && receiver.IsGpr)
        {
            Load(receiver.Index);
        }

        switch (verb)
        {
            case "add":
                // El receptor canónico es (dst; frf.zero; ...): el destino
                // declarado en la tupla queda escrito tras ADD/ADC.
                if (action.Receiver is EffectTupleSyntax { Members.Count: 6 } tuple
                    && RegisterModel.TryResolve(tuple.Members[0], out var destination)
                    && destination.IsGpr)
                {
                    Load(destination.Index);
                }

                break;

            case "multiply":
            case "divide":
                Load(0);
                Load(2);
                break;

            case "inputIO":
                // port.inputIO(address <dir> into gpr0:N): el acumulador queda
                // escrito con el dato leído del puerto.
                if (action.Arguments.Count == 2
                    && RegisterModel.TryResolve(action.Arguments[1], out var written)
                    && written.IsGpr)
                {
                    Load(written.Index);
                }

                break;

            case "flowLoop":
                if (TryGetFlowLoopCounter(action, out _))
                {
                    // flowLoop lee y modifica gpr1 (decremento completo de 64 bits):
                    // el contador queda escrito tras el bucle, pero no se limpia una
                    // invalidación previa; si venía invalidado debe recargarse.
                    loaded.Add(1);
                }

                break;

            case "copyBlock":
            case "fillBlock":
                Load(1);
                Load(6);
                Load(7);
                break;

            default:
                break;
        }
    }

    /// <summary>
    /// Valida que <c>gpr1</c> esté cargado antes de <c>flowLoop</c>. Si venía
    /// invalidado tras <c>ipr.flowCall(...)</c>, <see cref="CheckInvalidatedReads"/>
    /// ya emite <c>FASM5003</c> y no se duplica el diagnóstico.
    /// </summary>
    private void ValidateFlowLoopCounter(ActionStatementSyntax action)
    {
        if (!TryGetFlowLoopCounter(action, out var counter)
            || !RegisterModel.TryResolve(counter, out var reference))
        {
            return;
        }

        if (invalidated.Contains(reference.Index))
        {
            return;
        }

        if (!loaded.Contains(reference.Index))
        {
            var token = SyntaxTraversal.FirstToken(counter);
            diagnostics.Error(
                DiagnosticIds.CallInputNotLoaded,
                $"El contador '{reference.Display}' de flowLoop se usa antes de ser cargado; "
                + "inicialízalo antes del bucle.",
                token?.Location,
                counter.Span);
        }
    }

    /// <summary>
    /// Exige que la dirección y el dato de <c>port.outputIO</c>/<c>port.inputIO</c>
    /// estén cargados antes de usarse (FASM5006). Solo se comprueban las formas
    /// válidas (<c>gpr2:16</c> en la dirección y el acumulador <c>gpr0</c> en el
    /// dato); un operando inválido ya recibe su error de operandos (FASM4001).
    /// La lectura de un registro invalidado por <c>ipr.flowCall(...)</c> ya la
    /// reporta <see cref="CheckInvalidatedReads"/> (FASM5003) y no se duplica.
    /// </summary>
    private void ValidatePortIoOperands(ActionStatementSyntax action)
    {
        if (action.Arguments.Count != 2)
        {
            return;
        }

        if (RegisterModel.TryResolve(action.Arguments[0], out var address)
            && address.IsGpr
            && address.Index == 2
            && address.View == RegisterView.Low16)
        {
            RequireLoaded(action.Arguments[0], address, "dirección del puerto");
        }

        if (action.Verb.Text == "outputIO"
            && RegisterModel.TryResolve(action.Arguments[1], out var data)
            && data.IsGpr
            && data.Index == 0)
        {
            RequireLoaded(action.Arguments[1], data, "dato de la escritura");
        }
    }

    private void RequireLoaded(ExpressionSyntax expression, RegisterReference reference, string role)
    {
        if (invalidated.Contains(reference.Index) || loaded.Contains(reference.Index))
        {
            return;
        }

        var token = SyntaxTraversal.FirstToken(expression);
        diagnostics.Error(
            DiagnosticIds.CallInputNotLoaded,
            $"{role} '{reference.Display}' sin cargar antes de la instrucción; "
            + "inicialízalo antes (p. ej. gpr2.copy(port.com1) para la dirección).",
            token?.Location,
            expression.Span);
    }

    /// <summary>
    /// Obtiene el contador de la tupla canónica <c>(ipr; gpr1.decrement)</c>
    /// cuando el receptor de <c>flowLoop</c> tiene esa forma.
    /// </summary>
    private static bool TryGetFlowLoopCounter(ActionStatementSyntax action, out ExpressionSyntax counter)
    {
        counter = null!;
        if (action.Verb.Text != "flowLoop"
            || action.Receiver is not RegisterPairSyntax
            {
                High: IdentifierExpressionSyntax { Identifier.Text: "ipr" },
                Low: MemberAccessSyntax { Receiver: var candidate, Member.Text: "decrement" },
            })
        {
            return false;
        }

        if (!RegisterModel.TryResolve(candidate, out var reference)
            || !reference.IsGpr
            || reference.Index != 1
            || reference.View != RegisterView.Full)
        {
            return false;
        }

        counter = candidate;
        return true;
    }

    private void Load(int registerIndex)
    {
        loaded.Add(registerIndex);
        invalidated.Remove(registerIndex);
    }

    private void TraceStack(ActionStatementSyntax action)
    {
        switch (action.Verb.Text)
        {
            case "push":
                stackDepth += 8;
                break;

            case "pop":
                stackDepth -= 8;
                CheckStackDepth(action);
                break;

            case "reserve":
                stackDepth += StackBytes(action.Arguments[0]);
                break;

            case "release":
                stackDepth -= StackBytes(action.Arguments[0]);
                CheckStackDepth(action);
                break;

            case "flowCall":
                if (Math.Abs(stackDepth) % 16 != 0)
                {
                    diagnostics.Error(
                        DiagnosticIds.StackNotAligned,
                        $"Stack debe estar alineada a 16 bytes antes de ipr.flowCall(...); "
                        + $"el desplazamiento actual es {stackDepth} byte(s).",
                        action.Verb.Location,
                        action.Span);
                }

                break;

            case "flowStackJump":
                if (stackDepth != 0)
                {
                    diagnostics.Error(
                        DiagnosticIds.StackImbalance,
                        $"ipr.flowStackJump() requiere Stack equilibrada; hay {stackDepth} byte(s) pendientes.",
                        action.Verb.Location,
                        action.Span);
                    reportedImbalance = true;
                }

                break;

            default:
                break;
        }
    }

    private void CheckStackDepth(ActionStatementSyntax action)
    {
        if (stackDepth >= 0)
        {
            return;
        }

        diagnostics.Error(
            DiagnosticIds.StackImbalance,
            $"La pila retrocede {Math.Abs(stackDepth)} byte(s) por debajo del nivel de entrada de la rutina.",
            action.Verb.Location,
            action.Span);
        reportedImbalance = true;
        stackDepth = 0;
    }

    private static int StackBytes(ExpressionSyntax expression) =>
        expression is MagnitudeSyntax magnitude && MagnitudeInfo.TryCreate(magnitude, out var info)
            ? (int)Math.Min(info.Bytes, int.MaxValue)
            : 0;

    private void Report(string id, string message, ExpressionSyntax? expression)
    {
        var token = expression is null ? null : SyntaxTraversal.FirstToken(expression);
        var location = token?.Location ?? routine.Definition.Name?.Location;
        var span = expression?.Span ?? routine.Definition.Span;
        diagnostics.Error(id, message, location, span);
    }

    private void ReportToken(string id, string message, Token? token) =>
        diagnostics.Error(
            id,
            message,
            token?.Location ?? routine.Definition.Name?.Location,
            token?.Span ?? routine.Definition.Span);

    private readonly record struct CallOutcome(
        bool Found,
        bool Valid,
        IReadOnlyList<int> Inputs,
        int OutputIndex);

}
