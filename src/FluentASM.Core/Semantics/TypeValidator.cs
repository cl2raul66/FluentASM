using FluentASM.Core.Diagnostics;
using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;

namespace FluentASM.Core.Semantics;

/// <summary>
/// Valida el modelo físico ATM de Fase 1 dentro de <c>.execute(...)</c>:
/// magnitudes <c>bit</c>/<c>byte</c>, registros <c>gprN</c> y sus porciones,
/// nombres legacy prohibidos, acceso a memoria y política de literales.
/// </summary>
internal sealed class TypeValidator
{
    private static readonly string[] FlagVerbs =
    [
        "carry", "interrupt", "direction",
    ];

    private static readonly string[] BitMagnitudeVerbs =
    [
        "shiftLeft", "shiftRightLogical",
        "rotateLeft", "rotateRight", "testBit", "setBit", "clearBit", "toggleBit",
    ];

    private static readonly string[] ByteMagnitudeVerbs = ["reserve", "release"];

    private static readonly string[] SameWidthVerbs =
    [
        "exchange", "sub", "subWithBorrow",
        "and", "or", "xor", "compare", "test", "conditionalCopy",
    ];

    private readonly DiagnosticBag diagnostics;
    private readonly SymbolTable symbols;
    private readonly RoutineSymbol routine;

    /// <summary>Crea un validador ligado a la rutina que se está analizando.</summary>
    public TypeValidator(DiagnosticBag diagnostics, SymbolTable symbols, RoutineSymbol routine)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(routine);

