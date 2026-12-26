using FluentASM.Core.Diagnostics;
using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;

namespace FluentASM.Core.Semantics;

/// <summary>
/// Valida verbos, número de argumentos, tuplas de receptor, direccionamiento
/// SIB y copias memoria → memoria, y calcula el efecto de cada instrucción
/// sobre <c>frf</c>.
/// </summary>
internal sealed class VerbValidator
{
    private readonly DiagnosticBag diagnostics;
    private readonly SymbolTable symbols;
    private readonly RoutineSymbol routine;

    /// <summary>Crea un validador de verbos para una rutina.</summary>
    public VerbValidator(DiagnosticBag diagnostics, SymbolTable symbols, RoutineSymbol routine)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(routine);

        this.diagnostics = diagnostics;
        this.symbols = symbols;
        this.routine = routine;
    }

    /// <summary>Valida la forma del verbo, sus argumentos y el direccionamiento.</summary>
    public void ValidateAction(ActionStatementSyntax action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (action.Verb.Text == "loadAddress"
            || RegisterModel.TryGetLegacySuggestion(action.Verb.Text, out _)
            || FindLegacyReceiver(action.Receiver) is not null
            || IsLegacyPortCopy(action))
        {
            return;
        }

        if (action.Verb.Text == "test")
        {
            ValidateTestAction(action);
            return;
        }

        if (action.Verb.Text == "compare")
        {
            ValidateCompareAction(action);
            return;
        }

        if (action.Verb.Text is "add" or "addWithCarry")
        {
            ValidateAddAction(action);
            return;
        }

        if (!VerbCatalog.TryGet(action.Verb.Text, out var definition))
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                $"El verbo '{action.Verb.Text}' no pertenece al catálogo de Fase 1.",
                action.Verb.Location,
                action.Verb.Span);
            return;
        }

        var receiverShape = VerbCatalog.ShapeOf(action.Receiver, symbols, routine);
        if (action.Verb.Text == "flowLoop")
        {
            if (!ValidateFlowLoopReceiver(action))
            {
                return;
            }
        }
        else if ((definition.Receivers & receiverShape) == 0)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                $"El verbo '{action.Verb.Text}' no se aplica a este receptor en Fase 1.",
                action.Verb.Location,
                action.Verb.Span);
            return;
        }

        if (action.Arguments.Count < definition.MinArguments
            || action.Arguments.Count > definition.MaxArguments)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidArgumentCount,
                $"El verbo '{action.Verb.Text}' espera {DescribeArguments(definition)} y recibió {action.Arguments.Count}.",
                action.Verb.Location,
                action.Span);
            return;
        }

        ValidateSpecialForms(action);
        ValidateAddressing(action.Receiver);
        ValidateConditionNames(action);
    }

    /// <summary>Verifica las banderas leídas por saltos condicionales y copias condicionales.</summary>
    public static void ValidateFlagReads(ActionStatementSyntax action, FlagTracker tracker)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(tracker);

        // ADC: 'plus frf.carry' lee CF explícitamente (FASM4012 si está indefinida).
        if (action.Verb.Text == "add"
            && action.Arguments.Count == 3
            && IsFrfMember(action.Arguments[2], "carry"))
        {
            tracker.RequireDefinedFlag(FlagSet.Carry, action.Arguments[2]);
            return;
        }

        if (action.Verb.Text is not ("flowJump" or "conditionalCopy"))
        {
            return;
        }

        foreach (var argument in action.Arguments)
        {
            if (argument is ConditionalExpressionSyntax conditional)
            {
                tracker.RequireDefined(conditional.Condition);
            }
        }
    }

    /// <summary>Obtiene el efecto de una instrucción sobre <c>frf</c>.</summary>
    public static FlagEffect EffectOf(ActionStatementSyntax action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (action.Verb.Text == "copy"
            && action.Arguments.Count == 1
            && action.Arguments[0] is DefaultValueSyntax)
        {
            return new FlagEffect(
                FlagSet.Carry | FlagSet.Overflow | FlagSet.Zero | FlagSet.Sign | FlagSet.Parity,
                FlagSet.Adjust);
        }

        if (!VerbCatalog.TryGet(action.Verb.Text, out var definition))
        {
            return FlagEffect.Preserve;
        }

        if (action.Verb.Text == "pop"
            && action.Receiver is IdentifierExpressionSyntax { Identifier.Text: "frf" })
        {
            return new FlagEffect(FlagSet.All, FlagSet.None);
        }

        return definition.Flags;
    }

    private void ValidateTestAction(ActionStatementSyntax action)
    {
        if (RegisterModel.TryResolve(action.Receiver, out var legacyReceiver) && legacyReceiver.IsGpr)
        {
            diagnostics.Error(
                DiagnosticIds.LegacyName,
                "Sintaxis retirada: 'test' no modifica el registro receptor, solo actualiza 'frf'. "
                + "Usa '(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(...)'.",
                action.Verb.Location,
                action.Span);
            return;
        }

        if (!IsCanonicalTestReceiver(action.Receiver))
        {
            Error(
                DiagnosticIds.InvalidVerb,
                "Receptor inválido para 'test': debe declarar exactamente '(frf.zero; frf.parity; frf.carry(0); frf.overflow(0))'.",
                action.Receiver);
            return;
        }

        if (action.Arguments.Count is < 1 or > 2)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                "Forma inválida en 'test': usa 'test(reg)' o 'test(value <reg> mask <reg|bit:N>)'.",
                action.Verb.Location,
                action.Span);
            return;
        }

        if (!RegisterModel.TryResolve(action.Arguments[0], out var value) || !value.IsGpr)
        {
            Error(DiagnosticIds.InvalidVerb, "'test' solo admite registros gpr como operando de valor.", action.Arguments[0]);
        }

        if (action.Arguments.Count == 2
            && !RegisterModel.TryResolve(action.Arguments[1], out var mask)
            && action.Arguments[1] is not MagnitudeSyntax { Unit.Magnitude: MagnitudeKind.Bit })
        {
            Error(DiagnosticIds.InvalidVerb, "La máscara de 'test' debe ser un registro del mismo ancho o una magnitud 'bit:N'.", action.Arguments[1]);
        }
        else if (action.Arguments.Count == 2
            && RegisterModel.TryResolve(action.Arguments[1], out var maskRegister)
            && !maskRegister.IsGpr)
        {
            Error(DiagnosticIds.InvalidVerb, "La máscara de 'test' debe ser un registro gpr.", action.Arguments[1]);
        }
    }

    /// <summary>
    /// Valida <c>compare</c> (Decisión 0046): la forma retirada
    /// <c>gprN.compare(...)</c> se diagnostica con <c>FASM3012</c> y la forma
    /// canónica exige la tupla exacta de <c>frf</c> con dos operandos
    /// <c>op1 with op2</c> (registros gpr de solo lectura).
    /// </summary>
    private void ValidateCompareAction(ActionStatementSyntax action)
    {
        if (RegisterModel.TryResolve(action.Receiver, out var legacyReceiver) && legacyReceiver.IsGpr)
        {
            diagnostics.Error(
                DiagnosticIds.LegacyName,
                "Uso legacy de 'compare': ningún gpr se modifica. "
                + "Usa '(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(op1 with op2)'.",
                action.Verb.Location,
                action.Span);
            return;
        }

        if (!IsCanonicalCompareReceiver(action.Receiver))
        {
            Error(
                DiagnosticIds.InvalidVerb,
                "Receptor inválido para 'compare': debe ser exactamente "
                + "'(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust)'.",
                action.Receiver);
            return;
        }

        if (action.Arguments.Count != 2)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                "'compare' requiere dos registros separados por 'with' (op1 with op2), que fija el orden de la resta op1 - op2. "
                + "Para comprobar si un registro vale cero usa '(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(gprN)'.",
                action.Verb.Location,
                action.Span);
            return;
        }

        if (!RegisterModel.TryResolve(action.Arguments[0], out var op1) || !op1.IsGpr)
        {
            Error(
                DiagnosticIds.InvalidVerb,
                "'compare' solo admite registros gpr como primer operando (sujeto de la comparación).",
                action.Arguments[0]);
        }

        if (!RegisterModel.TryResolve(action.Arguments[1], out var op2) || !op2.IsGpr)
        {
            Error(
                DiagnosticIds.InvalidVerb,
                "'compare' solo admite registros gpr como segundo operando (referencia de la comparación).",
                action.Arguments[1]);
        }
    }

    /// <summary>
    /// Valida <c>add</c> (Decisión 0047): un solo verbo para <c>ADD</c> y
    /// <c>ADC</c> con receptor físico canónico
    /// <c>(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust)</c>
    /// y operandos <c>(op1 plus op2 [plus frf.carry])</c>. Las formas retiradas
    /// <c>gprN.add(...)</c> y <c>gprN.addWithCarry(...)</c> diagnostican
    /// <c>FASM3012</c>.
    /// </summary>
    private void ValidateAddAction(ActionStatementSyntax action)
    {
        const string flags = "(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust)";

        if (action.Verb.Text == "addWithCarry"
            || RegisterModel.TryResolve(action.Receiver, out var legacyReceiver) && legacyReceiver.IsGpr)
        {
            diagnostics.Error(
                DiagnosticIds.LegacyName,
                "Sintaxis retirada: ningún 'add' ocurre sin mutar 'frf' y 'addWithCarry' ya no es un verbo separado. "
                + $"Usa '{flags}.add(dst plus fuente [plus frf.carry])'.",
                action.Verb.Location,
                action.Span);
            return;
        }

        if (!IsCanonicalAddReceiver(action.Receiver))
        {
            Error(
                DiagnosticIds.InvalidVerb,
                $"Receptor inválido para 'add': debe ser exactamente '{flags}' (sin tuplas parciales ni reordenadas).",
                action.Receiver);
            return;
        }

        var tuple = (EffectTupleSyntax)action.Receiver;
        if (!RegisterModel.TryResolve(tuple.Members[0], out var destination)
            || !destination.IsGpr
            || destination.View is RegisterView.Invalid or RegisterView.Member)
        {
            Error(
                DiagnosticIds.InvalidVerb,
                "El primer elemento de la tupla de 'add' debe ser un registro gpr destino válido.",
                tuple.Members[0]);
            return;
        }

        if (destination.Index == 4)
        {
            Error(
                DiagnosticIds.InvalidVerb,
                $"'{destination.Display}' (Stack / RSP) no se admite en 'add': operar sobre porciones de RSP "
                + "trunca los bits MSB o rompe la alineación de 16 bytes. "
                + "Usa 'Stack.reserve(byte:N)' / 'Stack.release(byte:N)'.",
                tuple.Members[0]);
            return;
        }

        if (action.Arguments.Count is < 2 or > 3)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                "'add' requiere 'add(op1 plus op2)' para ADD o 'add(op1 plus op2 plus frf.carry)' para ADC; "
                + "la palabra contextual 'plus' fija el orden de los operandos.",
                action.Verb.Location,
                action.Span);
            return;
        }

        var op1 = action.Arguments[0];
        if (!RegisterModel.TryResolve(op1, out var first)
            || !first.IsGpr
            || first.View is RegisterView.Invalid or RegisterView.Member
            || first.Index != destination.Index
            || first.View != destination.View)
        {
            Error(
                DiagnosticIds.InvalidVerb,
                $"En x64 el primer operando de 'add' debe coincidir exactamente con el destino '{destination.Display}' "
                + "de la tupla (sin MOV oculto).",
                op1);
            return;
        }

        var op2 = action.Arguments[1];
        if (op2 is MagnitudeSyntax magnitude)
        {
            if (magnitude.Unit.Magnitude != MagnitudeKind.Bit)
            {
                diagnostics.Error(
                    DiagnosticIds.ByteContextExpected,
                    "'add' no admite 'byte:N' (1 byte = 8 bit): usa 'bit:N' o 'símbolo.value.length'.",
                    magnitude.Unit.Location,
                    magnitude.Span);
            }
        }
        else if (op2 is DefaultValueSyntax)
        {
            if (action.Arguments.Count != 3)
            {
                Error(
                    DiagnosticIds.InvalidVerb,
                    "'defaultValue' solo es válido en ADC ('op1 plus defaultValue plus frf.carry') "
                    + "para emitir 'ADC r, 0'; sumar cero sin acarreo es un no-op (usa test(gprN) para comprobar cero).",
                    op2);
            }
        }
        else if (DataAccess.TryResolveMember(op2, symbols, out var access))
        {
            if (access.Member != DataSymbolMember.ValueLength)
            {
                Error(
                    DiagnosticIds.InvalidVerb,
                    "'.value', '.address' y las posiciones solo son válidos como fuente directa de 'copy'; "
                    + "en 'add' usa 'símbolo.value.length' como constante de compilación.",
                    op2);
            }
        }
        else if (!TryResolveGprOperand(op2, out _))
        {
            Error(
                DiagnosticIds.InvalidVerb,
                "'add' solo admite un registro gpr, 'bit:N', 'símbolo.value.length' o 'defaultValue' "
                + "(este último solo con 'plus frf.carry') como segundo operando.",
                op2);
        }

        if (action.Arguments.Count == 3 && !IsFrfMember(action.Arguments[2], "carry"))
        {
            Error(
                DiagnosticIds.InvalidVerb,
                "El tercer operando de 'add' debe ser exactamente 'frf.carry' en posición final "
                + "('op1 plus op2 plus frf.carry').",
                action.Arguments[2]);
        }
    }

    /// <summary>Resuelve un operando GPR, incluidos los alias de parámetro de rutina.</summary>
    private bool TryResolveGprOperand(ExpressionSyntax expression, out RegisterReference reference)
    {
        if (RegisterModel.TryResolve(expression, out reference)
            && reference.IsGpr
            && reference.View is not (RegisterView.Invalid or RegisterView.Member))
        {
            return true;
        }

        if (expression is IdentifierExpressionSyntax identifier)
        {
            var parameter = routine.Parameters.FirstOrDefault(
                candidate => candidate.Name == identifier.Identifier.Text);
            if (parameter is not null)
            {
                reference = new RegisterReference(
                    RegisterUnit.Gpr,
                    parameter.RegisterIndex,
                    RegisterView.Full,
                    null,
                    identifier.Identifier);
                return true;
            }
        }

        reference = default;
        return false;
    }

    private static bool IsCanonicalAddReceiver(ExpressionSyntax receiver) =>
        receiver is EffectTupleSyntax { Members.Count: 6 } tuple
        && RegisterModel.TryResolve(tuple.Members[0], out var destination)
        && destination.IsGpr
        && IsFrfMember(tuple.Members[1], "zero")
        && IsFrfMember(tuple.Members[2], "carry")
        && IsFrfMember(tuple.Members[3], "overflow")
        && IsFrfMember(tuple.Members[4], "parity")
        && IsFrfMember(tuple.Members[5], "adjust");

    private static bool IsCanonicalCompareReceiver(ExpressionSyntax receiver)
    {
        if (receiver is not EffectTupleSyntax { Members.Count: 5 } tuple)
        {
            return false;
        }

        return IsFrfMember(tuple.Members[0], "zero")
            && IsFrfMember(tuple.Members[1], "carry")
            && IsFrfMember(tuple.Members[2], "overflow")
            && IsFrfMember(tuple.Members[3], "parity")
            && IsFrfMember(tuple.Members[4], "adjust");
    }

    private static bool IsCanonicalTestReceiver(ExpressionSyntax receiver)
    {
        if (receiver is not EffectTupleSyntax { Members.Count: 4 } tuple)
        {
            return false;
        }

        return IsFrfMember(tuple.Members[0], "zero")
            && IsFrfMember(tuple.Members[1], "parity")
            && IsFrfConstant(tuple.Members[2], "carry", 0)
            && IsFrfConstant(tuple.Members[3], "overflow", 0);
    }

    private static bool IsFrfMember(ExpressionSyntax expression, string name) =>
        expression is MemberAccessSyntax
        {
            Receiver: IdentifierExpressionSyntax { Identifier.Text: "frf" },
        } member
        && member.Member.Text == name;

    private static bool IsFrfConstant(ExpressionSyntax expression, string name, long value) =>
        expression is MemberInvocationSyntax
        {
            Target: MemberAccessSyntax
            {
                Receiver: IdentifierExpressionSyntax { Identifier.Text: "frf" },
            } member,
            Arguments: [IntegerLiteralSyntax literal],
        }
        && member.Member.Text == name
        && literal.Value == value;

    private void ValidateSpecialForms(ActionStatementSyntax action)
    {
        var verb = action.Verb.Text;
        switch (verb)
        {
            case "push":
                if (VerbCatalog.ShapeOf(action.Arguments[0], symbols, routine)
                    is not (ReceiverShape.Register or ReceiverShape.Frf))
                {
                    Error(
                        DiagnosticIds.InvalidVerb,
                        "Stack.push solo admite un registro gpr o frf.",
                        action.Arguments[0]);
                }

                break;

            case "pop":
                if (VerbCatalog.ShapeOf(action.Arguments[0], symbols, routine) != ReceiverShape.Stack)
                {
                    Error(
                        DiagnosticIds.InvalidVerb,
                        "pop requiere Stack como argumento: 'gpr0.pop(Stack)'.",
                        action.Arguments[0]);
                }

                break;

            case "copy":
                if (VerbCatalog.ShapeOf(action.Receiver, symbols, routine) == ReceiverShape.Memory
                    && VerbCatalog.ShapeOf(action.Arguments[0], symbols, routine) == ReceiverShape.Memory)
                {
                    diagnostics.Error(
                        DiagnosticIds.MemoryToMemoryCopy,
                        "No existe copia directa memoria → memoria con '.copy'; usa un gpr intermedio o copyBlock.",
                        action.Verb.Location,
                        action.Span);
                }

                break;

            case "conditionalCopy":
                if (action.Arguments[0] is not ConditionalExpressionSyntax)
                {
                    Error(
                        DiagnosticIds.InvalidVerb,
                        "conditionalCopy requiere una fuente condicionada: 'gpr0.conditionalCopy(gpr1 if frf.equal)'.",
                        action.Arguments[0]);
                }

                break;

            case "flowJump":
                if (!IsValidFlowTarget(action.Arguments[0]))
                {
                    Error(
                        DiagnosticIds.InvalidVerb,
                        "flowJump solo admite una etiqueta, un registro de dirección o una forma condicionada.",
                        action.Arguments[0]);
                }

                break;

            case "flowLoop":
                if (action.Arguments[0] is not LabelReferenceSyntax)
                {
                    Error(
                        DiagnosticIds.InvalidVerb,
                        "flowLoop solo admite una etiqueta local: '(ipr; gpr1.decrement).flowLoop(@etiqueta)'.",
                        action.Arguments[0]);
                }

                break;

            case "multiply":
            case "divide":
                if (!IsPair(action.Receiver, high: 2, low: 0))
                {
                    Error(
                        DiagnosticIds.InvalidVerb,
                        $"'{verb}' exige el par de receptor (gpr2;gpr0).",
                        action.Receiver);
                }

                break;

            case "carry":
            case "interrupt":
            case "direction":
                if (action.Arguments[0] is not (IntegerLiteralSyntax or NotValueSyntax))
                {
                    Error(
                        DiagnosticIds.InvalidVerb,
                        $"frf.{verb} solo admite el estado 0, 1 o not.",
                        action.Arguments[0]);
                }

                break;

            default:
                break;
        }
    }

    private void ValidateAddressing(ExpressionSyntax receiver)
    {
        switch (receiver)
        {
            case MemoryOperandSyntax memory:
                ValidateAddress(memory.Address);
                break;

            case PortOperandSyntax port:
                ValidateAddressOperand(port.Address);
                break;

            case RegisterPairSyntax pair:
                ValidateAddressing(pair.High);
                ValidateAddressing(pair.Low);
                break;

            default:
                break;
        }
    }

    private void ValidateAddress(AddressExpressionSyntax address)
    {
        ValidateAddressOperand(address.Base);
        if (address.Index is { } index)
        {
            ValidateAddressOperand(index.Register);
        }
    }

    private void ValidateAddressOperand(ExpressionSyntax expression)
    {
        switch (expression)
        {
            case MemoryOperandSyntax memory:
                ValidateAddress(memory.Address);
                break;

            case PortOperandSyntax port:
                ValidateAddressOperand(port.Address);
                break;

            case ConditionalExpressionSyntax conditional:
                ValidateAddressOperand(conditional.Value);
                break;

            default:
                break;
        }
    }

    private void ValidateConditionNames(ActionStatementSyntax action)
    {
        if (action.Verb.Text is not ("flowJump" or "conditionalCopy"))
        {
            return;
        }

        foreach (var argument in action.Arguments)
        {
            if (argument is ConditionalExpressionSyntax conditional)
            {
                ValidateCondition(conditional.Condition);
            }
        }
    }

    private void ValidateCondition(ConditionSyntax condition)
    {
        switch (condition)
        {
            case FlagConditionSyntax { Flag: MemberAccessSyntax { Receiver: IdentifierExpressionSyntax { Identifier.Text: "frf" } } member }
                when !FlagCatalog.TryGetFlags(member.Member.Text, out _):
                diagnostics.Error(
                    DiagnosticIds.InvalidVerb,
                    $"'{member.Member.Text}' no es una bandera o alias válido de frf.",
                    member.Member.Location,
                    member.Member.Span);
                break;

            case NotConditionSyntax not:
                ValidateCondition(not.Operand);
                break;

            case BinaryConditionSyntax binary:
                ValidateCondition(binary.Left);
                ValidateCondition(binary.Right);
                break;

            default:
                break;
        }
    }

    private static bool IsValidFlowTarget(ExpressionSyntax expression) =>
        expression is LabelReferenceSyntax
        || (expression is ConditionalExpressionSyntax conditional && IsValidFlowTarget(conditional.Value))
        || (expression is IdentifierExpressionSyntax identifier
            && RegisterModel.TryResolveName(identifier.Identifier, out var register)
            && register.IsGpr);

    /// <summary>
    /// Valida el receptor de <c>flowLoop</c>: la tupla explícita de efectos
    /// <c>(ipr; gpr1.decrement)</c>, con contador <c>gpr1</c> completo.
    /// </summary>
    private bool ValidateFlowLoopReceiver(ActionStatementSyntax action)
    {
        if (action.Receiver is not RegisterPairSyntax pair)
        {
            Error(
                DiagnosticIds.InvalidVerb,
                "flowLoop exige la tupla de efectos '(ipr; gpr1.decrement).flowLoop(@etiqueta)'; "
                + "la forma antigua 'ipr.flowLoop(@etiqueta)' ya no es válida.",
                action.Receiver);
            return false;
        }

        if (pair.High is not IdentifierExpressionSyntax { Identifier.Text: "ipr" })
        {
            Error(
                DiagnosticIds.InvalidVerb,
                "El primer elemento de la tupla de flowLoop debe ser 'ipr': "
                + "'(ipr; gpr1.decrement).flowLoop(@etiqueta)'.",
                pair.High);
            return false;
        }

        if (pair.Low is not MemberAccessSyntax { Receiver: var counter, Member.Text: "decrement" }
            || !IsFullGpr(counter, 1))
        {
            Error(
                DiagnosticIds.InvalidVerb,
                "El segundo elemento de la tupla de flowLoop debe ser 'gpr1.decrement': "
                + "flowLoop solo realiza ese efecto sobre el contador completo gpr1 (64 bits).",
                pair.Low);
            return false;
        }

        return true;
    }

    private static bool IsPair(ExpressionSyntax expression, int high, int low) =>
        expression is RegisterPairSyntax pair
        && IsFullGpr(pair.High, high)
        && IsFullGpr(pair.Low, low);

    private static bool IsFullGpr(ExpressionSyntax expression, int index) =>
        RegisterModel.TryResolve(expression, out var register)
        && register.IsGpr
        && register.View == RegisterView.Full
        && register.Index == index;

    /// <summary>
    /// Detecta las formas retiradas de E/S por puertos (<c>port.X.copy(...)</c>,
    /// <c>gprN.copy(port.X)</c> y <c>Port[...]</c>): el validador de tipos las
    /// reporta con <c>FASM3012</c>/<c>FASM3026</c>, así que este validador no
    /// añade un segundo diagnóstico ni exige la forma de receptor actual.
    /// </summary>
    private static bool IsLegacyPortCopy(ActionStatementSyntax action) =>
        action.Verb.Text == "copy"
        && action.Arguments.Count == 1
        && (action.Receiver is NamedPortSyntax or PortOperandSyntax
            || action.Arguments[0] is NamedPortSyntax or PortOperandSyntax);

    private static Token? FindLegacyReceiver(ExpressionSyntax expression) => expression switch
    {
        IdentifierExpressionSyntax identifier
            when RegisterModel.TryGetLegacySuggestion(identifier.Identifier.Text, out _) => identifier.Identifier,
        RegisterSliceSyntax slice
            when RegisterModel.TryGetLegacySuggestion(slice.Register.Text, out _) => slice.Register,
        MemberAccessSyntax member => FindLegacyReceiver(member.Receiver),
        RegisterPairSyntax pair => FindLegacyReceiver(pair.High) ?? FindLegacyReceiver(pair.Low),
        _ => null,
    };

    private static string DescribeArguments(VerbDefinition definition) =>
        definition.MinArguments == definition.MaxArguments
            ? $"{definition.MinArguments} argumento(s)"
            : $"entre {definition.MinArguments} y {definition.MaxArguments} argumentos";

    private void Error(string id, string message, ExpressionSyntax expression)
    {
        var token = SyntaxTraversal.FirstToken(expression);
        diagnostics.Error(id, message, token?.Location, expression.Span);
    }
}


