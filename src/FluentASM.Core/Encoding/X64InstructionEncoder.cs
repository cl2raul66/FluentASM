using FluentASM.Core.Diagnostics;
using FluentASM.Core.Semantics;
using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;

namespace FluentASM.Core.Encoding;

/// <summary>
/// Registro x64 codificable: número físico (0–15), tamaño en bytes de la porción
/// y marca de acceso a los registros altos de 8 bits (<c>AH</c>–<c>BH</c>).
/// </summary>
internal readonly record struct X64Register(int Number, int Size, bool High8 = false)
{
    /// <summary>Campo de 3 bits del registro dentro de ModR/M o SIB.</summary>
    public int Code => High8 ? Number + 4 : Number & 7;

    /// <summary>Bit de extensión REX (R/X/B) del registro.</summary>
    public int Extension => High8 ? 0 : Number >> 3;

    /// <summary>Indica si la porción de 8 bits exige prefijo REX (<c>gpr4</c>–<c>gpr7</c>).</summary>
    public bool RequiresRex => !High8 && Size == 1 && Number is >= 4 and <= 7;

    /// <summary>Convierte una referencia semántica a un registro codificable.</summary>
    public static bool TryCreate(RegisterReference reference, out X64Register register)
    {
        var size = reference.View switch
        {
            RegisterView.Full => 8,
            RegisterView.Low32 => 4,
            RegisterView.Low16 => 2,
            RegisterView.Low8 => 1,
            RegisterView.High8 => 1,
            _ => 0,
        };

        if (!reference.IsGpr
            || reference.Index is < 0 or > 15
            || size == 0
            || (reference.View == RegisterView.High8 && reference.Index > 3))
        {
            register = default;
            return false;
        }

        register = new X64Register(reference.Index, size, reference.View == RegisterView.High8);
        return true;
    }
}

/// <summary>Dirección efectiva ya resuelta para una instrucción.</summary>
/// <param name="RipRelative">Indica direccionamiento <c>[rip+disp32]</c>.</param>
/// <param name="Symbol">Símbolo de <c>.data</c> cuando la dirección es RIP-relativa.</param>
/// <param name="Base">Registro base, si existe.</param>
/// <param name="Index">Registro índice, si existe.</param>
/// <param name="Scale">Escala del índice (1, 2, 4 u 8).</param>
/// <param name="Displacement">Desplazamiento sumado.</param>
internal readonly record struct X64Address(
    bool RipRelative,
    string? Symbol,
    X64Register? Base,
    X64Register? Index,
    int Scale,
    long Displacement);

/// <summary>Operando <c>r/m</c> resuelto: registro o memoria.</summary>
internal readonly record struct X64RmOperand(X64Register? Register, X64Address? Memory);

/// <summary>Estado de las banderas aritméticas para resolver condiciones.</summary>
internal readonly record struct X64FlagState(
    bool Carry,
    bool Parity,
    bool Zero,
    bool Sign,
    bool Overflow);

/// <summary>
/// Codificador determinista de instrucciones x64 para el Catálogo Mínimo
/// Viable de Fase 1 (<c>FLUENT_SYNTAX_X64.md</c> §5).
/// </summary>
/// <remarks>
/// El codificador no conoce todavía los offsets definitivos: los saltos y las
/// referencias RIP-relativas se emiten como <see cref="InstructionFixup"/> que
/// el layout resuelve después. Cada acción puede producir varias instrucciones
/// máquina (por ejemplo <c>copyBlock</c> genera <c>MOV ECX</c> + <c>REP MOVSB</c>).
/// </remarks>
internal sealed class X64InstructionEncoder
{
    private readonly SymbolTable symbols;
    private readonly DiagnosticBag diagnostics;

    /// <summary>Crea un codificador que reporta problemas en la bolsa indicada.</summary>
    public X64InstructionEncoder(SymbolTable symbols, DiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(diagnostics);

        this.symbols = symbols;
        this.diagnostics = diagnostics;
    }

    /// <summary>Codifica una acción completa del cuerpo de una rutina.</summary>
    /// <param name="action">Acción del AST.</param>
    /// <param name="routine">Rutina que la contiene (parámetros y etiquetas).</param>
    /// <param name="forceNearBranch">Fuerza la forma cercana de los saltos relajables.</param>
    public IReadOnlyList<EncodedInstruction> Encode(
        ActionStatementSyntax action,
        EncodingRoutine routine,
        bool forceNearBranch)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(routine);