        this.diagnostics = diagnostics;
        this.symbols = symbols;
        this.routine = routine;
    }

    /// <summary>Valida una acción fluida completa del cuerpo de la rutina.</summary>
    public void ValidateAction(ActionStatementSyntax action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (action.Verb.Text == "test")
        {
            ValidateTest(action);
            return;
        }

        if (action.Verb.Text == "compare")
        {
            ValidateCompare(action);
            return;
        }

        if (action.Verb.Text is "add" or "addWithCarry")
        {
            ValidateAdd(action);
            return;
        }

        ValidateLiteralPolicy(action);
        ValidateVerbName(action.Verb);
        if (action.Verb.Text == "loadAddress"
            || RegisterModel.TryGetLegacySuggestion(action.Verb.Text, out _))
        {
            return;
        }

        if (action.Verb.Text == "flowLoop" && action.Receiver is RegisterPairSyntax flowLoopPair)
        {
            ValidateReceiver(flowLoopPair.High);
            ValidateFlowLoopEffect(flowLoopPair.Low);
        }
        else
        {
            ValidateReceiver(action.Receiver);
        }

        ValidateMagnitudeContexts(action);

        // Un puerto del catálogo solo es fuente directa de 'copy' (carga de la
        // dirección en un gpr) y de la cláusula 'address' de port.outputIO/inputIO.
        bool isPortIo = IsPortIo(action);
        bool isCopySource = action.Verb.Text == "copy" && action.Arguments.Count == 1;
        for (var argumentIndex = 0; argumentIndex < action.Arguments.Count; argumentIndex++)
        {
            ValidateValue(
                action.Arguments[argumentIndex],
                allowCopySource: isPortIo ? argumentIndex == 0 : isCopySource);
        }

        ValidateHigh8Low8Conflict(action);
        ValidateIprCopy(action);
        ValidateSameWidthOperands(action);
        ValidateCopyOperands(action);
        ValidatePortCopy(action);
        ValidatePortIo(action);
        ValidateBitExtract(action);
    }

    private void ValidateTest(ActionStatementSyntax action)
    {
        ValidateLiteralPolicy(action);
        if (action.Arguments.Count is < 1 or > 2)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                "Forma inválida en 'test': usa 'test(reg)' o 'test(value <reg> mask <reg|bit:N>)'.",
                action.Verb.Location,
                action.Span);
            return;
        }

        ValidateValue(action.Arguments[0]);
        if (action.Arguments.Count == 2
            && action.Arguments[1] is not MagnitudeSyntax { Unit.Magnitude: MagnitudeKind.Bit })
        {
            ValidateValue(action.Arguments[1]);
        }

        if (!TryGetWidth(action.Arguments[0], out var valueBits))
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                "'test' solo admite registros gpr como operando de valor.",
                SyntaxTraversal.FirstToken(action.Arguments[0])?.Location,
                action.Arguments[0].Span);
            return;
        }

        if (action.Arguments.Count == 2)
        {
            var mask = action.Arguments[1];
            if (TryGetWidth(mask, out var maskBits))
            {
                if (valueBits != maskBits)
                {
                    diagnostics.Error(
                        DiagnosticIds.WidthMismatch,
                        $"Ancho incompatible en 'test': 'value' ({valueBits} bits) y 'mask' ({maskBits} bits) deben tener el mismo ancho.",
                        SyntaxTraversal.FirstToken(mask)?.Location,
                        mask.Span);
                }
            }
            else if (mask is MagnitudeSyntax { Unit.Magnitude: MagnitudeKind.Bit } magnitude)
            {
                var bitIndex = magnitude.Size.IntegerValue;
                var maxBit = valueBits == 64 ? 31 : valueBits - 1;
                if (bitIndex < 0 || bitIndex > maxBit)
                {
                    diagnostics.Error(
                        DiagnosticIds.InvalidMagnitude,
                        $"Índice de bit 'bit:{bitIndex}' fuera de rango para 'test' en {valueBits} bits (máximo 'bit:{maxBit}'). Para bits 32..63 en 64 bits usa 'testBit(bit:{bitIndex})' o una máscara en registro.",
                        magnitude.Size.Location,
                        magnitude.Span);
                }
            }
            else
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidVerb,
                    "La máscara de 'test' debe ser un registro del mismo ancho o una magnitud 'bit:N'.",
                    SyntaxTraversal.FirstToken(mask)?.Location,
                    mask.Span);
            }
        }

        ValidateHigh8Low8Conflict(action);
    }

    /// <summary>
    /// Valida los operandos de <c>compare</c> (Decisión 0046): ambos deben ser
    /// registros gpr del mismo ancho, sin mezclar <c>:8..15</c> con operandos
    /// que exigen prefijo REX, y sin leer miembros de <c>.data</c> fuera de
    /// <c>copy</c>. El número de argumentos y la forma del receptor los
    /// diagnostica el validador de verbos (<c>FASM3012</c>/<c>FASM4001</c>).
    /// </summary>
    private void ValidateCompare(ActionStatementSyntax action)
    {
        ValidateLiteralPolicy(action);
        if (action.Arguments.Count != 2)
        {
            return;
        }

        foreach (var operand in action.Arguments)
        {
            if (operand is MemberAccessSyntax
                && DataAccess.TryResolveMember(operand, symbols, out _))
            {
                var token = SyntaxTraversal.FirstToken(operand);
                diagnostics.Error(
                    DiagnosticIds.InvalidVerb,
                    "'.value', '.address' y las posiciones solo son válidos como fuente directa de 'copy'. "
                    + "Carga antes el valor en un gpr auxiliar (p. ej. gpr2.copy(limite.value)) y compara el registro.",
                    token?.Location,
                    operand.Span);
                continue;
            }

            ValidateValue(operand);
        }

        if (TryGetWidth(action.Arguments[0], out var op1Bits)
            && TryGetWidth(action.Arguments[1], out var op2Bits)
            && op1Bits != op2Bits)
        {
            diagnostics.Error(
                DiagnosticIds.WidthMismatch,
                $"Anchos incompatibles en 'compare': 'op1' ({op1Bits} bits) y 'op2' ({op2Bits} bits) "
                + "deben tener el mismo ancho (bit:8, bit:16, bit:32 o bit:64).",
                SyntaxTraversal.FirstToken(action.Arguments[1])?.Location,
                action.Arguments[1].Span);
        }

        ValidateHigh8Low8Conflict(action);
    }

    private static bool IsPortIo(ActionStatementSyntax action) =>
        action.Verb.Text is "outputIO" or "inputIO";

    /// <summary>Comprueba que un identificador no use un nombre legacy prohibido.</summary>
    public void ValidateIdentifierName(Token token)
    {
        ArgumentNullException.ThrowIfNull(token);

        if (RegisterModel.TryGetLegacySuggestion(token.Text, out var suggestion))
        {
            diagnostics.Error(
                DiagnosticIds.LegacyName,
                $"'{token.Text}' es un nombre legacy prohibido; usa '{suggestion}'.",
                token.Location,
                token.Span);
            return;
        }

        if (RegisterModel.TryGetGprIndex(token.Text, out var index) && index > 15)
        {
            diagnostics.Error(
                DiagnosticIds.GprIndexOutOfRange,
                $"El registro '{token.Text}' está fuera del rango gpr0–gpr15 de Fase 1.",
                token.Location,
                token.Span);
        }
    }

    private void ValidateVerbName(Token verb)
    {
        if (verb.Text == "loadAddress")
        {
            diagnostics.Error(
                DiagnosticIds.LegacyName,
                "El verbo 'loadAddress' está retirado; usa 'gprN.copy(símbolo.address)' para cargar la dirección de un símbolo de .data.",
                verb.Location,
                verb.Span);
            return;
        }

        if (RegisterModel.TryGetLegacySuggestion(verb.Text, out var suggestion))
        {
            diagnostics.Error(
                DiagnosticIds.LegacyName,
                $"'{verb.Text}' es un nombre legacy prohibido; usa '{suggestion}'.",
                verb.Location,
                verb.Span);
        }
    }

    private void ValidateReceiver(ExpressionSyntax receiver)
    {
        switch (receiver)
        {
            case IdentifierExpressionSyntax identifier:
                ValidateIdentifierName(identifier.Identifier);
                if (symbols.TryGetData(identifier.Identifier.Text, out var data))
                {
                    diagnostics.Error(
                        DiagnosticIds.InvalidDataMember,
                        $"El símbolo de datos '{data.Name}' no puede ser receptor; usa '{data.Name}.value' o '{data.Name}.address' como fuente directa de 'copy'.",
                        identifier.Identifier.Location,
                        identifier.Identifier.Span);
                }

                break;

            case MemberAccessSyntax member:
                ValidateReceiverMemberAccess(member);
                break;

            case RegisterSliceSyntax slice:
                if (symbols.TryGetData(slice.Register.Text, out var positioned))
                {
                    diagnostics.Error(
                        DiagnosticIds.InvalidDataMember,
                        $"La posición de '{positioned.Name}' no puede ser receptora; completa '.value' y úsala como fuente directa de 'copy'.",
                        slice.Register.Location,
                        slice.Span);
                }
                else
                {
                    ValidateRegisterSlice(slice);
                }

                break;

            case MemoryOperandSyntax memory:
                ReportRetiredBrackets(memory);
                break;

            case PortOperandSyntax port:
                ReportRetiredPortBrackets(port);
                break;

            case NamedPortSyntax port:
                ValidateNamedPort(port);
                break;

            case SizedAccessSyntax sized:
                diagnostics.Error(
                    DiagnosticIds.InvalidVerb,
                    "Una fuente dimensionada 'byte:N ...' solo puede usarse como argumento directo de 'copy'.",
                    sized.Capacity.Unit.Location,
                    sized.Span);
                break;

            case RegisterPairSyntax pair:
                ValidateReceiver(pair.High);
                ValidateReceiver(pair.Low);
                break;

            case EffectTupleSyntax tuple:
                foreach (var member in tuple.Members)
                {
                    ValidateReceiver(member);
                }

                break;

            case MagnitudeSyntax magnitude:
                RequireByte(magnitude, "la capacidad de un operando de memoria");
                break;

            default:
                break;
        }
    }

    /// <summary>
    /// Valida el segundo elemento de la tupla de <c>flowLoop</c>: el miembro
    /// <c>.decrement</c> sobre un <c>gpr</c> es una anotación de efecto, no una
    /// porción de registro; el validador de verbos comprueba que sea exactamente
    /// <c>gpr1.decrement</c>.
    /// </summary>
    private void ValidateFlowLoopEffect(ExpressionSyntax expression)
    {
        if (expression is MemberAccessSyntax { Receiver: IdentifierExpressionSyntax baseIdentifier }
            && TryGetGprIndexIncludingLegacy(baseIdentifier.Identifier.Text, out _))
        {
            ValidateIdentifierName(baseIdentifier.Identifier);
            return;
        }

        ValidateReceiver(expression);
    }

    private void ValidateValue(ExpressionSyntax value, bool allowCopySource = false)
    {
        switch (value)
        {
            case IdentifierExpressionSyntax identifier:
                ValidateIdentifierName(identifier.Identifier);
                if (symbols.TryGetData(identifier.Identifier.Text, out var data))
                {
                    diagnostics.Error(
                        DiagnosticIds.InvalidDataMember,
                        $"El símbolo de datos '{data.Name}' debe leerse con '{data.Name}.value' (o '.value.length'/'.address') como fuente directa de 'copy'.",
                        identifier.Identifier.Location,
                        identifier.Identifier.Span);
                    break;
                }

                ValidateValueIdentifier(identifier);
                break;

            case MemberAccessSyntax member:
                ValidateMemberAccess(member, allowCopySource);
                break;

            case RegisterSliceSyntax slice:
                if (symbols.TryGetData(slice.Register.Text, out var positioned))
                {
                    diagnostics.Error(
                        DiagnosticIds.InvalidDataMember,
                        $"La posición de '{positioned.Name}' requiere '.value' para leerse como fuente directa de 'copy'.",
                        slice.Register.Location,
                        slice.Span);
                }
                else
                {
                    ValidateRegisterSlice(slice);
                }

                break;

            case MemoryOperandSyntax memory:
                ReportRetiredBrackets(memory);
                break;

            case PortOperandSyntax port:
                ReportRetiredPortBrackets(port);
                break;

            case NamedPortSyntax port:
                ValidateNamedPort(port);
                if (!allowCopySource)
                {
                    diagnostics.Error(
                        DiagnosticIds.InvalidVerb,
                        $"El puerto 'port.{port.Name.Text}' solo se admite como fuente directa de 'copy' "
                        + "(carga de su dirección en un registro) o en la cláusula 'address' de "
                        + "port.outputIO/port.inputIO.",
                        port.PortKeyword.Location,
                        port.Span);
                }

                break;

            case SizedAccessSyntax sized:
                ValidateSizedAccess(sized, allowCopySource);
                break;

            case RegisterPairSyntax pair:
                ValidateValue(pair.High);
                ValidateValue(pair.Low);
                break;

            case MagnitudeSyntax magnitude:
                ValidateMagnitude(magnitude);
                break;

            case ConditionalExpressionSyntax conditional:
                ValidateValue(conditional.Value, allowCopySource);
                break;

            case LambdaExpressionSyntax:
            case IntegerLiteralSyntax:
            case StringLiteralSyntax:
            case DefaultValueSyntax:
            case NotValueSyntax:
            case LabelReferenceSyntax:
            case ErrorExpressionSyntax:
            default:
                break;
        }
    }

    private void ValidateMemberAccess(MemberAccessSyntax member, bool allowDataMember)
    {
        if (DataAccess.TryResolveMember(member, symbols, out var access))
        {
            switch (access.Member)
            {
                case DataSymbolMember.Address:
                    ValidateDataAddressMember(member, access, allowDataMember);
                    break;

                case DataSymbolMember.Value:
                    ValidateDataValueMember(member, access, allowDataMember);
                    break;

                case DataSymbolMember.ValueLength:
                    ValidateDataValueLengthMember(member, access, allowDataMember);
                    break;
            }

            return;
        }

        if (member.Member.Text == "length"
            && member.Receiver is MemberAccessSyntax innerMember
            && DataAccess.TryResolveMember(innerMember, symbols, out var innerAccess)
            && innerAccess.Member == DataSymbolMember.Value)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidDataMember,
                $"'.length' solo se admite como '{innerAccess.Symbol.Name}.value.length' (sin posición) y como fuente directa de 'copy'.",
                member.Member.Location,
                member.Member.Span);
            return;
        }

        if (member.Receiver is IdentifierExpressionSyntax baseIdentifier)
        {
            ValidateIdentifierName(baseIdentifier.Identifier);

            if (TryGetGprIndexIncludingLegacy(baseIdentifier.Identifier.Text, out var index))
            {
                ValidateGprDotMember(baseIdentifier.Identifier, index, member.Member);
                return;
            }

            var unit = baseIdentifier.Identifier.Text;
            if (unit is "frf" or "ipr")
            {
                return;
            }

            if (unit is "Stack" or "cpu")
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidRegisterView,
                    $"La unidad '{unit}' no admite la porción '.{member.Member.Text}'.",
                    member.Member.Location,
                    member.Member.Span);
                return;
            }

            if (symbols.TryGetData(baseIdentifier.Identifier.Text, out var data))
            {
                if (member.Member.Text == "length")
                {
                    diagnostics.Error(
                        DiagnosticIds.InvalidDataMember,
                        $"El miembro '.length' de '{data.Name}' se escribe ahora '{data.Name}.value.length' y solo es válido como fuente directa de 'copy'.",
                        member.Member.Location,
                        member.Member.Span);
                }
                else
                {
                    diagnostics.Error(
                        DiagnosticIds.InvalidDataMember,
                        $"El símbolo de datos '{data.Name}' solo admite '.value' como fuente de memoria y '.value.length' o '.address' como fuente directa de 'copy'.",
                        member.Member.Location,
                        member.Member.Span);
                }

                return;
            }

            if (routine.Parameters.Any(parameter => parameter.Name == baseIdentifier.Identifier.Text))
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidRegisterView,
                    $"'{baseIdentifier.Identifier.Text}' es un parámetro de registro gpr y no admite '.{member.Member.Text}'; usa su porción ':'.",
                    member.Member.Location,
                    member.Member.Span);
                return;
            }

            ValidateValueIdentifier(baseIdentifier);
            return;
        }

        if (member.Receiver is RegisterSliceSyntax slice
            && symbols.TryGetData(slice.Register.Text, out var positioned))
        {
            diagnostics.Error(
                DiagnosticIds.InvalidDataMember,
                $"La posición de '{positioned.Name}' solo admite '.value' como fuente directa de 'copy'.",
                member.Member.Location,
                member.Member.Span);
            return;
        }

        ValidateValue(member.Receiver, allowCopySource: false);
    }

    private void ValidateReceiverMemberAccess(MemberAccessSyntax member)
    {
        if (DataAccess.TryResolveMember(member, symbols, out var access))
        {
            if (access.Member == DataSymbolMember.Address)
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidVerb,
                    $"El miembro '.address' de '{access.Symbol.Name}' solo puede usarse como fuente directa de 'copy'.",
                    member.Member.Location,
                    member.Member.Span);
                return;
            }

            if (access.Member == DataSymbolMember.ValueLength)
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidVerb,
                    $"El miembro '.value.length' de '{access.Symbol.Name}' solo puede usarse como fuente directa de 'copy'.",
                    member.Member.Location,
                    member.Member.Span);
                return;
            }

            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                $"El contenido '.value' de '{access.Symbol.Name}' es una fuente de memoria y no puede ser receptor.",
                member.Member.Location,
                member.Member.Span);
            return;
        }

        ValidateMemberAccess(member, allowDataMember: false);
    }

    private void ValidateDataValueMember(
        MemberAccessSyntax member,
        DataMemberAccess access,
        bool allowDataMember)
    {
        if (!allowDataMember)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                $"El miembro '.value' de '{access.Symbol.Name}' solo puede usarse como fuente directa de 'copy'.",
                member.Member.Location,
                member.Member.Span);
            return;
        }

        if (!ValidateDataPosition(access, out var rangeBytes))
        {
            return;
        }

        if (!DataAccess.IsScalarBytes(rangeBytes))
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                $"La fuente '{access.Symbol.Name}' ocupa {rangeBytes} byte(s); 'copy' solo admite operandos de 1, 2, 4 u 8 bytes.",
                member.Member.Location,
                member.Member.Span);
        }
    }

    private void ValidateDataAddressMember(
        MemberAccessSyntax member,
        DataMemberAccess access,
        bool allowDataMember)
    {
        if (!allowDataMember)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                $"El miembro '.address' de '{access.Symbol.Name}' solo puede usarse como fuente directa de 'copy'.",
                member.Member.Location,
                member.Member.Span);
        }
    }

    private void ValidateDataValueLengthMember(
        MemberAccessSyntax member,
        DataMemberAccess access,
        bool allowDataMember)
    {
        if (!allowDataMember)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                $"El miembro '.value.length' de '{access.Symbol.Name}' solo puede usarse como fuente directa de 'copy'.",
                member.Member.Location,
                member.Member.Span);
        }
    }

    private bool ValidateDataPosition(DataMemberAccess access, out long rangeBytes)
    {
        rangeBytes = access.RangeBytes;
        if (!access.Positioned)
        {
            return true;
        }

        var data = access.Symbol;
        if (access.Start < 0 || access.Start >= data.ByteSize)
        {
            diagnostics.Error(
                DiagnosticIds.DataPositionOutOfRange,
                $"La posición {access.Start} está fuera de '{data.Name}' (capacidad byte:{data.ByteSize}: posiciones 0..{data.ByteSize - 1}).",
                access.PositionStart.Location,
                access.PositionStart.Span);
            return false;
        }

        if (access.PositionEnd is { } endToken)
        {
            var end = endToken.IntegerValue;
            if (end < access.Start)
            {
                diagnostics.Error(
                    DiagnosticIds.DataPositionOutOfRange,
                    $"El rango {access.Start}..{end} de '{data.Name}' está invertido.",
                    endToken.Location,
                    endToken.Span);
                return false;
            }

            if (end >= data.ByteSize)
            {
                diagnostics.Error(
                    DiagnosticIds.DataPositionOutOfRange,
                    $"El rango {access.Start}..{end} excede la capacidad byte:{data.ByteSize} de '{data.Name}' (última posición {data.ByteSize - 1}).",
                    endToken.Location,
                    endToken.Span);
                return false;
            }

            rangeBytes = end - access.Start + 1;
        }
        else
        {
            rangeBytes = 1;
        }

        return true;
    }

    private void ValidateSizedAccess(SizedAccessSyntax sized, bool allowCopySource)
    {
        if (!allowCopySource)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                "'byte:N ...' solo puede usarse como fuente directa de 'copy'.",
                sized.Capacity.Unit.Location,
                sized.Span);
            return;
        }

        if (!MagnitudeInfo.TryCreate(sized.Capacity, out var capacityInfo))
        {
            ValidateMagnitude(sized.Capacity);
            return;
        }

        if (!capacityInfo.IsByte)
        {
            RequireByte(sized.Capacity, "la fuente dimensionada de 'copy'");
            return;
        }

        if (!DataAccess.IsScalarBytes(capacityInfo.Bytes))
        {
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                "La fuente dimensionada debe declarar byte:1, byte:2, byte:4 o byte:8.",
                sized.Capacity.Unit.Location,
                sized.Capacity.Span);
            return;
        }

        if (DataAccess.TryResolveMember(sized.Source, symbols, out var access))
        {
            if (access.Member != DataSymbolMember.Value)
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidVerb,
                    "La fuente dimensionada 'byte:N' solo se aplica a un '.value' de .data.",
                    sized.Capacity.Unit.Location,
                    sized.Span);
                return;
            }

            if (!ValidateDataPosition(access, out _))
            {
                return;
            }

            var available = access.Symbol.ByteSize - access.Start;
            if (capacityInfo.Bytes > available)
            {
                var anchor = access.PositionStart;
                diagnostics.Error(
                    DiagnosticIds.DataPositionOutOfRange,
                    $"La lectura de {capacityInfo.Bytes} byte(s) desde '{access.Symbol.Name}' en la posición {access.Start} excede su capacidad byte:{access.Symbol.ByteSize}.",
                    anchor.Location,
                    access.Positioned ? anchor.Span : sized.Span);
            }

            return;
        }

        if (sized.Source is MemberAccessSyntax sourceMember)
        {
            ValidateMemberAccess(sourceMember, allowDataMember: false);
            return;
        }

        if (sized.Source is RegisterSliceSyntax sourceSlice)
        {
            if (symbols.TryGetData(sourceSlice.Register.Text, out var positioned))
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidDataMember,
                    $"La posición de '{positioned.Name}' debe completarse con '.value' dentro de 'byte:N'.",
                    sourceSlice.Register.Location,
                    sourceSlice.Span);
            }
            else
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidVerb,
                    "No se combine 'byte:N' con una porción ':' de registro.",
                    sourceSlice.Register.Location,
                    sourceSlice.Span);
            }

            return;
        }

        if (sized.Source is IdentifierExpressionSyntax identifier)
        {
            ValidateIdentifierName(identifier.Identifier);

            if (symbols.TryGetData(identifier.Identifier.Text, out var bareData))
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidDataMember,
                    $"El símbolo de datos '{bareData.Name}' requiere '.value' tras 'byte:N', por ejemplo 'byte:{capacityInfo.Size} {bareData.Name}:0.value'.",
                    identifier.Identifier.Location,
                    identifier.Identifier.Span);
                return;
            }

            if (TryGetGprIndexIncludingLegacy(identifier.Identifier.Text, out _)
                || routine.Parameters.Any(parameter => parameter.Name == identifier.Identifier.Text))
            {
                return;
            }

            ValidateValueIdentifier(identifier);
            return;
        }

        ValidateValue(sized.Source, allowCopySource: false);
    }

    private bool TryGetDataLength(ExpressionSyntax expression, out DataSymbol data) =>
        DataAccess.TryResolveLengthSource(expression, symbols, out data);

    private static bool DataLengthFitsBits(long bytes, long bits)
    {
        if (bits >= 64)
        {
            return true;
        }

        if (bits <= 0)
        {
            return false;
        }

        return (ulong)bytes <= (1UL << (int)bits) - 1;
    }

    /// <summary>
    /// Resuelve un índice de <c>gpr</c> aceptando tanto el nombre canónico
    /// <c>gprN</c> como un nombre legacy <c>GprN</c> (para diagnosticar además
    /// la porción escrita con la sintaxis antigua).
    /// </summary>
    private static bool TryGetGprIndexIncludingLegacy(string text, out int index)
    {
        if (RegisterModel.TryGetGprIndex(text, out index))
        {
            return true;
        }

        if (RegisterModel.TryGetLegacySuggestion(text, out var suggestion))
        {
            var canonicalBase = suggestion.Split(':', 2)[0];
            return RegisterModel.TryGetGprIndex(canonicalBase, out index);
        }

        index = -1;
        return false;
    }

    private void ValidateRegisterSlice(RegisterSliceSyntax slice)
    {
        ValidateIdentifierName(slice.Register);

        if (!TryGetGprIndexIncludingLegacy(slice.Register.Text, out var index))
        {
            diagnostics.Error(
                DiagnosticIds.InvalidRegisterView,
                $"La sintaxis ':' de porciones solo se aplica a registros gpr0–gpr15; "
                + $"'{slice.Register.Text}' no es un registro de propósito general.",
                slice.Start.Location,
                slice.Span);
            return;
        }

        if (index > 15)
        {
            return;
        }

        if (!RegisterModel.TryParseView(slice.Start.Text, slice.End?.Text, out var view))
        {
            var written = slice.End is null
                ? $":{slice.Start.Text}"
                : $":{slice.Start.Text}..{slice.End.Text}";
            diagnostics.Error(
                DiagnosticIds.InvalidRegisterView,
                $"'{written}' no es una porción válida de gpr{index}; usa :8, :16, :32, :64 "
                + "o :8..15 (este último solo en gpr0–gpr3).",
                slice.Start.Location,
                slice.Span);
            return;
        }

        if (view == RegisterView.High8 && index > 3)
        {
            diagnostics.Error(
                DiagnosticIds.High8NotAvailable,
                $"gpr{index}:8..15 no es accesible: la porción de bits 8–15 solo existe en gpr0–gpr3.",
                slice.Start.Location,
                slice.Span);
        }
    }

    private void ValidateGprDotMember(Token register, int index, Token viewToken)
    {
        if (index > 15)
        {
            return;
        }

        if (viewToken.Text is "value" or "address")
        {
            diagnostics.Error(
                DiagnosticIds.InvalidRegisterView,
                $"Un registro gpr no tiene '.{viewToken.Text}': '{register.Text}' ya representa su valor; usa ':' para porciones (:8, :16, :32, :64).",
                viewToken.Location,
                viewToken.Span);
            return;
        }

        var portion = viewToken.Text switch
        {
            "low32" => "32",
            "low16" => "16",
            "low8" => "8",
            "high8" => "8..15",
            _ => null,
        };

        var suggested = portion is null ? $"gpr{index}:32" : $"gpr{index}:{portion}";
        diagnostics.Error(
            DiagnosticIds.InvalidRegisterView,
            portion is null
                ? $"'.{viewToken.Text}' no es una porción válida de gpr{index}; usa ':' "
                  + "con :8, :16, :32, :64 o :8..15 (solo en gpr0–gpr3)."
                : $"'.{viewToken.Text}' es la sintaxis antigua de porción; escribe '{suggested}'.",
            viewToken.Location,
            viewToken.Span);
    }

    private void ValidateValueIdentifier(IdentifierExpressionSyntax identifier)
    {
        var name = identifier.Identifier.Text;
        if (IsKnownUserName(name))
        {
            return;
        }

        if (RegisterModel.TryResolveName(identifier.Identifier, out _))
        {
            return;
        }

        // ValidateIdentifierName ya emitió FASM3012 con la sugerencia al nombre
        // canónico; no se duplica como símbolo desconocido.
        if (RegisterModel.TryGetLegacySuggestion(name, out _))
        {
            return;
        }

        diagnostics.Error(
            DiagnosticIds.UnknownSymbol,
            $"El símbolo '{name}' no existe en el programa ni es un registro de Fase 1.",
            identifier.Identifier.Location,
            identifier.Identifier.Span);
    }

    private bool IsKnownUserName(string name) =>
        symbols.TryGetData(name, out _)
        || symbols.TryGetRoutine(name, out _)
        || routine.Parameters.Any(parameter => parameter.Name == name)
        || symbols.LabelExists(routine, name);

    private void ValidateNamedPort(NamedPortSyntax port)
    {
        if (!PortCatalog.TryGetAddress(port.Name.Text, out _))
        {
            diagnostics.Error(
                DiagnosticIds.UnknownSymbol,
                $"El puerto 'port.{port.Name.Text}' no existe en el catálogo de Fase 1; usa uno de: {PortCatalog.Names}.",
                port.Name.Location,
                port.Name.Span);
        }
    }

    private void ReportRetiredBrackets(MemoryOperandSyntax memory)
    {
        var anchor = memory.Capacity?.Unit ?? SyntaxTraversal.FirstToken(memory.Address.Base);
        diagnostics.Error(
            DiagnosticIds.RetiredBracketSyntax,
            "La sintaxis de corchetes '[...]' está retirada; usa '.value', '.value.length' o '.address' sobre un símbolo de .data, o una fuente dimensionada 'byte:N símbolo:pos.value'.",
            anchor?.Location,
            memory.Span);
    }

    private void ReportRetiredPortBrackets(PortOperandSyntax port)
    {
        diagnostics.Error(
            DiagnosticIds.RetiredBracketSyntax,
            "La sintaxis 'Port[...]' está retirada; usa un puerto con nombre del catálogo fijo, por ejemplo 'port.com1'.",
            port.PortKeyword.Location,
            port.Span);
    }

    private bool IsRegisterBase(ExpressionSyntax expression) =>
        RegisterModel.TryResolve(expression, out var reference) && reference.IsValid;

    private void ValidateAddress(AddressExpressionSyntax address)
    {
        ValidateValue(address.Base);

        if (address.Index is not { } index)
        {
            return;
        }

        ValidateValue(index.Register);

        if (RegisterModel.TryResolve(index.Register, out var indexRegister)
            && indexRegister.IsGpr
            && indexRegister.Index == 4)
        {
            var anchor = SyntaxTraversal.FirstToken(index.Register);
            diagnostics.Error(
                DiagnosticIds.Gpr4AsIndex,
                "gpr4 (RSP) no puede usarse como índice SIB; usa otro registro como índice.",
                anchor?.Location,
                index.Register.Span);
        }

        if (index.Scale is not { } scale)
        {
            return;
        }

        if (scale is not IntegerLiteralSyntax integer || integer.Value is not (1 or 2 or 4 or 8))
        {
            var anchor = SyntaxTraversal.FirstToken(scale);
            diagnostics.Error(
                DiagnosticIds.InvalidScale,
                "La escala de direccionamiento solo puede ser 1, 2, 4 u 8.",
                anchor?.Location,
                scale.Span);
        }
    }

    /// <summary>
    /// Valida <c>copy</c> con un puerto del catálogo (proposal-0038): las formas
    /// antiguas <c>port.X.copy(...)</c> (OUT) y <c>gpr0:N.copy(port.X)</c> (IN)
    /// están retiradas con <c>FASM3012</c>; la forma viva carga la dirección del
    /// puerto en un registro (<c>gpr2.copy(port.com1)</c>, <c>gpr2:16.copy(...)</c>)
    /// según el ancho físico del puerto.
    /// </summary>
    private void ValidatePortCopy(ActionStatementSyntax action)
    {
        if (action.Verb.Text != "copy" || action.Arguments.Count != 1)
        {
            return;
        }

        if (action.Receiver is NamedPortSyntax legacyOut)
        {
            // El puerto desconocido ya se reportó con FASM2013 al validar el
            // receptor; la forma retirada solo se sugiere para puertos reales.
            if (PortCatalog.TryGetAddress(legacyOut.Name.Text, out _))
            {
                diagnostics.Error(
                    DiagnosticIds.LegacyName,
                    $"La escritura a puertos con 'port.{legacyOut.Name.Text}.copy(...)' está retirada; "
                    + "usa 'port.outputIO(address <direccion> value gpr0:8|16|32)'.",
                    legacyOut.PortKeyword.Location,
                    legacyOut.Span);
            }

            return;
        }

        if (action.Receiver is PortOperandSyntax)
        {
            // 'Port[...]' ya se reportó como sintaxis retirada (FASM3026).
            return;
        }

        if (action.Arguments[0] is not NamedPortSyntax port)
        {
            return;
        }

        // Un puerto inexistente ya se reportó con FASM2013 al validar el argumento.
        if (!PortCatalog.TryGetEntry(port.Name.Text, out var entry))
        {
            return;
        }

        if (IsLegacyPortInReceiver(action.Receiver))
        {
            diagnostics.Error(
                DiagnosticIds.LegacyName,
                $"La lectura de puertos con 'gpr0:N.copy(port.{port.Name.Text})' está retirada; "
                + "usa 'port.inputIO(address <direccion> into gpr0:8|16|32)'.",
                SyntaxTraversal.FirstToken(action.Receiver)?.Location,
                action.Receiver.Span);
            return;
        }

        if (!RegisterModel.TryResolve(action.Receiver, out var reference)
            || !reference.IsGpr
            || reference.View is RegisterView.High8 or RegisterView.Invalid or RegisterView.Member)
        {
            var anchor = SyntaxTraversal.FirstToken(action.Receiver);
            diagnostics.Error(
                DiagnosticIds.InvalidVerb,
                $"El puerto 'port.{port.Name.Text}' solo se puede cargar en un registro gpr "
                + "(gprN, gprN:32, gprN:16 o gprN:8) con 'copy'; para leer o escribir el puerto "
                + "usa port.outputIO/port.inputIO.",
                anchor?.Location,
                action.Receiver.Span);
            return;
        }

        if (reference.View == RegisterView.Low8 && !entry.SupportsDirectAddress)
        {
            var anchor = SyntaxTraversal.FirstToken(action.Receiver);
            diagnostics.Error(
                DiagnosticIds.WidthMismatch,
                $"El puerto 'port.{port.Name.Text}' ({entry.AddressHex}) es de {entry.WidthDisplay} "
                + "y no cabe en una porción :8 sin truncar; usa gprN, gprN:16 o gprN:32 "
                + "como destino de la carga.",
                anchor?.Location,
                action.Receiver.Span);
        }
    }

    /// <summary>
    /// Reconoce el receptor de la lectura antigua por puerto: el acumulador
    /// <c>gpr0:8</c>, <c>gpr0:16</c> o <c>gpr0:32</c> destino de <c>copy(port.X)</c>.
    /// </summary>
    private static bool IsLegacyPortInReceiver(ExpressionSyntax receiver) =>
        RegisterModel.TryResolve(receiver, out var reference)
        && reference.IsGpr
        && reference.Index == 0
        && reference.View is RegisterView.Low8 or RegisterView.Low16 or RegisterView.Low32;

    /// <summary>
    /// Valida <c>port.outputIO(address &lt;direccion&gt; value &lt;dato&gt;)</c> y
    /// <c>port.inputIO(address &lt;direccion&gt; into &lt;dato&gt;)</c>: la dirección
    /// solo puede ser <c>gpr2:16</c> (DX) o un puerto de 1 byte del catálogo y el
    /// dato solo puede ser el acumulador <c>gpr0:8</c>, <c>gpr0:16</c> o <c>gpr0:32</c>
    /// (proposal-0038). Los literales ya los reporta la política de datos duros
    /// (<c>FASM2007</c>), así que no se duplica el diagnóstico.
    /// </summary>
    private void ValidatePortIo(ActionStatementSyntax action)
    {
        if (!IsPortIo(action))
        {
            return;
        }

        bool output = action.Verb.Text == "outputIO";
        string clause = output ? "value" : "into";

        if (action.Arguments.Count != 2)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidArgumentCount,
                $"{action.Verb.Text} espera dos operandos: 'address <direccion> {clause} <dato>'.",
                action.Verb.Location,
                action.Span);
            return;
        }

        ValidatePortIoAddress(action.Arguments[0], output);
        ValidatePortIoData(action.Arguments[1], output, clause);
    }

    private void ValidatePortIoAddress(ExpressionSyntax address, bool output)
    {
        if (address is IntegerLiteralSyntax or StringLiteralSyntax)
        {
            return;
        }

        if (address is NamedPortSyntax namedPort)
        {
            // La existencia del puerto ya la reporta ValidateValue al validar
            // el argumento; aquí solo se comprueba el ancho físico.
            if (PortCatalog.TryGetEntry(namedPort.Name.Text, out var entry)
                && !entry.SupportsDirectAddress)
            {
                diagnostics.Error(
                    DiagnosticIds.InvalidVerb,
                    $"El puerto 'port.{namedPort.Name.Text}' ({entry.AddressHex}) es de {entry.WidthDisplay} "
                    + $"y su dirección no cabe en el inmediato imm8 de {(output ? "OUT" : "IN")}; "
                    + $"cárgalo con 'gpr2.copy(port.{namedPort.Name.Text})' y usa 'address gpr2:16'.",
                    namedPort.PortKeyword.Location,
                    namedPort.Span);
            }

            return;
        }

        if (RegisterModel.TryResolve(address, out var reference)
            && reference.IsGpr
            && reference.Index == 2
            && reference.View == RegisterView.Low16)
        {
            return;
        }

        var anchor = SyntaxTraversal.FirstToken(address);
        diagnostics.Error(
            DiagnosticIds.InvalidVerb,
            reference.IsGpr
                ? $"La cláusula 'address' solo admite gpr2:16 (DX); se encontró {reference.Display}."
                : "La cláusula 'address' solo admite gpr2:16 (DX) o un puerto de 1 byte del catálogo "
                  + "(0x00–0xFF).",
            anchor?.Location,
            address.Span);
    }

    private void ValidatePortIoData(ExpressionSyntax data, bool output, string clause)
    {
        if (data is IntegerLiteralSyntax or StringLiteralSyntax)
        {
            return;
        }

        if (RegisterModel.TryResolve(data, out var reference)
            && reference.IsGpr
            && reference.Index == 0
            && reference.View is RegisterView.Low8 or RegisterView.Low16 or RegisterView.Low32)
        {
            return;
        }

        var anchor = SyntaxTraversal.FirstToken(data);
        diagnostics.Error(
            DiagnosticIds.InvalidVerb,
            $"La cláusula '{clause}' de {(output ? "outputIO" : "inputIO")} solo admite el acumulador "
            + "gpr0:8 (AL), gpr0:16 (AX) o gpr0:32 (EAX).",
            anchor?.Location,
            data.Span);
    }

    /// <summary>
    /// Valida los operandos de <c>add</c> (Decisión 0047): el inmediato
    /// <c>bit:N</c> o <c>símbolo.value.length</c> dentro del límite físico del
    /// destino, anchos iguales entre registros y conflicto <c>:8..15</c> + REX.
    /// La forma del receptor, el orden <c>plus</c> y el uso de
    /// <c>defaultValue</c> los diagnostica el validador de verbos
    /// (<c>FASM3012</c>/<c>FASM4001</c>).
    /// </summary>
    private void ValidateAdd(ActionStatementSyntax action)
    {
        ValidateLiteralPolicy(action);
        if (action.Verb.Text == "addWithCarry" || action.Arguments.Count < 2)
        {
            return;
        }

        int destinationBits = 64;
        if (action.Receiver is EffectTupleSyntax { Members.Count: 6 } tuple)
        {
            ValidateReceiver(tuple.Members[0]);
            foreach (var flag in tuple.Members.Skip(1))
            {
                ValidateReceiver(flag);
            }

            if (TryGetWidth(tuple.Members[0], out var width))
            {
                destinationBits = (int)width;
            }
        }

        var op2 = action.Arguments[1];
        bool isAdc = action.Arguments.Count == 3;

        if (op2 is MagnitudeSyntax magnitude)
        {
            // 'byte:N' ya se reporta con FASM3020 en el validador de verbos.
            ValidateMagnitude(magnitude);
            if (MagnitudeInfo.TryCreate(magnitude, out var info) && info.IsBit)
            {
                ValidateAddImmediateValue(info.Bits, destinationBits, isAdc, info.Display, magnitude);
            }
        }
        else if (DataAccess.TryResolveLengthSource(op2, symbols, out var lengthSymbol))
        {
            ValidateValue(op2, allowCopySource: true);
            ValidateAddImmediateValue(lengthSymbol.ByteSize, destinationBits, isAdc, lengthSymbol.ByteSize.ToString(), op2);
        }
        else
        {
            ValidateValue(op2);
            if (TryGetWidth(action.Arguments[0], out var op1Bits)
                && TryGetWidth(op2, out var op2Bits)
                && op1Bits != op2Bits)
            {
                diagnostics.Error(
                    DiagnosticIds.WidthMismatch,
                    $"Anchos incompatibles en 'add': 'op1' ({op1Bits} bits) y 'op2' ({op2Bits} bits) "
                    + "deben tener el mismo ancho.",
                    SyntaxTraversal.FirstToken(op2)?.Location,
                    op2.Span);
            }
        }

        ValidateHigh8Low8Conflict(action);
    }

    /// <summary>
    /// Comprueba el rango físico del inmediato de <c>ADD</c>/<c>ADC</c> según
    /// el ancho del destino: 8 bits admite hasta 255; 16 hasta 65 535; 32 hasta
    /// 4 294 967 295; y 64 bits hasta 2 147 483 647 (no existe
    /// <c>ADD/ADC r64, imm64</c> y el signo de <c>imm32</c> se extiende).
    /// El valor 0 solo es válido en <c>ADC</c> (<c>ADC r, 0</c>).
    /// </summary>
    private void ValidateAddImmediateValue(
        long value,
        int destinationBits,
        bool isAdc,
        string display,
        ExpressionSyntax expression)
    {
        long max = destinationBits switch
        {
            8 => 255,
            16 => 65_535,
            32 => 4_294_967_295,
            _ => 2_147_483_647,
        };

        if ((value == 0 && !isAdc) || value > max)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidMagnitude,
                $"El inmediato de 'add' en {destinationBits} bits debe estar entre "
                + $"{(isAdc ? "0" : "1")} y {max} (0 solo en ADC; no existe ADD/ADC r64, imm64); "
                + $"se encontró {display}.",
                SyntaxTraversal.FirstToken(expression)?.Location,
                expression.Span);
        }
    }

    /// <summary>
    /// Valida <c>destino.bitExtract&lt;bit:N&gt;(from origen control posicion)</c>:
    /// N ∈ {8, 16, 32} y los tres operandos son registros completos gpr0–gpr15.
    /// </summary>
    private void ValidateBitExtract(ActionStatementSyntax action)
    {
        if (action.Verb.Text != "bitExtract")
        {
            return;
        }

        if (action.Width is not { } width)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidMagnitude,
                "bitExtract exige su ancho entre '<' '>': "
                + "'destino.bitExtract<bit:N>(from origen control posicion)' con N en {8, 16, 32}.",
                action.Verb.Location,
                action.Verb.Span);
            return;
        }

        if (!MagnitudeInfo.TryCreate(width, out var extracted) || !extracted.IsBit
            || extracted.Bits is not (8 or 16 or 32))
        {
            diagnostics.Error(
                DiagnosticIds.InvalidMagnitude,
                $"El ancho de bitExtract debe ser bit:8, bit:16 o bit:32; "
                + $"se encontró {width.Unit.Text}:{width.Size.Text}.",
                width.Unit.Location,
                width.Span);
            return;
        }

        if (action.Arguments.Count != 2)
        {
            diagnostics.Error(
                DiagnosticIds.InvalidArgumentCount,
                "bitExtract espera dos operandos: 'from <origen> control <posicion>'.",
                action.Verb.Location,
                action.Span);
            return;
        }

        if (!TryGetFullGpr(action.Receiver, out _))
        {
            ReportBitExtractOperand(action.Receiver, "el destino");
            return;
        }

        if (!TryGetFullGpr(action.Arguments[0], out _))
        {
            ReportBitExtractOperand(action.Arguments[0], "el origen de 'from'");
            return;
        }

        if (!TryGetFullGpr(action.Arguments[1], out _))
        {
            ReportBitExtractOperand(action.Arguments[1], "la posición de 'control'");
        }
    }

    private static bool TryGetFullGpr(ExpressionSyntax expression, out int index)
    {
        if (RegisterModel.TryResolve(expression, out var reference)
            && reference.IsGpr
            && reference.View == RegisterView.Full)
        {
            index = reference.Index;
            return true;
        }

        index = -1;
        return false;
    }

    private void ReportBitExtractOperand(ExpressionSyntax expression, string role)
    {
        var anchor = SyntaxTraversal.FirstToken(expression);
        diagnostics.Error(
            DiagnosticIds.InvalidVerb,
            $"bitExtract exige {role} como registro completo gpr0–gpr15 (sin porción ':').",
            anchor?.Location,
            expression.Span);
    }

    private void ValidateMagnitude(MagnitudeSyntax magnitude)
    {
        if (!MagnitudeInfo.TryCreate(magnitude, out _))
        {
            diagnostics.Error(
                DiagnosticIds.InvalidMagnitude,
                $"La magnitud '{magnitude.Unit.Text}:{magnitude.Size.Text}' no es válida; el tamaño debe ser positivo.",
                magnitude.Unit.Location,
                magnitude.Span);
        }
    }

    private void ValidateMagnitudeContexts(ActionStatementSyntax action)
    {
        var verb = action.Verb.Text;

        if (action.Receiver is MemoryOperandSyntax { Capacity: { } receiverCapacity })
        {
            RequireByte(receiverCapacity, "la capacidad de un operando de memoria");
        }

        foreach (var argument in action.Arguments)
        {
            foreach (var expression in SyntaxTraversal.Descendants(argument))
            {
                switch (expression)
                {
                    case MemoryOperandSyntax { Capacity: { } capacity }:
                        RequireByte(capacity, "la capacidad de un operando de memoria");
                        break;

                    case MagnitudeSyntax magnitude when BitMagnitudeVerbs.Contains(verb, StringComparer.Ordinal):
                        RequireBit(magnitude, $"el operando de '{verb}'");
                        break;

                    case MagnitudeSyntax magnitude when ByteMagnitudeVerbs.Contains(verb, StringComparer.Ordinal):
                        RequireByte(magnitude, $"el operando de '{verb}'");
                        break;

                    default:
                        break;
                }
            }
        }
    }

    private void RequireBit(MagnitudeSyntax magnitude, string context)
    {
        ValidateMagnitude(magnitude);
        if (!MagnitudeInfo.TryCreate(magnitude, out var info) || info.IsBit)
        {
            return;
        }

        diagnostics.Error(
            DiagnosticIds.BitContextExpected,
            $"Se esperaba una cuenta en bit:N para {context} y se encontró {info.Display}.",
            magnitude.Unit.Location,
            magnitude.Span);
    }

    private void RequireByte(MagnitudeSyntax magnitude, string context)
    {
        ValidateMagnitude(magnitude);
        if (!MagnitudeInfo.TryCreate(magnitude, out var info) || info.IsByte)
        {
            return;
        }

        diagnostics.Error(
            DiagnosticIds.ByteContextExpected,
            $"Se esperaba una capacidad en byte:N para {context} y se encontró {info.Display}.",
            magnitude.Unit.Location,
            magnitude.Span);
    }

    private void ValidateHigh8Low8Conflict(ActionStatementSyntax action)
    {
        var references = new List<RegisterReference>();
        CollectRegisters(action.Receiver, references);
        foreach (var argument in action.Arguments)
        {
            CollectRegisters(argument, references);
        }

        var high8 = references.FirstOrDefault(reference => reference.View == RegisterView.High8);
        if (high8.Token is null)
        {
            return;
        }

        var conflicting = references.FirstOrDefault(
            reference => reference.View == RegisterView.Low8 && reference.Index is >= 4 and <= 7);
        if (conflicting.Token is null)
        {
            conflicting = references.FirstOrDefault(
                reference => reference.IsGpr && reference.Index is >= 8 and <= 15);
        }

        if (conflicting.Token is null)
        {
            return;
        }

        diagnostics.Error(
            DiagnosticIds.High8Low8Conflict,
            $"'{high8.Display}' y '{conflicting.Display}' no pueden coexistir en la misma instrucción: "
            + "gprN:8..15 exige ausencia de prefijo REX, incompatible con el otro operando.",
            conflicting.Token.Location,
            conflicting.Token.Span);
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

            case SizedAccessSyntax sized:
                CollectRegisters(sized.Source, references);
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

            case NamedPortSyntax:
            case LambdaExpressionSyntax:
                break;

            default:
                if (RegisterModel.TryResolve(expression, out var reference) && reference.IsValid)
                {
                    references.Add(reference);
                }

                break;
        }
    }

    private void ValidateIprCopy(ActionStatementSyntax action)
    {
        if (action.Verb.Text != "copy")
        {
            return;
        }

        if (action.Receiver is IdentifierExpressionSyntax receiver
            && receiver.Identifier.Text == "ipr")
        {
            ReportIprCopy(receiver.Identifier);
            return;
        }

        foreach (var argument in action.Arguments)
        {
            if (argument is IdentifierExpressionSyntax identifier
                && identifier.Identifier.Text == "ipr")
            {
                ReportIprCopy(identifier.Identifier);
            }
        }
    }

    private void ReportIprCopy(Token token)
    {
        diagnostics.Error(
            DiagnosticIds.IprDirectCopy,
            "ipr no se lee ni se escribe con '.copy'; usa 'gpr0.copy(ipr.current)' o los verbos ipr.flow*.",
            token.Location,
            token.Span);
    }

    private void ValidateSameWidthOperands(ActionStatementSyntax action)
    {
        if (!SameWidthVerbs.Contains(action.Verb.Text, StringComparer.Ordinal)
            || action.Arguments.Count != 1)
        {
            return;
        }

        if (!TryGetWidth(action.Receiver, out var receiverBits)
            || !TryGetWidth(action.Arguments[0], out var sourceBits))
        {
            return;
        }

        if (receiverBits == sourceBits)
        {
            return;
        }

        var anchor = SyntaxTraversal.FirstToken(action.Arguments[0]);
        diagnostics.Error(
            DiagnosticIds.WidthMismatch,
            $"El destino ocupa {receiverBits} bits y la fuente {sourceBits} bits; los anchos deben coincidir.",
            anchor?.Location,
            action.Arguments[0].Span);
    }

    private void ValidateCopyOperands(ActionStatementSyntax action)
    {
        if (action.Verb.Text != "copy" || action.Arguments.Count != 1)
        {
            return;
        }

        if (TryGetDataLength(action.Arguments[0], out var data))
        {
            if (TryGetWidth(action.Receiver, out var destinationBits)
                && !DataLengthFitsBits(data.ByteSize, destinationBits))
            {
                var argumentAnchor = SyntaxTraversal.FirstToken(action.Arguments[0]);
                diagnostics.Error(
                    DiagnosticIds.WidthMismatch,
                    $"El destino ocupa {destinationBits} bits y la capacidad declarada de '{data.Name}' es de "
                    + $"{data.ByteSize} byte(s); 'copy' no trunca y la constante '.value.length' debe caber.",
                    argumentAnchor?.Location,
                    action.Arguments[0].Span);
            }

            return;
        }

        if (!TryGetWidth(action.Receiver, out var receiverBits)
            || !TryGetWidth(action.Arguments[0], out var sourceBits))
        {
            return;
        }

        if (sourceBits <= receiverBits)
        {
            return;
        }

        var anchor = SyntaxTraversal.FirstToken(action.Arguments[0]);
        var message = action.Receiver is MemoryOperandSyntax
            ? $"La capacidad de memoria ocupa {receiverBits} bits y la fuente {sourceBits} bits; "
                + "'copy' no trunca y exige que la fuente quepa."
            : $"El destino ocupa {receiverBits} bits y la fuente {sourceBits} bits; "
                + $"'copy' no trunca: usa un destino de al menos {sourceBits} bits.";
        diagnostics.Error(
            DiagnosticIds.WidthMismatch,
            message,
            anchor?.Location,
            action.Arguments[0].Span);
    }

    private bool TryGetWidth(ExpressionSyntax expression, out long bits)
    {
        switch (expression)
        {
            case MemoryOperandSyntax { Capacity: { } capacity }:
                bits = MagnitudeInfo.TryCreate(capacity, out var capacityInfo) ? capacityInfo.Bits : 0;
                return bits > 0;

            case MemoryOperandSyntax { Address: { } address }:
                if (symbols.TryGetData(GetSimpleName(address.Base), out var symbol))
                {
                    bits = symbol.BitSize;
                    return true;
                }

                bits = 0;
                return false;

            case SizedAccessSyntax sized:
                if (MagnitudeInfo.TryCreate(sized.Capacity, out var sizedInfo)
                    && sizedInfo.IsByte
                    && sizedInfo.Bits > 0)
                {
                    bits = sizedInfo.Bits;
                    return true;
                }

                bits = 0;
                return false;

            case IdentifierExpressionSyntax identifier:
                if (RegisterModel.TryResolveName(identifier.Identifier, out var register))
                {
                    bits = register.Bits;
                    return true;
                }

                var parameter = routine.Parameters.FirstOrDefault(
                    candidate => candidate.Name == identifier.Identifier.Text);
                if (parameter is not null)
                {
                    bits = parameter.Magnitude.Bits;
                    return true;
                }

                bits = 0;
                return false;

            case RegisterSliceSyntax:
                if (RegisterModel.TryResolve(expression, out var slice)
                    && slice.View != RegisterView.Invalid)
                {
                    bits = slice.Bits;
                    return true;
                }

                bits = 0;
                return false;

            case MemberAccessSyntax:
                if (DataAccess.TryResolveMember(expression, symbols, out var dataAccess))
                {
                    switch (dataAccess.Member)
                    {
                        case DataSymbolMember.Value:
                            bits = dataAccess.RangeBytes * 8;
                            return bits > 0;

                        case DataSymbolMember.Address:
                            bits = 64;
                            return true;

                        default:
                            bits = 0;
                            return false;
                    }
                }

                if (RegisterModel.TryResolve(expression, out var member)
                    && member.View != RegisterView.Invalid)
                {
                    bits = member.Bits;
                    return true;
                }

                bits = 0;
                return false;

            case RegisterPairSyntax:
                bits = 128;
                return true;

            default:
                bits = 0;
                return false;
        }
    }

    private static string? GetSimpleName(ExpressionSyntax expression) =>
        expression is IdentifierExpressionSyntax identifier ? identifier.Identifier.Text : null;

    private void ValidateLiteralPolicy(ActionStatementSyntax action)
    {
        if (IsStructuralFlagState(action))
        {
            return;
        }

        CheckHardData(action.Receiver, structural: false);
        foreach (var argument in action.Arguments)
        {
            CheckHardData(argument, structural: false);
        }
    }

    private bool IsStructuralFlagState(ActionStatementSyntax action) =>
        action.Receiver is IdentifierExpressionSyntax { Identifier.Text: "frf" }
        && FlagVerbs.Contains(action.Verb.Text, StringComparer.Ordinal)
        && action.Arguments.Count == 1
        && action.Arguments[0] is IntegerLiteralSyntax { Value: 0 or 1 } or NotValueSyntax;

    private void CheckHardData(ExpressionSyntax expression, bool structural)
    {
        switch (expression)
        {
            case IntegerLiteralSyntax integer:
                if (!structural)
                {
                    ReportHardData(integer.Literal);
                }

                break;

            case StringLiteralSyntax text:
                ReportHardData(text.Literal);
                break;

            case MemberAccessSyntax member:
                CheckHardData(member.Receiver, structural: false);
                break;

            case SizedAccessSyntax sized:
                CheckHardData(sized.Source, structural: false);
                break;

            case MemoryOperandSyntax memory:
                CheckHardData(memory.Address.Base, structural: false);
                if (memory.Address.Index is { } index)
                {
                    CheckHardData(index.Register, structural: false);
                    if (index.Scale is { } scale)
                    {
                        CheckHardData(scale, structural: true);
                    }
                }

                break;

            case PortOperandSyntax port:
                CheckHardData(port.Address, structural: true);
                break;

            case NamedPortSyntax:
                break;

            case RegisterPairSyntax pair:
                CheckHardData(pair.High, structural: false);
                CheckHardData(pair.Low, structural: false);
                break;

            case ConditionalExpressionSyntax conditional:
                CheckHardData(conditional.Value, structural: false);
                break;

            case MagnitudeSyntax:
            case DefaultValueSyntax:
            case NotValueSyntax:
            case LabelReferenceSyntax:
            case LambdaExpressionSyntax:
            case ErrorExpressionSyntax:
            default:
                break;
        }
    }

    private void ReportHardData(Token token)
    {
        diagnostics.Error(
            DiagnosticIds.LiteralInExecute,
            $"No se permiten datos duros '{token.Text}' dentro de .execute(...); "
            + "declara el valor en .data(...) o usa defaultValue.",
            token.Location,
            token.Span);
    }
}