        return new ActionEncoder(this, action, routine, forceNearBranch).Encode();
    }

    private bool TryGetDataSymbol(string? name, out DataSymbol symbol) =>
        symbols.TryGetData(name, out symbol);

    private static string FlagName(int code) => code switch
    {
        0 => "o",
        1 => "no",
        2 => "b",
        3 => "ae",
        4 => "e",
        5 => "ne",
        6 => "be",
        7 => "a",
        8 => "s",
        9 => "ns",
        10 => "p",
        11 => "np",
        12 => "l",
        13 => "ge",
        14 => "le",
        _ => "g",
    };

    /// <summary>Codifica una única acción y acumula sus instrucciones máquina.</summary>
    private sealed class ActionEncoder
    {
        private readonly X64InstructionEncoder host;
        private readonly ActionStatementSyntax action;
        private readonly EncodingRoutine routine;
        private readonly bool forceNearBranch;
        private readonly List<EncodedInstruction> output = [];

        public ActionEncoder(
            X64InstructionEncoder host,
            ActionStatementSyntax action,
            EncodingRoutine routine,
            bool forceNearBranch)
        {
            this.host = host;
            this.action = action;
            this.routine = routine;
            this.forceNearBranch = forceNearBranch;
        }

        public IReadOnlyList<EncodedInstruction> Encode()
        {
            switch (action.Verb.Text)
            {
                case "copy":
                    EncodeCopy();
                    break;

                case "exchange":
                    EncodeExchange();
                    break;

                case "conditionalCopy":
                    EncodeConditionalCopy();
                    break;

                case "copyBlock":
                    EncodeBlock(fill: false);
                    break;

                case "fillBlock":
                    EncodeBlock(fill: true);
                    break;

                case "add":
                    EncodeAdd();
                    break;

                case "sub":
                    EncodeBinary(0x29, 0x2B, "sub");
                    break;

                case "subWithBorrow":
                    EncodeBinary(0x19, 0x1B, "sbb");
                    break;

                case "compare":
                    EncodeCompare();
                    break;

                case "and":
                    EncodeBinary(0x21, 0x23, "and");
                    break;

                case "or":
                    EncodeBinary(0x09, 0x0B, "or");
                    break;

                case "xor":
                    EncodeBinary(0x31, 0x33, "xor");
                    break;

                case "test":
                    EncodeTest();
                    break;

                case "increment":
                    EncodeUnary(0xFF, 0, "inc");
                    break;

                case "decrement":
                    EncodeUnary(0xFF, 1, "dec");
                    break;

                case "negate":
                    EncodeUnary(0xF7, 3, "neg");
                    break;

                case "not":
                    EncodeUnary(0xF7, 2, "not");
                    break;

                case "multiply":
                    EncodeImplicitProduct(0xF7, 4, "mul");
                    break;

                case "divide":
                    EncodeImplicitProduct(0xF7, 6, "div");
                    break;

                case "shiftLeft":
                    EncodeShift(4, "shl");
                    break;

                case "shiftRightLogical":
                    EncodeShift(5, "shr");
                    break;

                case "rotateLeft":
                    EncodeShift(0, "rol");
                    break;

                case "rotateRight":
                    EncodeShift(1, "ror");
                    break;

                case "testBit":
                    EncodeBitOperation(4, "bt");
                    break;

                case "setBit":
                    EncodeBitOperation(5, "bts");
                    break;

                case "clearBit":
                    EncodeBitOperation(6, "btr");
                    break;

                case "toggleBit":
                    EncodeBitOperation(7, "btc");
                    break;

                case "bitExtract":
                    EncodeBitExtract();
                    break;

                case "push":
                    EncodePush();
                    break;

                case "pop":
                    EncodePop();
                    break;

                case "reserve":
                    EncodeStackAdjust(subtract: true);
                    break;

                case "release":
                    EncodeStackAdjust(subtract: false);
                    break;

                case "carry":
                    EncodeFlagState("stc", 0xF9, "clc", 0xF8, "cmc", 0xF5);
                    break;

                case "direction":
                    EncodeFlagState("std", 0xFD, "cld", 0xFC, null, 0);
                    break;

                case "interrupt":
                    EncodeFlagState("sti", 0xFB, "cli", 0xFA, null, 0);
                    break;

                case "flowJump":
                    EncodeFlowJump();
                    break;

                case "flowCall":
                    EncodeFlowCall();
                    break;

                case "flowStackJump":
                    AddSimple([0xC3], "ret");
                    break;

                case "flowLoop":
                    EncodeFlowLoop();
                    break;

                case "noOperation":
                    AddSimple([0x90], "nop");
                    break;

                case "pause":
                    AddSimple([0xF3, 0x90], "pause");
                    break;

                case "halt":
                    AddSimple([0xF4], "hlt");
                    break;

                case "outputIO":
                case "inputIO":
                    EncodePortIo();
                    break;

                default:
                    Report(
                        DiagnosticIds.InvalidVerb,
                        $"No hay codificación x64 para el verbo '{action.Verb.Text}'.");
                    break;
            }

            return output;
        }

        // ───────────────────────── Transferencia y memoria ─────────────────────────

        private void EncodeCopy()
        {
            if (action.Arguments.Count != 1)
            {
                Report(DiagnosticIds.InvalidArgumentCount, "'copy' espera exactamente un argumento.");
                return;
            }

            var argument = action.Arguments[0];

            if (argument is DefaultValueSyntax)
            {
                EncodeCopyDefault();
                return;
            }

            if (action.Receiver is NamedPortSyntax legacyPort)
            {
                // Forma retirada (FASM3012 en el validador semántico); el
                // codificador sólo llega aquí con código válido.
                Report(
                    DiagnosticIds.InvalidVerb,
                    $"La escritura a puertos con 'port.{legacyPort.Name.Text}.copy(...)' está retirada; "
                    + "usa 'port.outputIO(address <direccion> value gpr0:8|16|32)'.");
                return;
            }

            if (argument is NamedPortSyntax outPort)
            {
                EncodeCopyPortAddress(outPort);
                return;
            }

            if (argument is MemberAccessSyntax
                {
                    Receiver: IdentifierExpressionSyntax { Identifier.Text: "ipr" },
                    Member.Text: "current",
                })
            {
                EncodeLoadCurrentIp();
                return;
            }

            if (TryGetDataLength(argument, out var dataLength))
            {
                EncodeCopyDataLength(dataLength);
                return;
            }

            if (DataAccess.TryResolveAddressSource(argument, host.symbols, out var addressSymbol))
            {
                EncodeCopyAddress(addressSymbol);
                return;
            }

            if (TryResolveRegister(action.Receiver, out _, out var destination))
            {
                X64RmOperand source;
                int sourceSize;
                long? dataSourceBits = null;

                if (TryGetDataValueSource(argument, out var dataAddress, out var dataSize, out var dataBits))
                {
                    source = new X64RmOperand(null, dataAddress);
                    sourceSize = dataSize;
                    dataSourceBits = dataBits;
                }
                else
                {
                    if (!TryMakeRmOperand(argument, out source)
                        || source.Memory is null && source.Register is null)
                    {
                        Report(DiagnosticIds.InvalidVerb, "'copy' requiere un registro o un operando de memoria como fuente.");
                        return;
                    }

                    sourceSize = source.Register?.Size
                        ?? (argument is MemoryOperandSyntax sourceMemory
                            ? OperandSize(sourceMemory, destination.Size)
                            : destination.Size);
                }

                var destinationSize = destination.Size;

                if (dataSourceBits is { } dataBitsValue
                    && dataBitsValue > destinationSize * 8L)
                {
                    ReportWidthMismatch(destinationSize * 8L, dataBitsValue, memoryDestination: false);
                    return;
                }

                if (argument is MemoryOperandSyntax memorySource
                    && MemoryWidthBits(memorySource) is { } sourceBits
                    && sourceBits > destinationSize * 8L)
                {
                    ReportWidthMismatch(destinationSize * 8L, sourceBits, memoryDestination: false);
                    return;
                }

                if (sourceSize > destinationSize)
                {
                    Report(DiagnosticIds.WidthMismatch, "'copy' no trunca: la fuente es más ancha que el registro destino.");
                    return;
                }

                if (sourceSize < destinationSize)
                {
                    EncodeCopyExtension(argument, destination, source, sourceSize, destinationSize);
                    return;
                }

                var instruction = EmitRm(
                    [sourceSize == 1 ? (byte)0x8A : (byte)0x8B],
                    sourceSize,
                    w: sourceSize == 8,
                    destination,
                    source,
                    $"mov {Describe(action.Receiver)}, {Describe(argument)}");
                output.Add(instruction);
                return;
            }

            if (action.Receiver is MemoryOperandSyntax memory
                && TryResolveRegister(argument, out _, out var sourceRegister))
            {
                var address = ResolveAddress(memory);
                if (address is null)
                {
                    return;
                }

                if (MemoryWidthBits(memory) is { } capacityBits && sourceRegister.Size * 8L > capacityBits)
                {
                    ReportWidthMismatch(capacityBits, sourceRegister.Size * 8L, memoryDestination: true);
                    return;
                }

                var size = sourceRegister.Size;
                var instruction = EmitRm(
                    [ByteOpcode(0x89, size)],
                    size,
                    w: size == 8,
                    sourceRegister,
                    new X64RmOperand(null, address),
                    $"mov {Describe(action.Receiver)}, {Describe(argument)}");
                output.Add(instruction);
                return;
            }

            Report(
                DiagnosticIds.InvalidVerb,
                "'copy' no admite esta combinación de operandos en Fase 1.");
        }

        private void EncodeCopyDefault()
        {
            if (!TryResolveRegister(action.Receiver, out _, out var destination))
            {
                Report(DiagnosticIds.InvalidVerb, "'copy(defaultValue)' exige un registro destino.");
                return;
            }

            var zero = new X64Register(destination.Number, 4);
            var text = $"xor {RegisterText(zero)}, {RegisterText(zero)}";
            output.Add(EmitRm([0x31], 4, w: false, zero, new X64RmOperand(zero, null), text));
        }

        private bool TryGetDataLength(ExpressionSyntax expression, out DataSymbol data) =>
            DataAccess.TryResolveLengthSource(expression, host.symbols, out data);

        private bool TryGetDataValueSource(
            ExpressionSyntax expression,
            out X64Address address,
            out int size,
            out long widthBits)
        {
            address = default;
            size = 0;
            widthBits = 0;

            if (!DataAccess.TryResolveValueSource(expression, host.symbols, out var source))
            {
                return false;
            }

            if (!DataAccess.IsScalarBytes(source.SizeBytes))
            {
                return false;
            }

            address = new X64Address(
                RipRelative: true,
                Symbol: source.Symbol.Name,
                Base: null,
                Index: null,
                Scale: 1,
                Displacement: source.Start);
            size = (int)source.SizeBytes;
            widthBits = source.SizeBytes * 8;
            return true;
        }

        private void EncodeCopyDataLength(DataSymbol data)
        {
            var value = data.ByteSize;

            if (TryResolveRegister(action.Receiver, out _, out var destination))
            {
                if (!FitsImmediate(value, destination.Size))
                {
                    ReportWidthMismatch(
                        destination.Size * 8L,
                        RequiredBits(value),
                        memoryDestination: false,
                        constantLengthOf: data.Name);
                    return;
                }

                EmitMoveImmediate(destination, value, $"mov {Describe(action.Receiver)}, 0x{value:X}");
                return;
            }

            if (action.Receiver is MemoryOperandSyntax memory)
            {
                var address = ResolveAddress(memory);
                if (address is null)
                {
                    return;
                }

                var widthBits = MemoryWidthBits(memory);
                if (widthBits is null || widthBits <= 0 || widthBits % 8 != 0)
                {
                    Report(
                        DiagnosticIds.InvalidVerb,
                        "'copy' de '.value.length' exige un destino de memoria con capacidad escalar byte:1, byte:2, byte:4 o byte:8.");
                    return;
                }

                var size = (int)(widthBits.Value / 8);
                if (!DataAccess.IsScalarBytes(size))
                {
                    Report(
                        DiagnosticIds.InvalidVerb,
                        "'copy' de '.value.length' exige un destino de memoria con capacidad escalar byte:1, byte:2, byte:4 o byte:8.");
                    return;
                }

                if (!FitsImmediate(value, size))
                {
                    ReportWidthMismatch(
                        widthBits.Value,
                        RequiredBits(value),
                        memoryDestination: true,
                        constantLengthOf: data.Name);
                    return;
                }

                if (size == 8 && value > int.MaxValue)
                {
                    Report(
                        DiagnosticIds.InvalidVerb,
                        $"La constante '{data.Name}.value.length' ({value}) no cabe en la forma inmediata x64 de 32 bits con extensión de signo para memoria; usa un registro intermedio.");
                    return;
                }

                EmitMoveImmediateToMemory(address.Value, size, value, $"mov {Describe(action.Receiver)}, 0x{value:X}");
                return;
            }

            Report(
                DiagnosticIds.InvalidVerb,
                "'copy' de '.value.length' exige un registro o una memoria escalar como destino.");
        }

        private void EmitMoveImmediate(X64Register destination, long value, string text)
        {
            var builder = new InstructionBuilder();
            var rexBase = (byte)(0x40 | (destination.Extension & 1));

            switch (destination.Size)
            {
                case 8:
                    if (value is >= 0 and <= int.MaxValue)
                    {
                        builder.Add((byte)(rexBase | 0x08));
                        builder.Add(0xC7);
                        builder.Add((byte)(0xC0 | destination.Code));
                        builder.AddImmediate(value, 4);
                    }
                    else
                    {
                        builder.Add((byte)(rexBase | 0x08));
                        builder.Add((byte)(0xB8 + destination.Code));
                        builder.AddImmediate(value, 8);
                    }

                    break;

                case 4:
                    if (destination.Extension != 0)
                    {
                        builder.Add(rexBase);
                    }

                    builder.Add((byte)(0xB8 + destination.Code));
                    builder.AddImmediate(value, 4);
                    break;

                case 2:
                    builder.Add(0x66);
                    if (destination.Extension != 0)
                    {
                        builder.Add(rexBase);
                    }

                    builder.Add((byte)(0xB8 + destination.Code));
                    builder.AddImmediate(value, 2);
                    break;

                case 1:
                    if (!destination.High8 && (destination.RequiresRex || destination.Extension != 0))
                    {
                        builder.Add(rexBase);
                    }

                    builder.Add((byte)(0xB0 + destination.Code));
                    builder.AddImmediate(value, 1);
                    break;

                default:
                    Report(DiagnosticIds.InvalidVerb, "El registro destino no admite carga inmediata en Fase 1.");
                    return;
            }

            output.Add(builder.Build(text));
        }

        private void EmitMoveImmediateToMemory(X64Address address, int size, long value, string text)
        {
            var builder = new InstructionBuilder();
            WriteOperandSize(builder, size);
            WriteRex(builder, w: size == 8, null, 0, address, null);
            builder.Add(size == 1 ? (byte)0xC6 : (byte)0xC7);
            WriteModRm(builder, 0, new X64RmOperand(null, address));
            builder.AddImmediate(value, size == 8 ? 4 : size);
            output.Add(builder.Build(text));
        }

        private void ReportWidthMismatch(
            long destinationBits,
            long sourceBits,
            bool memoryDestination,
            string? constantLengthOf = null)
        {
            var message = constantLengthOf is not null
                ? $"El destino ocupa {destinationBits} bits y la constante '{constantLengthOf}.value.length' requiere {sourceBits} bits; "
                    + "'copy' no trunca y exige que la constante quepa."
                : memoryDestination
                    ? $"La capacidad de memoria ocupa {destinationBits} bits y la fuente {sourceBits} bits; "
                        + "'copy' no trunca y exige que la fuente quepa."
                    : $"El destino ocupa {destinationBits} bits y la fuente {sourceBits} bits; "
                        + $"'copy' no trunca: usa un destino de al menos {sourceBits} bits.";
            Report(DiagnosticIds.WidthMismatch, message);
        }

        private static bool FitsImmediate(long value, int size)
        {
            if (value < 0)
            {
                return false;
            }

            return size switch
            {
                1 => value <= byte.MaxValue,
                2 => value <= ushort.MaxValue,
                4 => value <= uint.MaxValue,
                _ => true,
            };
        }

        private static long RequiredBits(long value)
        {
            var unsigned = (ulong)value;
            if (unsigned == 0)
            {
                return 1;
            }

            var bits = 0;
            while (unsigned != 0)
            {
                bits++;
                unsigned >>= 1;
            }

            return bits;
        }

        private void EncodeCopyExtension(
            ExpressionSyntax argument,
            X64Register destination,
            X64RmOperand source,
            int sourceSize,
            int destinationSize)
        {
            if (sourceSize == 4)
            {
                output.Add(EmitRm(
                    [0x8B],
                    4,
                    w: false,
                    destination,
                    source,
                    $"mov {Describe(action.Receiver)}, {Describe(argument)}"));
                return;
            }

            byte[] opcode = sourceSize switch
            {
                1 => [0x0F, 0xB6],
                2 => [0x0F, 0xB7],
                _ => [],
            };

            if (opcode.Length == 0 || destinationSize == 1)
            {
                Report(
                    DiagnosticIds.WidthMismatch,
                    $"'copy' no admite extender un origen de {sourceSize} byte(s) a un destino de {destinationSize} byte(s).");
                return;
            }

            output.Add(EmitRm(
                opcode,
                destinationSize,
                w: destinationSize == 8,
                destination,
                source,
                $"movzx {Describe(action.Receiver)}, {Describe(argument)}"));
        }

        private void ReportWidthMismatch(long destinationBits, long sourceBits, bool memoryDestination) =>
            ReportWidthMismatch(destinationBits, sourceBits, memoryDestination, constantLengthOf: null);

        private long? MemoryWidthBits(ExpressionSyntax expression)
        {
            if (expression is MemoryOperandSyntax memory)
            {
                if (memory.Capacity is { } capacity && MagnitudeInfo.TryCreate(capacity, out var info))
                {
                    return info.Bits;
                }

                if (memory.Address.Base is IdentifierExpressionSyntax symbol
                    && host.TryGetDataSymbol(symbol.Identifier.Text, out var data))
                {
                    return data.BitSize;
                }

                return null;
            }

            if (DataAccess.TryResolveValueSource(expression, host.symbols, out var source))
            {
                return source.SizeBytes * 8;
            }

            if (expression is SizedAccessSyntax sized
                && MagnitudeInfo.TryCreate(sized.Capacity, out var sizedInfo)
                && sizedInfo.IsByte)
            {
                return sizedInfo.Bits;
            }

            return null;
        }

        private bool TryResolveMemoryAddress(ExpressionSyntax expression, out X64Address address)
        {
            address = default;
            if (expression is MemoryOperandSyntax memory)
            {
                var resolved = ResolveAddress(memory);
                if (resolved is null)
                {
                    return false;
                }

                address = resolved.Value;
                return true;
            }

            if (TryGetDataValueSource(expression, out var dataAddress, out _, out _))
            {
                address = dataAddress;
                return true;
            }

            return false;
        }

        private int MemoryScalarSize(ExpressionSyntax expression, int fallback)
        {
            if (expression is MemoryOperandSyntax memory)
            {
                return OperandSize(memory, fallback);
            }

            if (DataAccess.TryResolveValueSource(expression, host.symbols, out var source)
                && DataAccess.IsScalarBytes(source.SizeBytes))
            {
                return (int)source.SizeBytes;
            }

            if (expression is SizedAccessSyntax sized
                && MagnitudeInfo.TryCreate(sized.Capacity, out var sizedInfo)
                && sizedInfo.IsByte)
            {
                return ScalarSize(sizedInfo);
            }

            return fallback;
        }

        private void EncodeCopyAddress(DataSymbol symbol)
        {
            if (!TryResolveRegister(action.Receiver, out _, out var destination))
            {
                Report(DiagnosticIds.InvalidVerb, "'copy(símbolo.address)' exige un registro destino.");
                return;
            }

            var address = new X64Address(
                RipRelative: true,
                Symbol: symbol.Name,
                Base: null,
                Index: null,
                Scale: 1,
                Displacement: 0);

            var size = destination.Size;
            output.Add(EmitRm(
                [0x8D],
                size,
                w: size == 8,
                destination,
                new X64RmOperand(null, address),
                $"lea {Describe(action.Receiver)}, [rip+{symbol.Name}]"));
        }

        private void EncodeExchange()
        {
            if (action.Arguments.Count != 1)
            {
                Report(DiagnosticIds.InvalidArgumentCount, "'exchange' espera exactamente un argumento.");
                return;
            }

            var argument = action.Arguments[0];
            if (TryResolveRegister(action.Receiver, out _, out var destination))
            {
                var size = destination.Size;
                if (TryResolveRegister(argument, out _, out var argumentRegister))
                {
                    output.Add(EmitRm(
                        [ByteOpcode(0x87, size)],
                        size,
                        w: size == 8,
                        argumentRegister,
                        new X64RmOperand(destination, null),
                        $"xchg {Describe(action.Receiver)}, {Describe(argument)}"));
                    return;
                }

                if (TryResolveMemoryAddress(argument, out var sourceAddress))
                {
                    var sourceSize = MemoryScalarSize(argument, 8);
                    output.Add(EmitRm(
                        [ByteOpcode(0x87, sourceSize)],
                        sourceSize,
                        w: sourceSize == 8,
                        destination,
                        new X64RmOperand(null, sourceAddress),
                        $"xchg {Describe(action.Receiver)}, {Describe(argument)}"));
                    return;
                }

                Report(DiagnosticIds.InvalidVerb, "'exchange' requiere un registro o memoria como fuente.");
                return;
            }

            if (action.Receiver is MemoryOperandSyntax memory
                && TryResolveRegister(argument, out _, out var sourceRegister))
            {
                var address = ResolveAddress(memory);
                if (address is null)
                {
                    return;
                }

                var size = OperandSize(memory, sourceRegister.Size);
                output.Add(EmitRm(
                    [ByteOpcode(0x87, size)],
                    size,
                    w: size == 8,
                    sourceRegister,
                    new X64RmOperand(null, address),
                    $"xchg {Describe(action.Receiver)}, {Describe(argument)}"));
                return;
            }

            Report(DiagnosticIds.InvalidVerb, "'exchange' no admite esta combinación de operandos.");
        }

        private void EncodeConditionalCopy()
        {
            if (action.Arguments.Count != 1
                || action.Arguments[0] is not ConditionalExpressionSyntax conditional
                || !TryResolveRegister(action.Receiver, out _, out var destination))
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    "'conditionalCopy' exige 'gpr0.conditionalCopy(fuente if frf.condicion)'.");
                return;
            }

            if (!TryGetConditionCode(conditional.Condition, out var code))
            {
                Report(DiagnosticIds.InvalidVerb, "La condición de 'conditionalCopy' no es una bandera válida de frf.");
                return;
            }

            if (!TryMakeRmOperand(conditional.Value, out var source))
            {
                Report(DiagnosticIds.InvalidVerb, "'conditionalCopy' requiere un registro o memoria como fuente.");
                return;
            }

            var size = destination.Size;
            if (size == 1)
            {
                Report(DiagnosticIds.InvalidVerb, "'conditionalCopy' no admite operandos de 8 bits en x64.");
                return;
            }

            var opcode = new byte[] { 0x0F, (byte)(0x40 | code) };
            output.Add(EmitRm(
                opcode,
                size,
                w: size == 8,
                destination,
                source,
                $"cmov{FlagName(code)} {Describe(action.Receiver)}, {Describe(conditional.Value)}"));
        }

        private void EncodeBlock(bool fill)
        {
            if (action.Receiver is not MemoryOperandSyntax memory || memory.Capacity is null)
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    $"'{(fill ? "fillBlock" : "copyBlock")}' exige una capacidad byte:N en el destino.");
                return;
            }

            if (!MagnitudeInfo.TryCreate(memory.Capacity, out var capacity) || !capacity.IsByte)
            {
                Report(DiagnosticIds.InvalidVerb, "La capacidad del bloque debe expresarse en byte:N.");
                return;
            }

            if (capacity.Bytes is < 0 or > uint.MaxValue)
            {
                Report(DiagnosticIds.InvalidVerb, $"El bloque de {capacity.Bytes} byte(s) excede el contador de 32 bits.");
                return;
            }

            var counter = new InstructionBuilder();
            counter.Add(0xB9);
            counter.AddImmediate(capacity.Bytes, 4);
            output.Add(counter.Build($"mov ecx, {capacity.Bytes}"));

            var repeat = new InstructionBuilder();
            repeat.Add(0xF3);
            repeat.Add((byte)(fill ? 0xAA : 0xA4));
            output.Add(repeat.Build(fill ? "rep stosb" : "rep movsb"));
        }

        // ────────────────────────────── Aritmética ──────────────────────────────

        private void EncodeBinary(byte opcodeRmReg, byte opcodeRegRm, string mnemonic)
        {
            if (action.Arguments.Count != 1)
            {
                Report(DiagnosticIds.InvalidArgumentCount, $"'{action.Verb.Text}' espera exactamente un argumento.");
                return;
            }

            var argument = action.Arguments[0];

            if (TryResolveRegister(action.Receiver, out _, out var destination))
            {
                var size = destination.Size;
                if (TryResolveRegister(argument, out _, out var sourceRegister))
                {
                    output.Add(EmitRm(
                        [ByteOpcode(opcodeRmReg, size)],
                        size,
                        w: size == 8,
                        sourceRegister,
                        new X64RmOperand(destination, null),
                        $"{mnemonic} {Describe(action.Receiver)}, {Describe(argument)}"));
                    return;
                }

                if (TryResolveMemoryAddress(argument, out var argumentAddress))
                {
                    output.Add(EmitRm(
                        [ByteOpcode(opcodeRegRm, size)],
                        size,
                        w: size == 8,
                        destination,
                        new X64RmOperand(null, argumentAddress),
                        $"{mnemonic} {Describe(action.Receiver)}, {Describe(argument)}"));
                    return;
                }

                Report(DiagnosticIds.InvalidVerb, $"'{action.Verb.Text}' requiere un registro o memoria como fuente.");
                return;
            }

            if (action.Receiver is MemoryOperandSyntax destinationMemory
                && TryResolveRegister(argument, out _, out var source))
            {
                var address = ResolveAddress(destinationMemory);
                if (address is null)
                {
                    return;
                }

                var size = OperandSize(destinationMemory, source.Size);
                output.Add(EmitRm(
                    [ByteOpcode(opcodeRmReg, size)],
                    size,
                    w: size == 8,
                    source,
                    new X64RmOperand(null, address),
                    $"{mnemonic} {Describe(action.Receiver)}, {Describe(argument)}"));
                return;
            }

            Report(DiagnosticIds.InvalidVerb, $"'{action.Verb.Text}' no admite esta combinación de operandos.");
        }

        /// <summary>
        /// Codifica <c>compare(op1 with op2)</c> (Decisión 0046) como la forma
        /// determinista <c>CMP r/m, r</c>: <c>op1</c> en <c>ModRM.rm</c> y
        /// <c>op2</c> en <c>ModRM.reg</c>, de modo que la resta física es
        /// exactamente <c>op1 - op2</c>. Opcodes: <c>38 /r</c> (8 bits),
        /// <c>66 39 /r</c> (16 bits), <c>39 /r</c> (32 bits) y <c>48 39 /r</c>
        /// (64 bits), con <c>REX</c> cuando el operando lo exige.
        /// </summary>
        private void EncodeCompare()
        {
            if (action.Arguments.Count != 2
                || !TryResolveRegister(action.Arguments[0], out _, out var op1)
                || !TryResolveRegister(action.Arguments[1], out _, out var op2))
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    "'compare' requiere 'compare(op1 with op2)' con dos registros gpr.");
                return;
            }

            if (op1.Size != op2.Size)
            {
                Report(
                    DiagnosticIds.WidthMismatch,
                    "Los operandos de 'compare' deben tener el mismo ancho.");
                return;
            }

            output.Add(EmitRm(
                [ByteOpcode(0x39, op1.Size)],
                op1.Size,
                w: op1.Size == 8,
                op2,
                new X64RmOperand(op1, null),
                $"cmp {Describe(action.Arguments[0])}, {Describe(action.Arguments[1])}"));
        }

        /// <summary>
        /// Codifica <c>add</c> (Decisión 0047), unificando <c>ADD</c> y <c>ADC</c>
        /// en una misma rutina parametrizada por <c>/0</c> o <c>/2</c> y las
        /// bases <c>0x00/0x04</c> o <c>0x10/0x14</c>. El receptor declara el
        /// destino y las cinco banderas; los operandos son
        /// <c>(op1 plus op2 [plus frf.carry])</c> con <c>op1 == dst</c> en x64.
        /// </summary>
        private void EncodeAdd()
        {
            if (action.Receiver is not EffectTupleSyntax { Members.Count: 6 } tuple
                || !TryResolveRegister(tuple.Members[0], out _, out var destination))
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    "'add' exige el receptor canónico "
                    + "(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).");
                return;
            }

            if (destination.Number == 4)
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    "gpr4 (Stack / RSP) no se admite en 'add'; usa 'Stack.reserve(byte:N)' / 'Stack.release(byte:N)'.");
                return;
            }

            if (action.Arguments.Count is < 2 or > 3)
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    "'add' requiere 'add(op1 plus op2)' para ADD o 'add(op1 plus op2 plus frf.carry)' para ADC.");
                return;
            }

            bool carry = action.Arguments.Count == 3;
            if (!TryResolveRegister(action.Arguments[0], out _, out var op1)
                || op1.Number != destination.Number
                || op1.Size != destination.Size
                || op1.High8 != destination.High8)
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    "En x64 el primer operando de 'add' debe coincidir exactamente con el destino de la tupla.");
                return;
            }

            var op2 = action.Arguments[1];
            if (TryResolveRegister(op2, out _, out var source))
            {
                if (source.Size != destination.Size)
                {
                    Report(
                        DiagnosticIds.WidthMismatch,
                        "Los operandos de 'add' deben tener el mismo ancho.");
                    return;
                }

                byte baseOpcode = carry ? (byte)0x11 : (byte)0x01;
                output.Add(EmitRm(
                    [ByteOpcode(baseOpcode, destination.Size)],
                    destination.Size,
                    w: destination.Size == 8,
                    source,
                    new X64RmOperand(destination, null),
                    $"{(carry ? "adc" : "add")} {Describe(action.Arguments[0])}, {Describe(op2)}"));
                return;
            }

            long? immediate = null;
            if (op2 is MagnitudeSyntax { Unit.Magnitude: MagnitudeKind.Bit } magnitude
                && MagnitudeInfo.TryCreate(magnitude, out var info)
                && info.IsBit)
            {
                immediate = info.Bits;
            }
            else if (DataAccess.TryResolveLengthSource(op2, host.symbols, out var lengthSymbol))
            {
                immediate = lengthSymbol.ByteSize;
            }
            else if (op2 is DefaultValueSyntax && carry)
            {
                immediate = 0;
            }

            if (immediate is null)
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    "'add' requiere como segundo operando un registro gpr, 'bit:N', "
                    + "'símbolo.value.length' o 'defaultValue' (este último solo con 'plus frf.carry').");
                return;
            }

            EmitAddImmediate(destination, immediate.Value, carry, Describe(action.Arguments[0]));
        }

        /// <summary>
        /// Emite la forma más corta determinista de <c>ADD/ADC r, inm</c>:
        /// <c>04/14 ib</c>, <c>80 /0,/2 ib</c>, <c>83 /0,/2 ib</c>,
        /// <c>05/15 id</c> (acumulador), <c>81 /0,/2 id</c> y sus variantes de
        /// 16 bits con prefijo <c>66</c>. En 64 bits se extiende el signo del
        /// bit 31 del inmediato, por lo que el valor máximo es 2 147 483 647.
        /// </summary>
        private void EmitAddImmediate(X64Register destination, long value, bool carry, string destinationText)
        {
            var size = destination.Size;
            long max = size switch
            {
                1 => 255,
                2 => 65_535,
                4 => 4_294_967_295,
                _ => 2_147_483_647,
            };

            if (value < 0 || (value == 0 && !carry) || value > max)
            {
                Report(
                    DiagnosticIds.InvalidMagnitude,
                    $"El inmediato de 'add' en {size * 8} bits debe estar entre {(carry ? 0 : 1)} y {max}.");
                return;
            }

            bool accumulator = destination.Number == 0 && !destination.High8;
            var builder = new InstructionBuilder();
            string mnemonic = carry ? "adc" : "add";
            string text = $"{mnemonic} {destinationText}, {value}";

            if (size == 1)
            {
                // En 8 bits el inmediato no se extiende de signo (0..255).
                WriteRex(builder, w: false, null, 0, null, destination);
                if (accumulator)
                {
                    builder.Add((byte)(carry ? 0x14 : 0x04));
                }
                else
                {
                    builder.Add(0x80);
                    WriteModRm(builder, carry ? 2 : 0, new X64RmOperand(destination, null));
                }

                builder.AddImmediate(value, 1);
            }
            else if (value <= 127)
            {
                // 83 /0 ib o 83 /2 ib: el bit 7 se extiende a los bits superiores.
                WriteOperandSize(builder, size);
                WriteRex(builder, w: size == 8, null, 0, null, destination);
                builder.Add(0x83);
                WriteModRm(builder, carry ? 2 : 0, new X64RmOperand(destination, null));
                builder.AddImmediate(value, 1);
            }
            else if (accumulator)
            {
                // Forma corta del acumulador: 05 id, 15 id, 66 05 iw o 66 15 iw.
                WriteOperandSize(builder, size);
                WriteRex(builder, w: size == 8, null, 0, null, destination);
                builder.Add((byte)(0x05 + (carry ? 0x10 : 0)));
                builder.AddImmediate(value, size == 8 ? 4 : size);
            }
            else
            {
                // 81 /0 id, 81 /2 id, 66 81 /0 iw o 66 81 /2 iw.
                WriteOperandSize(builder, size);
                WriteRex(builder, w: size == 8, null, 0, null, destination);
                builder.Add(0x81);
                WriteModRm(builder, carry ? 2 : 0, new X64RmOperand(destination, null));
                builder.AddImmediate(value, size == 8 ? 4 : size);
            }

            output.Add(builder.Build(text));
        }

        private void EncodeUnary(byte opcode, int extension, string mnemonic)
        {
            var operand = action.Receiver;
            if (!TryMakeRmOperand(operand, out var rm))
            {
                Report(DiagnosticIds.InvalidVerb, $"'{action.Verb.Text}' requiere un registro o memoria.");
                return;
            }

            var size = rm.Register?.Size ?? OperandSize((MemoryOperandSyntax)operand, 8);
            var byteOpcode = size == 1
                ? (byte)(opcode == 0xF7 ? 0xF6 : 0xFE)
                : opcode;
            var builder = new InstructionBuilder();
            WriteOperandSize(builder, size);
            WriteRex(builder, size == 8, null, extension, rm.Memory, rm.Register);
            builder.Add(byteOpcode);
            WriteModRm(builder, extension, rm);
            output.Add(builder.Build($"{mnemonic} {Describe(operand)}"));
        }

        private void EncodeImplicitProduct(byte opcode, int extension, string mnemonic)
        {
            if (action.Arguments.Count != 1)
            {
                Report(
                    DiagnosticIds.InvalidArgumentCount,
                    $"'{action.Verb.Text}' espera exactamente un argumento fuente.");
                return;
            }

            var argument = action.Arguments[0];
            if (!TryMakeRmOperand(argument, out var source))
            {
                Report(DiagnosticIds.InvalidVerb, $"'{action.Verb.Text}' requiere un registro o memoria como fuente.");
                return;
            }

            if (source.Register is { Size: not 8 })
            {
                Report(
                    DiagnosticIds.WidthMismatch,
                    $"'{action.Verb.Text}' exige un operando fuente de 64 bits (gprN o gprN:64).");
                return;
            }

            var builder = new InstructionBuilder();
            WriteRex(builder, w: true, null, extension, source.Memory, source.Register);
            builder.Add(opcode);
            WriteModRm(builder, extension, source);
            output.Add(builder.Build($"{mnemonic} {Describe(argument)}"));
        }

        // ─────────────────────────── Lógica y bits ───────────────────────────

        private void EncodeTest()
        {
            if (action.Arguments.Count == 1)
            {
                if (!TryResolveRegister(action.Arguments[0], out _, out var self))
                {
                    Report(DiagnosticIds.InvalidVerb, "'test' requiere un registro gpr.");
                    return;
                }

                EmitRegisterTest(self, self, $"test {Describe(action.Arguments[0])}, {Describe(action.Arguments[0])}");
                return;
            }

            if (action.Arguments.Count != 2
                || !TryResolveRegister(action.Arguments[0], out _, out var value))
            {
                Report(DiagnosticIds.InvalidVerb, "'test' requiere 'value gpr mask gpr|bit:N'.");
                return;
            }

            if (TryResolveRegister(action.Arguments[1], out _, out var mask))
            {
                if (value.Size != mask.Size)
                {
                    Report(DiagnosticIds.WidthMismatch, "Los operandos value y mask de 'test' deben tener el mismo ancho.");
                    return;
                }

                EmitRegisterTest(value, mask, $"test {Describe(action.Arguments[0])}, {Describe(action.Arguments[1])}");
                return;
            }

            if (action.Arguments[1] is not MagnitudeSyntax { Unit.Magnitude: MagnitudeKind.Bit } bit
                || bit.Size.IntegerValue is < 0 or > 31)
            {
                Report(DiagnosticIds.InvalidMagnitude, "La máscara inmediata de 'test' debe ser 'bit:N' dentro del rango x64 representable.");
                return;
            }

            EmitBitMaskTest(value, (int)bit.Size.IntegerValue);
        }

        private void EmitRegisterTest(X64Register value, X64Register mask, string text)
        {
            if (value.Size != mask.Size)
            {
                Report(DiagnosticIds.WidthMismatch, "Los operandos de 'test' deben tener el mismo ancho.");
                return;
            }

            var opcode = value.Size == 1 ? (byte)0x84 : (byte)0x85;
            output.Add(EmitRm([opcode], value.Size, w: value.Size == 8, mask, new X64RmOperand(value, null), text));
        }

        private void EmitBitMaskTest(X64Register value, int bitIndex)
        {
            var width = value.Size * 8;
            if (bitIndex >= width || (width == 64 && bitIndex >= 32))
            {
                Report(DiagnosticIds.InvalidMagnitude, $"bit:{bitIndex} no es representable en una máscara inmediata de 'test' para {width} bits.");
                return;
            }

            var effectiveSize = width == 64 && bitIndex == 31 ? 4 : value.Size;
            var effectiveValue = value with { Size = effectiveSize, High8 = value.High8 };
            var immediate = 1L << bitIndex;
            var accumulator = value.Number == 0 && !value.High8;
            var builder = new InstructionBuilder();
            WriteOperandSize(builder, effectiveSize);
            WriteRex(builder, w: effectiveSize == 8, null, accumulator ? 0 : 0, null, effectiveValue);

            if (accumulator)
            {
                builder.Add(effectiveSize == 1 ? (byte)0xA8 : (byte)0xA9);
            }
            else
            {
                builder.Add(effectiveSize == 1 ? (byte)0xF6 : (byte)0xF7);
                WriteModRm(builder, 0, new X64RmOperand(effectiveValue, null));
            }

            var immediateSize = effectiveSize switch
            {
                1 => 1,
                2 => 2,
                _ => 4,
            };
            builder.AddImmediate(immediate, immediateSize);
            output.Add(builder.Build($"test {Describe(action.Arguments[0])}, bit:{bitIndex}"));
        }

        private void EncodeShift(int extension, string mnemonic)
        {
            if (action.Arguments.Count != 1
                || !TryMakeRmOperand(action.Receiver, out var rm))
            {
                Report(DiagnosticIds.InvalidVerb, $"'{action.Verb.Text}' requiere un registro o memoria destino.");
                return;
            }

            var size = rm.Register?.Size ?? OperandSize((MemoryOperandSyntax)action.Receiver, 8);
            var argument = action.Arguments[0];

            if (argument is MagnitudeSyntax magnitude
                && MagnitudeInfo.TryCreate(magnitude, out var count))
            {
                var bits = count.Bits;
                var builder = new InstructionBuilder();
                WriteOperandSize(builder, size);
                WriteRex(builder, size == 8, null, extension, rm.Memory, rm.Register);

                if (bits == 1)
                {
                    builder.Add((byte)(size == 1 ? 0xD0 : 0xD1));
                    WriteModRm(builder, extension, rm);
                }
                else
                {
                    builder.Add((byte)(size == 1 ? 0xC0 : 0xC1));
                    WriteModRm(builder, extension, rm);
                    builder.Add((byte)bits);
                }

                output.Add(builder.Build($"{mnemonic} {Describe(action.Receiver)}, {bits}"));
                return;
            }

            if (IsRegister(argument, 1, RegisterView.Low8))
            {
                var builder = new InstructionBuilder();
                WriteOperandSize(builder, size);
                WriteRex(builder, size == 8, null, extension, rm.Memory, rm.Register);
                builder.Add((byte)(size == 1 ? 0xD2 : 0xD3));
                WriteModRm(builder, extension, rm);
                output.Add(builder.Build($"{mnemonic} {Describe(action.Receiver)}, cl"));
                return;
            }

            Report(
                DiagnosticIds.InvalidVerb,
                $"'{action.Verb.Text}' solo admite un conteo bit:N o gpr1:8.");
        }

        private void EncodeBitOperation(int extension, string mnemonic)
        {
            if (action.Arguments.Count != 1
                || !TryMakeRmOperand(action.Receiver, out var rm)
                || action.Arguments[0] is not MagnitudeSyntax magnitude
                || !MagnitudeInfo.TryCreate(magnitude, out var index))
            {
                Report(DiagnosticIds.InvalidVerb, $"'{action.Verb.Text}' requiere un índice bit:N.");
                return;
            }

            var size = rm.Register?.Size ?? OperandSize((MemoryOperandSyntax)action.Receiver, 8);
            if (size == 1)
            {
                Report(DiagnosticIds.InvalidVerb, $"'{action.Verb.Text}' no admite operandos de 8 bits.");
                return;
            }

            var builder = new InstructionBuilder();
            WriteOperandSize(builder, size);
            WriteRex(builder, size == 8, null, extension, rm.Memory, rm.Register);
            builder.Add(0x0F);
            builder.Add(0xBA);
            WriteModRm(builder, extension, rm);
            builder.Add((byte)index.Bits);
            output.Add(builder.Build($"{mnemonic} {Describe(action.Receiver)}, {index.Bits}"));
        }

        /// <summary>
        /// Codifica <c>destino.bitExtract&lt;bit:N&gt;(from origen control posicion)</c>
        /// como la secuencia fija <c>SHRX destino, origen, posicion</c> (BMI2,
        /// VEX.LZ.F2.0F38.W1 F7 /r) seguida del zero-extend unificado del destino:
        /// <c>MOVZX r64, r8</c> / <c>MOVZX r64, r16</c> para bit:8 y bit:16, o
        /// <c>MOV r32, r32</c> para bit:32 (el acceso de 32 bits zero-extiende
        /// automáticamente el registro de 64 bits).
        /// </summary>
        private void EncodeBitExtract()
        {
            if (action.Width is not { } width
                || !MagnitudeInfo.TryCreate(width, out var extracted)
                || !extracted.IsBit
                || extracted.Bits is not (8 or 16 or 32)
                || action.Arguments.Count != 2)
            {
                Report(
                    DiagnosticIds.InvalidMagnitude,
                    "'bitExtract' exige '<bit:N>' con N en {8, 16, 32} y dos operandos 'from origen control posicion'.");
                return;
            }

            if (!TryResolveFullGpr(action.Receiver, out var destination)
                || action.Arguments[0] is not ExpressionSyntax from
                || !TryResolveFullGpr(from, out var source)
                || action.Arguments[1] is not ExpressionSyntax control
                || !TryResolveFullGpr(control, out var position))
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    "'bitExtract' exige registros completos gpr0-gpr15 como destino, origen y posicion.");
                return;
            }

            output.Add(EmitShrx(
                destination,
                source,
                position,
                $"shrx {Describe(action.Receiver)}, {Describe(action.Arguments[0])}, {Describe(action.Arguments[1])}"));

            var extractBytes = (int)(extracted.Bits / 8);
            if (extractBytes == 4)
            {
                var destination32 = new X64Register(destination.Number, 4);
                output.Add(EmitRm(
                    [0x8B],
                    4,
                    w: false,
                    destination32,
                    new X64RmOperand(destination32, null),
                    $"mov {RegisterText(destination32)}, {RegisterText(destination32)}"));
                return;
            }

            byte[] opcode = extractBytes == 1
                ? [0x0F, 0xB6] 
                : [0x0F, 0xB7];
            var extractView = new X64Register(destination.Number, extractBytes);
            output.Add(EmitRm(
                opcode,
                8,
                w: true,
                destination,
                new X64RmOperand(extractView, null),
                $"movzx {Describe(action.Receiver)}, {RegisterText(extractView)}"));
        }

        private bool TryResolveFullGpr(ExpressionSyntax expression, out X64Register register)
        {
            if (TryResolveRegister(expression, out var reference, out register)
                && reference.View == RegisterView.Full
                && register.Size == 8)
            {
                return true;
            }

            register = default;
            return false;
        }

        /// <summary>
        /// Emite <c>SHRX dest, src, pos</c>: <c>VEX.LZ.F2.0F38.W1 F7 /r</c> con
        /// ModRM.reg = destino, r/m = origen y VEX.vvvv = registro de posición.
        /// Los campos R̄/X̄/B̄ y el campo vvvv se escriben invertidos; no hay
        /// índice, por lo que X̄ siempre vale 1.
        /// </summary>
        private EncodedInstruction EmitShrx(X64Register destination, X64Register source, X64Register position, string text)
        {
            var notR = destination.Extension == 0 ? 0x80 : 0x00;
            var notB = source.Extension == 0 ? 0x20 : 0x00;
            var vvvv = (~position.Number) & 0xF;

            var builder = new InstructionBuilder();
            builder.Add(0xC4);
            builder.Add((byte)(notR | 0x40 | notB | 0x02));
            builder.Add((byte)(0x80 | (vvvv << 3) | 0x03));
            builder.Add(0xF7);
            builder.Add((byte)(0xC0 | (destination.Code << 3) | source.Code));
            return builder.Build(text);
        }

        // ─────────────────────────────── Pila ───────────────────────────────

        private void EncodePush()
        {
            if (action.Arguments.Count != 1)
            {
                Report(DiagnosticIds.InvalidArgumentCount, "'Stack.push' espera exactamente un argumento.");
                return;
            }

            var argument = action.Arguments[0];

            if (argument is IdentifierExpressionSyntax { Identifier.Text: "frf" })
            {
                AddSimple([0x9C], "pushfq");
                return;
            }

            if (TryResolveRegister(argument, out _, out var register))
            {
                var builder = new InstructionBuilder();
                if (register.Extension != 0)
                {
                    builder.Add(0x41);
                }

                builder.Add((byte)(0x50 + register.Code));
                output.Add(builder.Build($"push {Describe(argument)}"));
                return;
            }

            if (TryMakeRmOperand(argument, out var memory) && memory.Memory is { } address)
            {
                var builder = new InstructionBuilder();
                WriteRex(builder, w: false, null, 6, address, null);
                builder.Add(0xFF);
                WriteModRm(builder, 6, new X64RmOperand(null, address));
                output.Add(builder.Build($"push {Describe(argument)}"));
                return;
            }

            Report(DiagnosticIds.InvalidVerb, "'Stack.push' solo admite un registro gpr, memoria o frf.");
        }

        private void EncodePop()
        {
            if (action.Arguments.Count != 1)
            {
                Report(DiagnosticIds.InvalidArgumentCount, "'pop(Stack)' espera exactamente un argumento.");
                return;
            }

            if (action.Receiver is IdentifierExpressionSyntax { Identifier.Text: "frf" })
            {
                AddSimple([0x9D], "popfq");
                return;
            }

            if (!TryResolveRegister(action.Receiver, out _, out var register))
            {
                Report(DiagnosticIds.InvalidVerb, "'pop(Stack)' exige un registro gpr o frf como receptor.");
                return;
            }

            var builder = new InstructionBuilder();
            if (register.Extension != 0)
            {
                builder.Add(0x41);
            }

            builder.Add((byte)(0x58 + register.Code));
            output.Add(builder.Build($"pop {Describe(action.Receiver)}"));
        }

        private void EncodeStackAdjust(bool subtract)
        {
            if (action.Arguments.Count != 1
                || action.Arguments[0] is not MagnitudeSyntax magnitude
                || !MagnitudeInfo.TryCreate(magnitude, out var amount))
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    $"'Stack.{(subtract ? "reserve" : "release")}' requiere una capacidad byte:N.");
                return;
            }

            var bytes = amount.Bytes;
            var rsp = new X64Register(4, 8);
            var builder = new InstructionBuilder();
            builder.Add(0x48);

            if (bytes is >= sbyte.MinValue and <= sbyte.MaxValue)
            {
                builder.Add(0x83);
                WriteModRm(builder, subtract ? 5 : 0, new X64RmOperand(rsp, null));
                builder.Add((byte)(sbyte)bytes);
            }
            else
            {
                builder.Add(0x81);
                WriteModRm(builder, subtract ? 5 : 0, new X64RmOperand(rsp, null));
                builder.AddImmediate(bytes, 4);
            }

            output.Add(builder.Build($"{(subtract ? "sub" : "add")} rsp, {bytes}"));
        }

        // ───────────────────────────── Banderas ─────────────────────────────

        private void EncodeFlagState(
            string setText,
            byte setOpcode,
            string clearText,
            byte clearOpcode,
            string? complementText,
            byte complementOpcode)
        {
            if (action.Arguments.Count != 1)
            {
                Report(DiagnosticIds.InvalidArgumentCount, $"'frf.{action.Verb.Text}' espera exactamente un argumento.");
                return;
            }

            switch (action.Arguments[0])
            {
                case IntegerLiteralSyntax { Value: 1 }:
                    AddSimple([setOpcode], setText);
                    break;

                case IntegerLiteralSyntax { Value: 0 }:
                    AddSimple([clearOpcode], clearText);
                    break;

                case NotValueSyntax when complementText is not null:
                    AddSimple([complementOpcode], complementText);
                    break;

                default:
                    Report(
                        DiagnosticIds.InvalidVerb,
                        $"'frf.{action.Verb.Text}' solo admite 1, 0 o not, y solo carry/direction/interrupt tienen instrucción directa en Fase 1.");
                    break;
            }
        }

        // ─────────────────────────── Control de flujo ───────────────────────────

        private void EncodeFlowJump()
        {
            if (action.Arguments.Count != 1)
            {
                Report(DiagnosticIds.InvalidArgumentCount, "'ipr.flowJump' espera exactamente un argumento.");
                return;
            }

            var argument = action.Arguments[0];

            if (argument is ConditionalExpressionSyntax conditional)
            {
                if (!TryGetConditionCode(conditional.Condition, out var code))
                {
                    Report(DiagnosticIds.InvalidVerb, "La condición de 'flowJump' no es una bandera válida de frf.");
                    return;
                }

                if (conditional.Value is not LabelReferenceSyntax label)
                {
                    Report(DiagnosticIds.InvalidVerb, "'flowJump' condicional solo admite una etiqueta local.");
                    return;
                }

                output.Add(EmitConditionalBranch(label, code));
                return;
            }

            if (argument is LabelReferenceSyntax target)
            {
                output.Add(EmitUnconditionalBranch(target));
                return;
            }

            if (TryResolveRegister(argument, out _, out var register))
            {
                var builder = new InstructionBuilder();
                WriteRex(builder, w: false, register, 4, null, null);
                builder.Add(0xFF);
                WriteModRm(builder, 4, new X64RmOperand(register, null));
                output.Add(builder.Build($"jmp {Describe(argument)}"));
                return;
            }

            Report(
                DiagnosticIds.InvalidVerb,
                "'flowJump' solo admite una etiqueta, un registro de dirección o una forma condicionada.");
        }

        private EncodedInstruction EmitUnconditionalBranch(LabelReferenceSyntax target)
        {
            if (!routine.TryGetLabel(target.Label.Text, out _))
            {
                Report(DiagnosticIds.UnknownSymbol, $"La etiqueta '{target.Label.Text}' no existe en la rutina.");
            }

            var fixupTarget = new InstructionFixupTarget(
                InstructionFixupTargetKind.LocalLabel,
                target.Label.Text);
            var builder = new InstructionBuilder();

            if (forceNearBranch)
            {
                builder.Add(0xE9);
                builder.AddFixup(4, InstructionFixupKind.Relative, fixupTarget, 0);
                return builder.Build($"jmp near {target.Label.Text}", BranchForm.Near);
            }

            builder.Add(0xEB);
            builder.AddFixup(1, InstructionFixupKind.Relative, fixupTarget, 0);
            return builder.Build($"jmp short {target.Label.Text}", BranchForm.Short);
        }

        private EncodedInstruction EmitConditionalBranch(LabelReferenceSyntax target, int code)
        {
            if (!routine.TryGetLabel(target.Label.Text, out _))
            {
                Report(DiagnosticIds.UnknownSymbol, $"La etiqueta '{target.Label.Text}' no existe en la rutina.");
            }

            var fixupTarget = new InstructionFixupTarget(
                InstructionFixupTargetKind.LocalLabel,
                target.Label.Text);
            var builder = new InstructionBuilder();

            if (forceNearBranch)
            {
                builder.Add(0x0F);
                builder.Add((byte)(0x80 | code));
                builder.AddFixup(4, InstructionFixupKind.Relative, fixupTarget, 0);
                return builder.Build($"j{FlagName(code)} near {target.Label.Text}", BranchForm.Near);
            }

            builder.Add((byte)(0x70 | code));
            builder.AddFixup(1, InstructionFixupKind.Relative, fixupTarget, 0);
            return builder.Build($"j{FlagName(code)} short {target.Label.Text}", BranchForm.Short);
        }

        private void EncodeFlowCall()
        {
            if (action.Arguments.Count != 1)
            {
                Report(DiagnosticIds.InvalidArgumentCount, "'ipr.flowCall' espera exactamente un argumento.");
                return;
            }

            var argument = action.Arguments[0];

            if (TryResolveRegister(argument, out _, out var register))
            {
                var builder = new InstructionBuilder();
                WriteRex(builder, w: false, register, 2, null, null);
                builder.Add(0xFF);
                WriteModRm(builder, 2, new X64RmOperand(register, null));
                output.Add(builder.Build($"call {Describe(argument)}"));
                return;
            }

            var targetName = ResolveCallTarget(argument);
            if (targetName is null || !host.symbols.TryGetRoutine(targetName, out _))
            {
                Report(
                    DiagnosticIds.CallTargetNotFound,
                    "El destino de 'flowCall' no existe o no es una rutina con nombre.");
                return;
            }

            var call = new InstructionBuilder();
            call.Add(0xE8);
            call.AddFixup(
                4,
                InstructionFixupKind.Relative,
                new InstructionFixupTarget(InstructionFixupTargetKind.Routine, targetName),
                0);
            output.Add(call.Build($"call rel32 {targetName}"));
        }

        private static string? ResolveCallTarget(ExpressionSyntax expression)
        {
            switch (expression)
            {
                case IdentifierExpressionSyntax identifier:
                    return identifier.Identifier.Text;

                case LambdaExpressionSyntax { Body: FluentChainBodySyntax chain }:
                    foreach (var call in chain.Calls)
                    {
                        if (call.Name.Text == "target"
                            && call.Arguments.Count == 1
                            && call.Arguments[0] is IdentifierExpressionSyntax target)
                        {
                            return target.Identifier.Text;
                        }
                    }

                    return null;

                default:
                    return null;
            }
        }

        private void EncodeFlowLoop()
        {
            if (action.Arguments.Count != 1
                || action.Arguments[0] is not LabelReferenceSyntax target)
            {
                Report(DiagnosticIds.InvalidVerb, "'flowLoop' exige una etiqueta local.");
                return;
            }

            if (!routine.TryGetLabel(target.Label.Text, out _))
            {
                Report(DiagnosticIds.UnknownSymbol, $"La etiqueta '{target.Label.Text}' no existe en la rutina.");
            }

            var builder = new InstructionBuilder();
            builder.Add(0x48);
            builder.Add(0xE2);
            builder.AddFixup(
                1,
                InstructionFixupKind.Relative,
                new InstructionFixupTarget(InstructionFixupTargetKind.LocalLabel, target.Label.Text),
                0);
            output.Add(builder.Build($"loop {target.Label.Text}", BranchForm.Loop));
        }

        // ─────────────────────────── Puertos ───────────────────────────

        /// <summary>
        /// Carga la dirección de un puerto del catálogo en un registro con
        /// <c>copy</c> (proposal-0038): <c>gpr2.copy(port.com1)</c> emite
        /// <c>MOV edx, imm32</c> (extensión a ceros a 64 bits),
        /// <c>gpr2:16.copy(port.com1)</c> emite <c>MOV dx, imm16</c> con prefijo
        /// <c>0x66</c> y <c>gpr2:8.copy(port.pic1)</c> emite <c>MOV dl, imm8</c>
        /// (sólo puertos de 1 byte). Las formas de ancho incompatibles las
        /// rechaza antes el validador semántico.
        /// </summary>
        private void EncodeCopyPortAddress(NamedPortSyntax port)
        {
            if (!PortCatalog.TryGetAddress(port.Name.Text, out var portAddress))
            {
                Report(DiagnosticIds.UnknownSymbol, $"El puerto 'port.{port.Name.Text}' no existe en el catálogo de Fase 1.");
                return;
            }

            if (!TryResolveRegister(action.Receiver, out _, out var destination))
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    "'copy' de un puerto sólo carga la dirección en un registro gpr; "
                    + "para leer o escribir el puerto usa port.outputIO/port.inputIO.");
                return;
            }

            // El destino completo (64 bits) usa la forma inmediata de 32 bits:
            // MOV rN32, imm32 cero-extiende automáticamente a 64 bits.
            var immediate = destination.Size == 8
                ? new X64Register(destination.Number, 4)
                : destination;

            if (immediate.Size == 1 && portAddress > byte.MaxValue)
            {
                Report(
                    DiagnosticIds.WidthMismatch,
                    $"El puerto 'port.{port.Name.Text}' (0x{portAddress:X4}) no cabe en una porción :8; "
                    + "usa gprN, gprN:16 o gprN:32 como destino de la carga.");
                return;
            }

            EmitMoveImmediate(
                immediate,
                portAddress,
                $"mov {Describe(action.Receiver)}, 0x{portAddress:X}");
        }

        /// <summary>
        /// Codifica <c>port.outputIO(address &lt;dir&gt; value &lt;dato&gt;)</c> y
        /// <c>port.inputIO(address &lt;dir&gt; into &lt;dato&gt;)</c> como una única
        /// instrucción máquina <c>OUT</c>/<c>IN</c> (E4–E7 o EC–EF, con prefijo
        /// <c>0x66</c> en la forma de 16 bits), sin <c>MOV DX</c> oculto:
        /// <list type="bullet">
        ///   <item>Dirección de puerto de 1 byte: inmediato imm8 (OUT imm8, AL = E6 ib…).</item>
        ///   <item>Dirección <c>gpr2:16</c> (DX): forma directa (OUT DX, AL = EE…).</item>
        /// </list>
        /// El dato es siempre el acumulador <c>gpr0:8</c> (AL), <c>gpr0:16</c> (AX)
        /// o <c>gpr0:32</c> (EAX); ninguna de las dos instrucciones modifica frf.
        /// </summary>
        private void EncodePortIo()
        {
            bool writing = action.Verb.Text == "outputIO";
            if (action.Receiver is not IdentifierExpressionSyntax { Identifier.Text: "port" })
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    $"'{action.Verb.Text}' sólo se aplica a la unidad de puertos 'port'.");
                return;
            }

            if (action.Arguments.Count != 2)
            {
                Report(
                    DiagnosticIds.InvalidArgumentCount,
                    $"'{action.Verb.Text}' espera dos operandos: "
                    + $"'address <direccion> {(writing ? "value" : "into")} <dato>'.");
                return;
            }

            if (!TryGetPortIoData(action.Arguments[1], out var dataSize))
            {
                Report(
                    DiagnosticIds.InvalidVerb,
                    $"La cláusula '{(writing ? "value" : "into")}' de '{action.Verb.Text}' "
                    + "sólo admite el acumulador gpr0:8 (AL), gpr0:16 (AX) o gpr0:32 (EAX).");
                return;
            }

            string accumulator = dataSize switch
            {
                1 => "al",
                2 => "ax",
                _ => "eax",
            };

            var address = action.Arguments[0];
            if (address is NamedPortSyntax namedPort)
            {
                if (!PortCatalog.TryGetAddress(namedPort.Name.Text, out var portAddress)
                    || portAddress > byte.MaxValue)
                {
                    Report(
                        DiagnosticIds.InvalidVerb,
                        $"La cláusula 'address' sólo admite gpr2:16 (DX) o un puerto de 1 byte "
                        + "del catálogo (0x00–0xFF); carga la dirección con gpr2.copy(port.X).");
                    return;
                }

                var immediate = new InstructionBuilder();
                if (dataSize == 2)
                {
                    immediate.Add(0x66);
                }

                immediate.Add(writing
                    ? dataSize == 1 ? (byte)0xE6 : (byte)0xE7
                    : dataSize == 1 ? (byte)0xE4 : (byte)0xE5);
                immediate.Add((byte)portAddress);
                output.Add(immediate.Build(writing
                    ? $"out 0x{portAddress:X2}, {accumulator}"
                    : $"in {accumulator}, 0x{portAddress:X2}"));
                return;
            }

            if (TryGetPortIoDxAddress(address))
            {
                var direct = new InstructionBuilder();
                if (dataSize == 2)
                {
                    direct.Add(0x66);
                }

                direct.Add(writing
                    ? dataSize == 1 ? (byte)0xEE : (byte)0xEF
                    : dataSize == 1 ? (byte)0xEC : (byte)0xED);
                output.Add(direct.Build(writing
                    ? $"out dx, {accumulator}"
                    : $"in {accumulator}, dx"));
                return;
            }

            Report(
                DiagnosticIds.InvalidVerb,
                "La cláusula 'address' sólo admite gpr2:16 (DX) o un puerto de 1 byte "
                + "del catálogo (0x00–0xFF); carga la dirección con gpr2.copy(port.X).");
        }

        /// <summary>
        /// Resuelve el dato de <c>outputIO</c>/<c>inputIO</c>: acumulador
        /// <c>gpr0:8</c>, <c>gpr0:16</c> o <c>gpr0:32</c>; devuelve su tamaño en bytes.
        /// </summary>
        private bool TryGetPortIoData(ExpressionSyntax expression, out int sizeBytes)
        {
            if (TryResolveRegister(expression, out var reference, out var register)
                && reference.Unit == RegisterUnit.Gpr
                && reference.Index == 0
                && reference.View is RegisterView.Low8 or RegisterView.Low16 or RegisterView.Low32)
            {
                sizeBytes = register.Size;
                return true;
            }

            sizeBytes = 0;
            return false;
        }

        /// <summary>Resuelve la dirección <c>gpr2:16</c> (DX) de la cláusula 'address'.</summary>
        private bool TryGetPortIoDxAddress(ExpressionSyntax expression) =>
            TryResolveRegister(expression, out var reference, out _)
            && reference.Unit == RegisterUnit.Gpr
            && reference.Index == 2
            && reference.View == RegisterView.Low16;

        // ───────────────────────────── Auxiliares ─────────────────────────────

        private void EncodeLoadCurrentIp()
        {
            if (!TryResolveRegister(action.Receiver, out _, out var destination))
            {
                Report(DiagnosticIds.InvalidVerb, "'copy(ipr.current)' exige un registro destino.");
                return;
            }

            var address = new X64Address(true, null, null, null, 1, 0);
            var builder = new InstructionBuilder();
            WriteRex(builder, destination.Size == 8, destination, 0, address, null);
            builder.Add(0x8D);
            WriteModRm(builder, destination.Code, new X64RmOperand(null, address));
            output.Add(builder.Build($"lea {Describe(action.Receiver)}, [rip]"));
        }

        private EncodedInstruction EmitRm(
            byte[] opcode,
            int operandSize,
            bool w,
            X64Register reg,
            X64RmOperand rm,
            string text)
        {
            var builder = new InstructionBuilder();
            WriteOperandSize(builder, operandSize);
            WriteRex(builder, w, reg, reg.Code, rm.Memory, rm.Register);
            builder.Add(opcode);
            WriteModRm(builder, reg.Code, rm);
            return builder.Build(text);
        }

        private void WriteOperandSize(InstructionBuilder builder, int size)
        {
            if (size == 2)
            {
                builder.Add(0x66);
            }
        }

        private void WriteRex(
            InstructionBuilder builder,
            bool w,
            X64Register? reg,
            int regExtension,
            X64Address? memory,
            X64Register? rmRegister)
        {
            var regExt = reg?.Extension ?? (regExtension >> 3);
            var indexExt = memory?.Index?.Extension ?? 0;
            var baseExt = memory?.Base?.Extension ?? rmRegister?.Extension ?? 0;
            var force = (reg?.RequiresRex ?? false) || (rmRegister?.RequiresRex ?? false);
            var high8 = (reg?.High8 ?? false) || (rmRegister?.High8 ?? false);

            if (!w && regExt == 0 && indexExt == 0 && baseExt == 0 && !force)
            {
                return;
            }

            if (high8)
            {
                if (w || regExt != 0 || indexExt != 0 || baseExt != 0)
                {
                    Report(
                        DiagnosticIds.High8Low8Conflict,
                        "gprN:8..15 no puede combinarse con operandos que exigen prefijo REX.");
                }

                return;
            }

            builder.Add((byte)(0x40 | (w ? 0x08 : 0) | (regExt << 2) | (indexExt << 1) | baseExt));
        }

        private void WriteModRm(InstructionBuilder builder, int regCode, X64RmOperand rm)
        {
            if (rm.Register is { } register)
            {
                builder.Add((byte)(0xC0 | ((regCode & 7) << 3) | register.Code));
                return;
            }

            var address = rm.Memory!.Value;
            if (address.RipRelative)
            {
                builder.Add((byte)(((regCode & 7) << 3) | 0x05));
                if (address.Symbol is { } symbol)
                {
                    builder.AddFixup(
                        4,
                        InstructionFixupKind.RipRelative,
                        new InstructionFixupTarget(InstructionFixupTargetKind.DataSymbol, symbol),
                        address.Displacement);
                }
                else
                {
                    builder.AddImmediate(0, 4);
                }

                return;
            }

            var baseRegister = address.Base!.Value;
            var displacement = address.Displacement;
            var needsSib = address.Index is not null || baseRegister.Code == 4;
            int mod;

            if (displacement == 0 && baseRegister.Code != 5)
            {
                mod = 0;
            }
            else if (displacement is >= sbyte.MinValue and <= sbyte.MaxValue)
            {
                mod = 1;
            }
            else
            {
                mod = 2;
            }

            builder.Add((byte)((mod << 6) | ((regCode & 7) << 3) | (needsSib ? 4 : baseRegister.Code)));

            if (needsSib)
            {
                var index = address.Index;
                var indexCode = index?.Code ?? 4;
                var scale = index is null ? 0 : ScaleBits(address.Scale);
                builder.Add((byte)((scale << 6) | (indexCode << 3) | baseRegister.Code));
            }

            if (mod == 1)
            {
                builder.Add((byte)(sbyte)displacement);
            }
            else if (mod == 2)
            {
                builder.AddImmediate(displacement, 4);
            }
        }

        private bool TryMakeRmOperand(ExpressionSyntax expression, out X64RmOperand operand)
        {
            if (TryResolveRegister(expression, out _, out var register))
            {
                operand = new X64RmOperand(register, null);
                return true;
            }

            if (expression is SizedAccessSyntax sized)
            {
                if (TryResolveSizedRegister(sized, out var sizedReference))
                {
                    operand = new X64RmOperand(
                        new X64Register(sizedReference.Index, (int)(MagnitudeInfo.TryCreate(sized.Capacity, out var info) ? info.Bytes : 1)),
                        null);
                    return true;
                }
            }

            if (TryResolveMemoryAddress(expression, out var address))
            {
                operand = new X64RmOperand(null, address);
                return true;
            }

            operand = default;
            return false;
        }

        private bool TryResolveSizedRegister(SizedAccessSyntax sized, out RegisterReference reference)
        {
            reference = default;
            if (!MagnitudeInfo.TryCreate(sized.Capacity, out var capacity)
                || !capacity.IsByte
                || !DataAccess.IsScalarBytes(capacity.Bytes)
                || !TryResolveRegister(sized.Source, out var baseReference, out _)
                || !baseReference.IsGpr)
            {
                return false;
            }

            var view = capacity.Bytes switch
            {
                1 => RegisterView.Low8,
                2 => RegisterView.Low16,
                4 => RegisterView.Low32,
                _ => RegisterView.Full,
            };

            reference = baseReference with { View = view, Member = null };
            return true;
        }

        private X64Address? ResolveAddress(MemoryOperandSyntax memory)
        {
            if (!TryResolveAddress(memory.Address, out var address))
            {
                return null;
            }

            return address;
        }

        private bool TryResolveAddress(AddressExpressionSyntax address, out X64Address resolved)
        {
            resolved = default;

            if (address.Base is IdentifierExpressionSyntax symbol
                && host.TryGetDataSymbol(symbol.Identifier.Text, out _))
            {
                if (address.Index is not null)
                {
                    Report(
                        DiagnosticIds.InvalidScale,
                        "El direccionamiento RIP-relativo de un símbolo de .data no admite registro índice en x64; "
                        + "usa una base de registro o un símbolo de .data con '.value'.");
                    return false;
                }

                resolved = new X64Address(
                    RipRelative: true,
                    Symbol: symbol.Identifier.Text,
                    Base: null,
                    Index: null,
                    Scale: 1,
                    Displacement: address.Displacement);
                return true;
            }

            if (!TryResolveRegister(address.Base, out _, out var baseRegister)
                || baseRegister.Number is < 0 or > 15)
            {
                Report(DiagnosticIds.InvalidVerb, "La base de la dirección debe ser un registro gpr o un símbolo de .data.");
                return false;
            }

            baseRegister = new X64Register(baseRegister.Number, 8);
            X64Register? indexRegister = null;
            var scale = 1;

            if (address.Index is { } index)
            {
                if (!TryResolveRegister(index.Register, out _, out var candidate)
                    || candidate.Number == 4)
                {
                    Report(
                        DiagnosticIds.Gpr4AsIndex,
                        "El índice de la dirección debe ser un registro gpr distinto de gpr4.");
                    return false;
                }

                indexRegister = new X64Register(candidate.Number, 8);
                scale = index.Scale is IntegerLiteralSyntax integer ? (int)integer.Value : 1;
                if (scale is not (1 or 2 or 4 or 8))
                {
                    Report(DiagnosticIds.InvalidScale, "La escala de direccionamiento solo puede ser 1, 2, 4 u 8.");
                    return false;
                }
            }

            resolved = new X64Address(
                RipRelative: false,
                Symbol: null,
                Base: baseRegister,
                Index: indexRegister,
                Scale: scale,
                Displacement: address.Displacement);
            return true;
        }

        private bool TryResolveRegister(
            ExpressionSyntax expression,
            out RegisterReference reference,
            out X64Register register)
        {
            if (RegisterModel.TryResolve(expression, out reference)
                && X64Register.TryCreate(reference, out register))
            {
                return true;
            }

            if (expression is IdentifierExpressionSyntax identifier
                && routine.TryGetParameter(identifier.Identifier.Text, out var parameter))
            {
                reference = new RegisterReference(
                    RegisterUnit.Gpr,
                    parameter.RegisterIndex,
                    RegisterView.Full,
                    null,
                    identifier.Identifier);
                var bits = parameter.Magnitude.Bits;
                var size = bits <= 8 ? 1 : bits <= 16 ? 2 : bits <= 32 ? 4 : 8;
                register = new X64Register(parameter.RegisterIndex, size);
                return true;
            }

            reference = default;
            register = default;
            return false;
        }

        private bool IsRegister(ExpressionSyntax expression, int index, RegisterView view) =>
            TryResolveRegister(expression, out var reference, out _)
            && reference.Index == index
            && reference.View == view;

        private int OperandSize(MemoryOperandSyntax memory, int fallback)
        {
            if (memory.Capacity is { } capacity
                && MagnitudeInfo.TryCreate(capacity, out var info))
            {
                return ScalarSize(info);
            }

            if (memory.Address.Base is IdentifierExpressionSyntax symbol
                && host.TryGetDataSymbol(symbol.Identifier.Text, out var data))
            {
                return ScalarSize(data.ByteSize);
            }

            return fallback;
        }

        private static int ScalarSize(MagnitudeInfo info) => ScalarSize(info.IsBit ? (info.Bits + 7) / 8 : info.Bytes);

        private static int ScalarSize(long bytes) => bytes switch
        {
            <= 1 => 1,
            <= 2 => 2,
            <= 4 => 4,
            _ => 8,
        };

        private static int ScaleBits(int scale) => scale switch
        {
            2 => 1,
            4 => 2,
            8 => 3,
            _ => 0,
        };

        private static byte ByteOpcode(byte opcode, int size) =>
            size == 1 ? (byte)(opcode - 1) : opcode;

        private bool TryGetConditionCode(ConditionSyntax condition, out int code)
        {
            for (var candidate = 0; candidate < 16; candidate++)
            {
                var matches = true;
                for (var bits = 0; bits < 32 && matches; bits++)
                {
                    var flags = new X64FlagState(
                        Carry: (bits & 1) != 0,
                        Parity: (bits & 2) != 0,
                        Zero: (bits & 4) != 0,
                        Sign: (bits & 8) != 0,
                        Overflow: (bits & 16) != 0);
                    matches = Evaluate(condition, flags) == EvaluateConditionCode(candidate, flags);
                }

                if (matches)
                {
                    code = candidate;
                    return true;
                }
            }

            code = 0;
            return false;
        }

        private static bool Evaluate(ConditionSyntax condition, X64FlagState flags) => condition switch
        {
            FlagConditionSyntax flag => EvaluateFlag(flag.Flag, flags),
            NotConditionSyntax not => !Evaluate(not.Operand, flags),
            BinaryConditionSyntax binary => binary.Operator.Kind switch
            {
                TokenKind.Or => Evaluate(binary.Left, flags) | Evaluate(binary.Right, flags),
                TokenKind.And => Evaluate(binary.Left, flags) & Evaluate(binary.Right, flags),
                TokenKind.Equal => Evaluate(binary.Left, flags) == Evaluate(binary.Right, flags),
                TokenKind.Unequal => Evaluate(binary.Left, flags) != Evaluate(binary.Right, flags),
                _ => false,
            },
            _ => false,
        };

        private static bool EvaluateFlag(ExpressionSyntax expression, X64FlagState flags)
        {
            if (expression is not MemberAccessSyntax
                {
                    Receiver: IdentifierExpressionSyntax { Identifier.Text: "frf" },
                } member)
            {
                return false;
            }

            return member.Member.Text switch
            {
                "carry" or "below" => flags.Carry,
                "aboveOrEqual" => !flags.Carry,
                "parity" => flags.Parity,
                "zero" or "equal" => flags.Zero,
                "notEqual" => !flags.Zero,
                "overflow" => flags.Overflow,
                "belowOrEqual" => flags.Carry || flags.Zero,
                "above" => !flags.Carry && !flags.Zero,
                _ => false,
            };
        }

        private static bool EvaluateConditionCode(int code, X64FlagState flags) => code switch
        {
            0 => flags.Overflow,
            1 => !flags.Overflow,
            2 => flags.Carry,
            3 => !flags.Carry,
            4 => flags.Zero,
            5 => !flags.Zero,
            6 => flags.Carry || flags.Zero,
            7 => !flags.Carry && !flags.Zero,
            8 => flags.Sign,
            9 => !flags.Sign,
            10 => flags.Parity,
            11 => !flags.Parity,
            12 => flags.Sign != flags.Overflow,
            13 => flags.Sign == flags.Overflow,
            14 => flags.Zero || flags.Sign != flags.Overflow,
            _ => !flags.Zero && flags.Sign == flags.Overflow,
        };

        private string Describe(ExpressionSyntax expression)
        {
            if (expression is IdentifierExpressionSyntax identifier
                && routine.TryGetParameter(identifier.Identifier.Text, out _))
            {
                return identifier.Identifier.Text;
            }

            if (TryResolveRegister(expression, out var reference, out _))
            {
                return reference.Display;
            }

            return expression switch
            {
                MemoryOperandSyntax memory => DescribeMemory(memory),
                PortOperandSyntax port => $"Port[{Describe(port.Address)}]",
                NamedPortSyntax port => $"port.{port.Name.Text}",
                SizedAccessSyntax sized => $"{sized.Capacity.Unit.Text}:{sized.Capacity.Size.Text} {Describe(sized.Source)}",
                RegisterSliceSyntax slice =>
                    $"{slice.Register.Text}:{slice.Start.Text}" + (slice.End is null ? string.Empty : $"..{slice.End.Text}"),
                MemberAccessSyntax member => $"{Describe(member.Receiver)}.{member.Member.Text}",
                IdentifierExpressionSyntax basic => basic.Identifier.Text,
                MagnitudeSyntax magnitude => $"{magnitude.Unit.Text}:{magnitude.Size.Text}",
                IntegerLiteralSyntax integer => $"0x{integer.Value:X}",
                LabelReferenceSyntax label => label.Label.Text,
                DefaultValueSyntax => "defaultValue",
                NotValueSyntax => "not",
                _ => expression.GetType().Name,
            };
        }

        private string DescribeMemory(MemoryOperandSyntax memory)
        {
            var capacity = memory.Capacity is { } magnitude
                ? $"{magnitude.Unit.Text}:{magnitude.Size.Text} "
                : string.Empty;
            var address = memory.Address;
            var parts = new List<string>();

            if (address.Base is IdentifierExpressionSyntax symbol
                && host.TryGetDataSymbol(symbol.Identifier.Text, out _))
            {
                parts.Add($"rip+{symbol.Identifier.Text}");
            }
            else
            {
                parts.Add(Describe(address.Base));
            }

            if (address.Index is { } index)
            {
                var scale = index.Scale is IntegerLiteralSyntax integer ? integer.Value : 1;
                parts.Add($"{Describe(index.Register)}*{scale}");
            }

            var text = string.Join(" + ", parts);
            if (address.Displacement > 0)
            {
                text += $" + {Invariant(address.Displacement)}";
            }
            else if (address.Displacement < 0)
            {
                text += $" - {Invariant(-address.Displacement)}";
            }

            return $"{capacity}[{text}]";
        }

        private static string Invariant(long value) =>
            value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static string RegisterText(X64Register register)
        {
            var name = $"gpr{register.Number}";
            return register.Size switch
            {
                1 => register.High8 ? $"{name}:8..15" : $"{name}:8",
                2 => $"{name}:16",
                4 => $"{name}:32",
                _ => name,
            };
        }

        private void AddSimple(byte[] bytes, string text) =>
            output.Add(new EncodedInstruction(bytes, text, []));

        private void Report(string id, string message) =>
            host.diagnostics.Error(id, message, action.Verb.Location, action.Span);
    }

    /// <summary>Constructor incremental de bytes con referencias pendientes.</summary>
    private sealed class InstructionBuilder
    {
        private readonly List<byte> bytes = [];
        private readonly List<InstructionFixup> fixups = [];

        public void Add(byte value) => bytes.Add(value);

        public void Add(params byte[] values) => bytes.AddRange(values);

        public void AddImmediate(long value, int size)
        {
            var unsigned = unchecked((ulong)value);
            for (var index = 0; index < size; index++)
            {
                bytes.Add((byte)(unsigned >> (index * 8)));
            }
        }

        public void AddFixup(int size, InstructionFixupKind kind, InstructionFixupTarget target, long addend)
        {
            var offset = bytes.Count;
            for (var index = 0; index < size; index++)
            {
                bytes.Add(0);
            }

            fixups.Add(new InstructionFixup(offset, size, kind, target, addend));
        }

        public EncodedInstruction Build(string text, BranchForm branch = BranchForm.None) =>
            new([.. bytes], text, fixups, branch);
    }
}
