using System.Collections.Immutable;
using System.Reflection;
using CoreDiagnostics = FluentASM.Core.Diagnostics;
using CoreSemantics = FluentASM.Core.Semantics;
using CoreSyntax = FluentASM.Core.Syntax;

namespace FluentASM.Core.Catalog;

public static class X64LanguageCatalogProvider
{
    private sealed class VerbMeta
    {
        public string Description { get; init; } = string.Empty;
        public string Syntax { get; init; } = string.Empty;
        public string UsageContext { get; init; } = string.Empty;
    }

    private sealed class MagnitudeMeta
    {
        public string Description { get; init; } = string.Empty;
        public string Syntax { get; init; } = string.Empty;
        public string UsageContext { get; init; } = string.Empty;
    }

    private sealed class ContextualKeywordMeta
    {
        public string Description { get; init; } = string.Empty;
        public string Syntax { get; init; } = string.Empty;
        public string UsageContext { get; init; } = string.Empty;
    }

    private static readonly ImmutableDictionary<string, VerbMeta> VerbMetadata = new Dictionary<string, VerbMeta>
    {
        { "copy", new VerbMeta { Description = "Transferencia de datos / carga con extension a ceros (MOV/MOVZX)", Syntax = "target.copy(source)", UsageContext = "Registro o simbolo de .data; con un puerto del catalogo carga su direccion en el registro (gpr2.copy(port.com1))" } },
        { "exchange", new VerbMeta { Description = "Intercambio de valores (XCHG)", Syntax = "target.exchange(source)", UsageContext = "Registro o memoria" } },
        { "conditionalCopy", new VerbMeta { Description = "Copia condicional (CMOVcc)", Syntax = "target.conditionalCopy(source if frf.cond)", UsageContext = "Registro" } },
        { "copyBlock", new VerbMeta { Description = "Copia de bloque de memoria (REP MOVSB); sintaxis con corchetes retirada", Syntax = "(retirado en Fase 1; FASM3026)", UsageContext = "Memoria" } },
        { "fillBlock", new VerbMeta { Description = "Relleno de bloque de memoria (REP STOSB); sintaxis con corchetes retirada", Syntax = "(retirado en Fase 1; FASM3026)", UsageContext = "Memoria" } },
        { "add", new VerbMeta { Description = "Suma aritmetica unificada (ADD y ADC) sobre la tupla fisica de dst y cinco banderas de frf; admite registros, bit:N y simbolo.value.length", Syntax = "(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(op1 plus op2 [plus frf.carry])", UsageContext = "Tupla exacta de dst y las cinco banderas; op1 debe coincidir con dst en x64 (sin MOV oculto); 'plus frf.carry' en posicion final selecciona ADC; 'defaultValue' solo con plus frf.carry (ADC r, 0); sin byte:N ni lectura directa de .data; gpr4 (Stack) reservado a Stack.reserve/release; las formas antiguas gprN.add(...) y gprN.addWithCarry(...) se retiraron (FASM3012)" } },
        { "sub", new VerbMeta { Description = "Resta aritmetica (SUB)", Syntax = "target.sub(source)", UsageContext = "Registro o memoria" } },
        { "subWithBorrow", new VerbMeta { Description = "Resta con prestamo (SBB)", Syntax = "target.subWithBorrow(source)", UsageContext = "Registro o memoria" } },
        { "compare", new VerbMeta { Description = "Comparacion aritmetica (CMP) sobre la tupla explicita de frf; calcula op1 - op2 sin escribir ningun GPR", Syntax = "(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(op1 with op2)", UsageContext = "Tupla exacta de las cinco banderas; ambos operandos son gpr de solo lectura del mismo ancho y con 'with' se fija el orden de la resta (op1 - op2, por lo que frf.below equivale a op1 < op2); la forma antigua gprN.compare(...) se retiro (FASM3012); para comprobar cero usa test(gprN)" } },
        { "increment", new VerbMeta { Description = "Incremento (INC)", Syntax = "target.increment()", UsageContext = "Registro o memoria" } },
        { "decrement", new VerbMeta { Description = "Decremento (DEC)", Syntax = "target.decrement()", UsageContext = "Registro o memoria" } },
        { "negate", new VerbMeta { Description = "Negacion / complemento a dos (NEG)", Syntax = "target.negate()", UsageContext = "Registro o memoria" } },
        { "multiply", new VerbMeta { Description = "Multiplicacion ancha sin signo (MUL)", Syntax = "(gpr2;gpr0).multiply(source)", UsageContext = "Par de registros" } },
        { "divide", new VerbMeta { Description = "Division sin signo (DIV)", Syntax = "(gpr2;gpr0).divide(source)", UsageContext = "Par de registros" } },
        { "and", new VerbMeta { Description = "AND bit a bit (AND)", Syntax = "target.and(source)", UsageContext = "Registro o memoria" } },
        { "or", new VerbMeta { Description = "OR bit a bit (OR)", Syntax = "target.or(source)", UsageContext = "Registro o memoria" } },
        { "xor", new VerbMeta { Description = "XOR bit a bit (XOR)", Syntax = "target.xor(source)", UsageContext = "Registro o memoria" } },
        { "test", new VerbMeta { Description = "AND lógico sin escritura en destino; actualiza ZF y PF, limpia CF y OF a 0 y deja AF indefinida", Syntax = "(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(value <gpr> mask <gpr|bit:N>)", UsageContext = "Auto-prueba test(reg) o prueba value/mask; en 64 bits bit:0..31 es inmediato representable; bit:32..63 requiere testBit o una máscara en registro" } },
        { "not", new VerbMeta { Description = "Inversion bit a bit (NOT)", Syntax = "target.not()", UsageContext = "Registro o memoria" } },
        { "shiftLeft", new VerbMeta { Description = "Desplazamiento izquierdo (SHL/SAL)", Syntax = "target.shiftLeft(bit:N)", UsageContext = "Registro o memoria" } },
        { "shiftRightLogical", new VerbMeta { Description = "Desplazamiento derecho logico (SHR)", Syntax = "target.shiftRightLogical(bit:N)", UsageContext = "Registro o memoria" } },
        { "rotateLeft", new VerbMeta { Description = "Rotacion izquierda (ROL)", Syntax = "target.rotateLeft(bit:N)", UsageContext = "Registro o memoria" } },
        { "rotateRight", new VerbMeta { Description = "Rotacion derecha (ROR)", Syntax = "target.rotateRight(bit:N)", UsageContext = "Registro o memoria" } },
        { "testBit", new VerbMeta { Description = "Test de bit (BT)", Syntax = "target.testBit(bit:N)", UsageContext = "Registro o memoria" } },
        { "setBit", new VerbMeta { Description = "Puesta de bit (BTS)", Syntax = "target.setBit(bit:N)", UsageContext = "Registro o memoria" } },
        { "clearBit", new VerbMeta { Description = "Limpieza de bit (BTR)", Syntax = "target.clearBit(bit:N)", UsageContext = "Registro o memoria" } },
        { "toggleBit", new VerbMeta { Description = "Inversion de bit (BTC)", Syntax = "target.toggleBit(bit:N)", UsageContext = "Registro o memoria" } },
        { "bitExtract", new VerbMeta { Description = "Extraccion de un campo de N bits con posicion dinamica (SHRX+MOVZX, BMI2)", Syntax = "destino.bitExtract<bit:N>(from origen control posicion)", UsageContext = "Registro completo gpr0-gpr15; N en {8, 16, 32}; emite SHRX (BMI2), siempre disponible en el target estandar" } },
        { "push", new VerbMeta { Description = "Push a pila (PUSH)", Syntax = "Stack.push(operand)", UsageContext = "Pila" } },
        { "pop", new VerbMeta { Description = "Pop de pila (POP)", Syntax = "target.pop(Stack) / frf.pop(Stack)", UsageContext = "Registro o frf" } },
        { "reserve", new VerbMeta { Description = "Reserva espacio en pila (SUB RSP)", Syntax = "Stack.reserve(byte:N)", UsageContext = "Pila" } },
        { "release", new VerbMeta { Description = "Libera espacio en pila (ADD RSP)", Syntax = "Stack.release(byte:N)", UsageContext = "Pila" } },
        { "flowJump", new VerbMeta { Description = "Salto de flujo (JMP/Jcc)", Syntax = "ipr.flowJump(@label [if frf.cond])", UsageContext = "ipr" } },
        { "flowCall", new VerbMeta { Description = "Llamada a rutina (CALL)", Syntax = "ipr.flowCall(c -> c.target(...).inputs(...).output(...)) / ipr.flowCall(routine)", UsageContext = "ipr" } },
        { "flowStackJump", new VerbMeta { Description = "Retorno de rutina (RET)", Syntax = "ipr.flowStackJump()", UsageContext = "ipr" } },
        { "flowLoop", new VerbMeta { Description = "Bucle con contador completo gpr1 (LOOP); exige la tupla de efectos (ipr; gpr1.decrement) y gpr1 cargado antes del bucle (FASM5006)", Syntax = "(ipr; gpr1.decrement).flowLoop(@label)", UsageContext = "Tupla (ipr; gpr1.decrement); gpr1 completo de 64 bits (REX.W); la forma antigua ipr.flowLoop(@label) se rechaza con FASM4001; recargar gpr1 si flowCall lo invalida (FASM5003)" } },
        { "noOperation", new VerbMeta { Description = "Operacion nula (NOP)", Syntax = "cpu.noOperation()", UsageContext = "cpu" } },
        { "pause", new VerbMeta { Description = "Pausa eficiente (PAUSE/F3 90)", Syntax = "cpu.pause()", UsageContext = "cpu" } },
        { "halt", new VerbMeta { Description = "Detencion de CPU (HLT)", Syntax = "cpu.halt()", UsageContext = "cpu" } },
        { "outputIO", new VerbMeta { Description = "Escritura a puerto E/S (OUT); una unica instruccion, sin MOV DX oculto", Syntax = "port.outputIO(address gpr2:16 | port.<1B> value gpr0:8|16|32)", UsageContext = "La direccion solo admite gpr2:16 (DX, puertos de 1 o 2 bytes cargados con gpr2.copy(port.X)) o puertos de 1 byte (0x00-0xFF) directos; el dato solo admite gpr0:8 (AL), gpr0:16 (AX) o gpr0:32 (EAX); no modifica frf ni gpr2" } },
        { "inputIO", new VerbMeta { Description = "Lectura de puerto E/S (IN); una unica instruccion, sin MOV DX oculto", Syntax = "port.inputIO(address gpr2:16 | port.<1B> into gpr0:8|16|32)", UsageContext = "La direccion solo admite gpr2:16 (DX, puertos de 1 o 2 bytes cargados con gpr2.copy(port.X)) o puertos de 1 byte (0x00-0xFF) directos; el destino solo admite gpr0:8 (AL), gpr0:16 (AX) o gpr0:32 (EAX), que queda escrito; no modifica frf ni gpr2" } },
        { "carry", new VerbMeta { Description = "Manipulacion de frf.carry (STC/CLC/CMC)", Syntax = "frf.carry(1 | 0 | not)", UsageContext = "frf" } },
        { "interrupt", new VerbMeta { Description = "Manipulacion de frf.interrupt (CLI/STI)", Syntax = "frf.interrupt(1 | 0)", UsageContext = "frf" } },
        { "direction", new VerbMeta { Description = "Manipulacion de frf.direction (CLD/STD)", Syntax = "frf.direction(1 | 0)", UsageContext = "frf" } },
    }.ToImmutableDictionary(StringComparer.Ordinal);

    private static readonly ImmutableDictionary<string, MagnitudeMeta> MagnitudeMetadata = new Dictionary<string, MagnitudeMeta>
    {
        { "bit", new MagnitudeMeta { Description = "Unidad de medida en bits (1 bit = 1 bit)", Syntax = "bit:N", UsageContext = "Anchos de registros, flags, desplazamientos" } },
        { "byte", new MagnitudeMeta { Description = "Unidad de medida en bytes (1 byte = 8 bits)", Syntax = "byte:N", UsageContext = "Memoria, reservas de pila, alineaciones" } },
        { "kiloBit", new MagnitudeMeta { Description = "1024 bits", Syntax = "kiloBit:N", UsageContext = "Capacidades de memoria" } },
        { "megaBit", new MagnitudeMeta { Description = "1024 kiloBits", Syntax = "megaBit:N", UsageContext = "Capacidades de memoria" } },
        { "gigaBit", new MagnitudeMeta { Description = "1024 megaBits", Syntax = "gigaBit:N", UsageContext = "Capacidades de memoria" } },
        { "teraBit", new MagnitudeMeta { Description = "1024 gigaBits", Syntax = "teraBit:N", UsageContext = "Capacidades de memoria" } },
        { "kiloByte", new MagnitudeMeta { Description = "1024 bytes", Syntax = "kiloByte:N", UsageContext = "Capacidades de memoria" } },
        { "megaByte", new MagnitudeMeta { Description = "1024 kiloBytes", Syntax = "megaByte:N", UsageContext = "Capacidades de memoria" } },
        { "gigaByte", new MagnitudeMeta { Description = "1024 megaBytes", Syntax = "gigaByte:N", UsageContext = "Capacidades de memoria" } },
        { "teraByte", new MagnitudeMeta { Description = "1024 gigaBytes", Syntax = "teraByte:N", UsageContext = "Capacidades de memoria" } },
    }.ToImmutableDictionary(StringComparer.Ordinal);

    private static readonly ImmutableDictionary<string, ContextualKeywordMeta> ContextualKeywordMetadata = new Dictionary<string, ContextualKeywordMeta>
    {
        { "defaultValue", new ContextualKeywordMeta { Description = "Estado base limpio (todos los bits en cero)", Syntax = "gpr0.copy(defaultValue)", UsageContext = "Emite la forma fisica mas corta para poner el contenedor en cero sin literal duro." } },
        { "if", new ContextualKeywordMeta { Description = "Condiciona un salto al estado de una bandera", Syntax = "ipr.flowJump(@etiqueta if frf.condicion)", UsageContext = "Usado dentro de flowJump para saltos condicionales." } },
        { "not", new ContextualKeywordMeta { Description = "Invierte una condicion de bandera o ejecuta NOT bit a bit", Syntax = "ipr.flowJump(@etiqueta if not frf.carry) / receptor.not()", UsageContext = "Prefijo en condiciones; verbo sin receptor para NOT bit a bit." } },
        { "and", new ContextualKeywordMeta { Description = "AND entre banderas (condicion) o bit a bit (verbo)", Syntax = "frf.cond1 and frf.cond2 / receptor.and(fuente)", UsageContext = "Operador binario en condiciones; verbo logico en instrucciones." } },
        { "or", new ContextualKeywordMeta { Description = "OR entre banderas (condicion) o bit a bit (verbo)", Syntax = "frf.cond1 or frf.cond2 / receptor.or(fuente)", UsageContext = "Operador binario en condiciones; verbo logico en instrucciones." } },
        { "equal", new ContextualKeywordMeta { Description = "Alias legible para frf.zero (ZF = 1)", Syntax = "ipr.flowJump(@etiqueta if frf.equal)", UsageContext = "Equivalente a frf.zero." } },
        { "unequal", new ContextualKeywordMeta { Description = "Alias legible para not frf.zero (ZF = 0)", Syntax = "ipr.flowJump(@etiqueta if frf.unequal)", UsageContext = "Equivalente a not frf.zero." } },
        { "port", new ContextualKeywordMeta { Description = "Unidad de E/S hardware de 16 bits con catalogo tipado por ancho", Syntax = "port.outputIO(...) / port.inputIO(...) / port.com1", UsageContext = "Puertos de 1 byte (0x00-0xFF, direccion inmediata) y de 2 bytes (0x0100-0xFFFF, solo via gpr2:16/DX); la E/S explicita usa port.outputIO/port.inputIO." } },
        { "bit", new ContextualKeywordMeta { Description = "Calificador de magnitud en bits", Syntax = "bit:3 / bit:64", UsageContext = "Ancho de bits para inmediatos, desplazamientos, indices de bit." } },
        { "byte", new ContextualKeywordMeta { Description = "Calificador de magnitud en bytes", Syntax = "byte:8 / byte:16", UsageContext = "Extension en bytes para memoria, pila, alineaciones." } },
        { "from", new ContextualKeywordMeta { Description = "Palabra contextual del origen de bitExtract", Syntax = "bitExtract<bit:N>(from origen control posicion)", UsageContext = "Solo dentro de bitExtract; indica el registro origen." } },
        { "control", new ContextualKeywordMeta { Description = "Palabra contextual de la posicion de bitExtract", Syntax = "bitExtract<bit:N>(from origen control posicion)", UsageContext = "Solo dentro de bitExtract; indica el registro con la posicion (mod 64). Renombrada desde 'start' (Decision 0039)." } },
        { "address", new ContextualKeywordMeta { Description = "Palabra contextual de la direccion de E/S por puertos", Syntax = "port.outputIO(address gpr2:16 | port.<1B> value gpr0:8)", UsageContext = "Solo dentro de port.outputIO/port.inputIO; indica gpr2:16 (DX) o un puerto de 1 byte del catalogo." } },
        { "value", new ContextualKeywordMeta { Description = "Palabra contextual del dato de escritura en puertos", Syntax = "port.outputIO(address <direccion> value gpr0:8|16|32)", UsageContext = "Solo dentro de port.outputIO; indica el acumulador gpr0:8 (AL), gpr0:16 (AX) o gpr0:32 (EAX)." } },
        { "into", new ContextualKeywordMeta { Description = "Palabra contextual del destino de lectura en puertos", Syntax = "port.inputIO(address <direccion> into gpr0:8|16|32)", UsageContext = "Solo dentro de port.inputIO; indica el acumulador gpr0:8 (AL), gpr0:16 (AX) o gpr0:32 (EAX) que recibe el dato." } },
        { "with", new ContextualKeywordMeta { Description = "Palabra contextual del segundo operando de compare", Syntax = "(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(op1 with op2)", UsageContext = "Solo dentro de compare; fija el orden de la resta (op1 - op2): frf.below equivale a op1 < op2. Fuera de compare es un identificador de usuario valido." } },
        { "plus", new ContextualKeywordMeta { Description = "Palabra contextual que separa los operandos de add", Syntax = "(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(op1 plus op2 [plus frf.carry])", UsageContext = "Solo dentro de add; 'op1 plus op2' emite ADD y 'op1 plus op2 plus frf.carry' emite ADC. Fuera de add es un identificador de usuario valido." } },
    }.ToImmutableDictionary(StringComparer.Ordinal);

    public static ImmutableArray<GprDescriptor> GetGprDescriptors()
    {
        var array = ImmutableArray.CreateBuilder<GprDescriptor>(16);
        for (int i = 0; i <= 15; i++)
        {
            var views = ImmutableArray.CreateBuilder<RegisterViewDescriptor>();
            views.Add(RegisterViewDescriptor.Full);
            views.Add(RegisterViewDescriptor.Low32);
            views.Add(RegisterViewDescriptor.Low16);
            views.Add(RegisterViewDescriptor.Low8);
            if (i <= 3) { views.Add(RegisterViewDescriptor.High8); }
            array.Add(new GprDescriptor($"gpr{i}", i, views.ToImmutable(),
                i == 0 || i == 1 || i == 2 || (i >= 8 && i <= 11),
                GetGprRole(i), GetGprHardwareRef(i)));
        }
        return array.ToImmutable();
    }

    public static ImmutableArray<UnitDescriptor> GetUnitDescriptors() => ImmutableArray.Create<UnitDescriptor>(
        new("frf", "Registro de banderas (RFLAGS)", CoreSemantics.RegisterUnit.Frf, [],
            ["carry", "parity", "adjust", "zero", "interrupt", "direction", "overflow"]),
        new("ipr", "Puntero de instruccion (RIP)", CoreSemantics.RegisterUnit.Ipr, [],
            ["current"]),
        new("Stack", "Pila sobre gpr4 (RSP)", CoreSemantics.RegisterUnit.Stack, [],
            ["push", "pop", "reserve", "release"]),
        new("cpu", "Control de maquina", CoreSemantics.RegisterUnit.Cpu, [],
            ["noOperation", "pause", "halt"]),
        new("port", "Espacio de E/S de 16 bits con catalogo tipado por ancho", CoreSemantics.RegisterUnit.None, [],
            [.. CoreSemantics.PortCatalog.All.Select(entry => entry.Name)]));

    /// <summary>Catalogo de puertos de E/S con direccion, ancho fisico y descripcion.</summary>
    public static ImmutableArray<PortDescriptor> GetPortDescriptors() =>
        [.. CoreSemantics.PortCatalog.All.Select(entry =>
            new PortDescriptor(entry.Name, entry.Address, entry.WidthBytes, entry.Description))];

    public static ImmutableDictionary<string, string> GetLegacyNames()
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kvp in CoreSemantics.RegisterModel.LegacyNames) { dict[kvp.Key] = kvp.Value; }
        return dict.ToImmutableDictionary(StringComparer.Ordinal);
    }

    public static ImmutableArray<FlagDescriptor> GetFlagDescriptors() => [.. CoreSemantics.FlagCatalog.Names
        .Where(f => f.Name != "sign")
        .Select(f => new FlagDescriptor(f.Name, f.Flag, GetFlagBit(f.Flag), GetPhysicalMeaning(f.Name), GetWhoUpdates(f.Name)))];

    public static ImmutableArray<FlagAliasDescriptor> GetFlagAliasDescriptors() => [.. CoreSemantics.FlagCatalog.Aliases
        .Where(a => a.Key != "carry" && a.Key != "zero" && a.Key != "sign" && a.Key != "overflow" && a.Key != "parity")
        .Select(a => new FlagAliasDescriptor(a.Key, GetCanonicalForm(a.Key, a.Value), GetBitsEvaluated(a.Value)))];

    public static ImmutableArray<VerbDescriptor> GetVerbDescriptors() => [.. CoreSemantics.VerbCatalog.Definitions
        .Select(kvp =>
        {
            var verb = kvp.Value;
            var meta = VerbMetadata.TryGetValue(kvp.Key, out var m) ? m : new VerbMeta { Description = string.Empty, Syntax = string.Empty, UsageContext = string.Empty };
            var receivers = GetReceiverNames(verb.Receivers);
            var presentation = GetVerbPresentation(kvp.Key);
            return new VerbDescriptor(
                verb.Name,
                meta.Description,
                [.. receivers],
                verb.MinArguments,
                verb.MaxArguments,
                meta.Description,
                presentation?.Inputs ?? [],
                presentation?.Modifies ?? [],
                presentation?.Returns ?? "void",
                presentation?.FlagsAffected ?? GetFlagsAffected(verb.Flags),
                presentation?.Signature);
        }).OrderBy(v => v.Name)];

    /// <summary>Presentación dedicada de los verbos con firma propia (E/S por
    /// puertos). Los campos vacíos de Retorna/Banderas evitan filas de relleno
    /// en la tarjeta Quick Info (Decisión 0033).</summary>
    private static VerbPresentation? GetVerbPresentation(string verbName) => verbName switch
    {
        "outputIO" => new VerbPresentation(
            "port.outputIO(address gpr2:16 | port.<1B> value gpr0:8|16|32)",
            ["address (gpr2:16 o puerto de 1 byte)", "gpr0:8|16|32 (acumulador)"],
            ["puerto E/S externo"],
            string.Empty,
            string.Empty),
        "inputIO" => new VerbPresentation(
            "port.inputIO(address gpr2:16 | port.<1B> into gpr0:8|16|32)",
            ["address de puerto"],
            ["gpr0 (:8/:16/:32)"],
            string.Empty,
            string.Empty),
        "test" => new VerbPresentation(
            "(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(value <gpr> mask <gpr|bit:N>)",
            ["gpr de value", "gpr de mask o bit:N"],
            [],
            string.Empty,
            "frf.zero, frf.parity, frf.carry = 0, frf.overflow = 0; frf.adjust indefinida"),
        "compare" => new VerbPresentation(
            "(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(op1 with op2)",
            ["op1: gpr[:ancho] (solo lectura)", "op2: gpr[:ancho] (solo lectura)"],
            [],
            string.Empty,
            "frf.zero, frf.carry, frf.overflow, frf.parity, frf.adjust definidas; SF física no expuesta"),
        "add" => new VerbPresentation(
            "(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(op1 plus op2 [plus frf.carry])",
            ["dst y op1: mismo gpr[:ancho]", "op2: gpr[:ancho], bit:N o símbolo.value.length", "plus frf.carry: opcional (ADC; con defaultValue admite ADC r, 0)"],
            ["dst"],
            string.Empty,
            "frf.zero, frf.carry, frf.overflow, frf.parity, frf.adjust definidas; SF física no expuesta"),
        _ => null,
    };

    private sealed record VerbPresentation(
        string Signature,
        ImmutableArray<string> Inputs,
        ImmutableArray<string> Modifies,
        string Returns,
        string FlagsAffected);

    public static ImmutableArray<MagnitudeDescriptor> GetMagnitudeDescriptors() => [.. Enum.GetValues<CoreSyntax.MagnitudeKind>()
        .Cast<CoreSyntax.MagnitudeKind>().Where(k => k != CoreSyntax.MagnitudeKind.None)
        .Select(k => { var name = CoreSyntax.MagnitudeNames.Canonical(k); var meta = MagnitudeMetadata.TryGetValue(name, out var m) ? m : new MagnitudeMeta { Description = string.Empty, Syntax = string.Empty, UsageContext = string.Empty }; return new MagnitudeDescriptor(name, meta.Description, $"{name}:N", meta.UsageContext); })];

    public static ImmutableArray<FlowConstructorDescriptor> GetFlowConstructorDescriptors()
    {
        return
        [
            new FlowConstructorDescriptor(".data", "Declaracion de datos opcional", "Proyecto.data(dt -> { dt.define<byte:N>(d -> d.id(nombre).value(...)) })", "Declara simbolos de datos con capacidad byte:N y valor inicial (entero, cadena o defaultValue).", 1, 1),
            new FlowConstructorDescriptor(".execute", "Seccion ejecutable obligatoria", "Proyecto.execute(ex -> { ex.routines(rt -> { rt.define(d -> { d.id(nombre).returns(...).run(...) }) }) })", "Contiene las rutinas ejecutables del programa. Debe contener al menos una rutina con d.id(main) o _.", 1, 1),
            new FlowConstructorDescriptor(".initialize", "Terminal obligatorio", "Proyecto.data(...).execute(...).initialize()", "Cierra el contrato del programa. Despues de .initialize() no se puede encadenar mas.", 0, 0),
        ];
    }

    public static ImmutableArray<DirectiveDescriptor> GetDirectiveDescriptors()
    {
        return
        [
            new DirectiveDescriptor("define", "define", ".data -> define / .execute -> routines -> define", "dt.define<byte:N>(d -> d.id(nombre).value(valor)) / rt.define(d -> { d.id(nombre).returns(...).run(...) })", "Declara un símbolo de datos o una rutina según la sección activa."),
            new DirectiveDescriptor("routines", "routines", ".execute", "ex.routines(rt -> { rt.define(...) })", "Agrupa las definiciones de rutina de la sección ejecutable."),
            new DirectiveDescriptor("id", "id", ".execute -> routines -> define", "d.id(nombreRutina)", "Identificador único de la rutina."),
            new DirectiveDescriptor("returns", "returns", ".execute -> routines -> define", "d.returns(gprN)", "Declara el registro de retorno de la rutina (o se omite si no devuelve valor)."),
            new DirectiveDescriptor("run", "run", ".execute -> routines -> define", "d.run(() -> { ... }) o d.run((arg1<byte:N>, ...) -> { ... })", "Bloque de instrucciones. Argumentos son alias directos sobre registros físicos de entrada."),
            new DirectiveDescriptor("value", "value", ".data -> define", "d.value(10) / d.value(\"texto\") / d.value(defaultValue)", "Valor inicial del símbolo (entero, cadena o defaultValue)."),
            new DirectiveDescriptor("target", "target", ".execute -> flowCall", "c.target(nombreRutina)", "Identifica la rutina destino de la llamada."),
            new DirectiveDescriptor("inputs", "inputs", ".execute -> flowCall", "c.inputs(gpr1, gpr2, ...)", "Lista homogénea de registros de entrada para la llamada."),
            new DirectiveDescriptor("output", "output", ".execute -> flowCall", "c.output(gpr2)", "Registro de salida que debe coincidir con d.returns de la rutina destino."),
            new DirectiveDescriptor("if", "if", "flowJump", "ipr.flowJump(@etiqueta if frf.condicion)", "Condiciona el salto al estado de una bandera de frf (con prefijo opcional 'not')."),
            new DirectiveDescriptor("not", "not", "Condición / verbo not", "not frf.bandera / not operando", "Invierte la condición de bandera o ejecuta el verbo NOT bit a bit."),
            new DirectiveDescriptor("and", "and", "Condición / verbo and", "frf.cond1 and frf.cond2 / receptor.and(fuente)", "Operación AND entre banderas (condición) o bit a bit (verbo)."),
            new DirectiveDescriptor("or", "or", "Condición / verbo or", "frf.cond1 or frf.cond2 / receptor.or(fuente)", "Operación OR entre banderas (condición) o bit a bit (verbo)."),
            new DirectiveDescriptor("equal", "equal", "Condición", "frf.equal (alias de frf.zero)", "Alias legible para frf.zero (ZF = 1)."),
            new DirectiveDescriptor("unequal", "unequal", "Condición", "frf.unequal (alias de not frf.zero)", "Alias legible para not frf.zero (ZF = 0)."),
        ];
    }

    public static ImmutableArray<ContextualKeywordDescriptor> GetContextualKeywordDescriptors()
    {
        return [.. new Dictionary<string, ContextualKeywordMeta>
        {
            { "defaultValue", new ContextualKeywordMeta { Description = "Estado base limpio (todos los bits en cero)", Syntax = "gpr0.copy(defaultValue)", UsageContext = "Emite la forma fisica mas corta para poner el contenedor en cero sin literal duro." } },
            { "if", new ContextualKeywordMeta { Description = "Condiciona un salto al estado de una bandera", Syntax = "ipr.flowJump(@etiqueta if frf.condicion)", UsageContext = "Usado dentro de flowJump para saltos condicionales." } },
            { "not", new ContextualKeywordMeta { Description = "Invierte una condicion de bandera o ejecuta NOT bit a bit", Syntax = "ipr.flowJump(@etiqueta if not frf.carry) / receptor.not()", UsageContext = "Prefijo en condiciones; verbo sin receptor para NOT bit a bit." } },
            { "and", new ContextualKeywordMeta { Description = "AND entre banderas (condicion) o bit a bit (verbo)", Syntax = "frf.cond1 and frf.cond2 / receptor.and(fuente)", UsageContext = "Operador binario en condiciones; verbo logico en instrucciones." } },
            { "or", new ContextualKeywordMeta { Description = "OR entre banderas (condicion) o bit a bit (verbo)", Syntax = "frf.cond1 or frf.cond2 / receptor.or(fuente)", UsageContext = "Operador binario en condiciones; verbo logico en instrucciones." } },
            { "equal", new ContextualKeywordMeta { Description = "Alias legible para frf.zero (ZF = 1)", Syntax = "ipr.flowJump(@etiqueta if frf.equal)", UsageContext = "Equivalente a frf.zero." } },
            { "unequal", new ContextualKeywordMeta { Description = "Alias legible para not frf.zero (ZF = 0)", Syntax = "ipr.flowJump(@etiqueta if frf.unequal)", UsageContext = "Equivalente a not frf.zero." } },
            { "port", new ContextualKeywordMeta { Description = "Unidad de E/S hardware de 16 bits con catalogo tipado por ancho", Syntax = "port.outputIO(...) / port.inputIO(...) / port.com1", UsageContext = "Puertos de 1 byte (0x00-0xFF, direccion inmediata) y de 2 bytes (0x0100-0xFFFF, solo via gpr2:16/DX); la E/S explicita usa port.outputIO/port.inputIO." } },
            { "bit", new ContextualKeywordMeta { Description = "Calificador de magnitud en bits", Syntax = "bit:3 / bit:64", UsageContext = "Ancho de bits para inmediatos, desplazamientos, indices de bit." } },
            { "byte", new ContextualKeywordMeta { Description = "Calificador de magnitud en bytes", Syntax = "byte:8 / byte:16", UsageContext = "Extension en bytes para memoria, pila, alineaciones." } },
            { "from", new ContextualKeywordMeta { Description = "Palabra contextual del origen de bitExtract", Syntax = "bitExtract<bit:N>(from origen control posicion)", UsageContext = "Solo dentro de bitExtract; indica el registro origen." } },
            { "control", new ContextualKeywordMeta { Description = "Palabra contextual de la posicion de bitExtract", Syntax = "bitExtract<bit:N>(from origen control posicion)", UsageContext = "Solo dentro de bitExtract; indica el registro con la posicion (mod 64). Renombrada desde 'start' (Decision 0039)." } },
            { "address", new ContextualKeywordMeta { Description = "Palabra contextual de la direccion de E/S por puertos", Syntax = "port.outputIO(address gpr2:16 | port.<1B> value gpr0:8)", UsageContext = "Solo dentro de port.outputIO/port.inputIO; indica gpr2:16 (DX) o un puerto de 1 byte del catalogo." } },
            { "value", new ContextualKeywordMeta { Description = "Palabra contextual del valor de prueba lógica o del dato de escritura en puertos", Syntax = "test(value gpr mask ...); port.outputIO(address <direccion> value gpr0:8|16|32)", UsageContext = "En test introduce el registro leído; en port.outputIO introduce el dato del acumulador." } },
            { "mask", new ContextualKeywordMeta { Description = "Palabra contextual de la máscara en test", Syntax = "test(value gpr mask gpr|bit:N)", UsageContext = "Solo después de 'value <gpr>' dentro de test; mask bit:N selecciona un bit único." } },
            { "into", new ContextualKeywordMeta { Description = "Palabra contextual del destino de lectura en puertos", Syntax = "port.inputIO(address <direccion> into gpr0:8|16|32)", UsageContext = "Solo dentro de port.inputIO; indica el acumulador gpr0:8 (AL), gpr0:16 (AX) o gpr0:32 (EAX) que recibe el dato." } },
            { "with", new ContextualKeywordMeta { Description = "Palabra contextual del segundo operando de compare", Syntax = "(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(op1 with op2)", UsageContext = "Solo dentro de compare; fija el orden de la resta (op1 - op2): frf.below equivale a op1 < op2. Fuera de compare es un identificador de usuario valido." } },
            { "plus", new ContextualKeywordMeta { Description = "Palabra contextual que separa los operandos de add", Syntax = "(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(op1 plus op2 [plus frf.carry])", UsageContext = "Solo dentro de add; 'op1 plus op2' emite ADD y 'op1 plus op2 plus frf.carry' emite ADC. Fuera de add es un identificador de usuario valido." } },
        }.Select(kvp => new ContextualKeywordDescriptor(kvp.Key, kvp.Value.Description, kvp.Value.Syntax, kvp.Value.UsageContext))];
    }

    public static ImmutableArray<SnippetDescriptor> GetSnippetDescriptors() =>
    [
        new(
            "flowLoop",
            "flowLoop con tupla de efectos",
            "(ipr; gpr1.decrement).flowLoop(@${1:etiqueta})$0",
            "Bucle con contador completo gpr1 y tupla de efectos; el primer marcador es la etiqueta local."),
        new(
            "testSelf",
            "test de auto-prueba sobre frf",
            "(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(${1:gpr0})$0",
            "Prueba un registro contra sí mismo sin escribir ningún GPR."),
        new(
            "testMask",
            "test con value/mask sobre frf",
            "(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(value ${1:gpr0:8} mask ${2:bit:0})$0",
            "Prueba un registro contra una máscara de registro o un bit inmediato."),
        new(
            "compare",
            "compare con tupla de frf y orden with",
            "(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(${1:gpr1} with ${2:gpr2})$0",
            "Compara dos registros (op1 - op2) sin modificarlos; 'with' fija el orden de la resta."),
        new(
            "add",
            "add (ADD) sobre tupla física de frf",
            "(${1:gpr0}; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(${1:gpr0} plus ${2:gpr1})$0",
            "Suma op1 + op2 mutando dst y las cinco banderas de frf; 'plus' separa los operandos."),
        new(
            "addWithCarry",
            "add (ADC) con plus frf.carry",
            "(${1:gpr2}; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(${1:gpr2} plus ${2:gpr3} plus frf.carry)$0",
            "Suma op1 + op2 + CF mutando dst y las cinco banderas de frf; 'plus frf.carry' selecciona ADC."),
        new(
            "flowCall",
            "flowCall con contrato",
            "ipr.flowCall(c -> c.target(${1:rutina})$0)",
            "Llamada con contrato explícito de destino, entradas y salida."),
        new(
            "bitExtract",
            "bitExtract con ancho y posición",
            "${1:gpr0}.bitExtract<bit:${2:8}>(from ${3:gpr0} control ${4:gpr9})$0",
            "Extrae un campo de N bits con posición dinámica (SHRX + zero-extend)."),
        new(
            "bitExtractArguments",
            "argumentos de bitExtract",
            "from ${1:gpr0} control ${2:gpr9}$0",
            "Origen de 64 bits y registro con la posición (control)."),
        new(
            "outputIO",
            "port.outputIO",
            "port.outputIO(address ${1:gpr2:16} value ${2:gpr0:8})$0",
            "Escritura a puerto sin MOV DX oculto; dirección y dato explícitos."),
        new(
            "inputIO",
            "port.inputIO",
            "port.inputIO(address ${1:gpr2:16} into ${2:gpr0:8})$0",
            "Lectura de puerto sin MOV DX oculto; dirección y acumulador explícitos."),
    ];

    public static ImmutableArray<DiagnosticDescriptor> GetDiagnosticDescriptors()
    {
        var fields = typeof(FluentASM.Core.Diagnostics.DiagnosticIds).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f.IsLiteral && !f.IsInitOnly && f.FieldType == typeof(string))
            .Select(f => f.GetValue(null) as string)
            .Where(s => !string.IsNullOrEmpty(s))
            .OrderBy(s => s).ToArray();
        return [.. fields.Select(code => { var c = code ?? string.Empty; var (id, message, severity, category) = GetDiagnosticMetadata(c); return new DiagnosticDescriptor(c, id, message, CoreDiagnostics.DiagnosticSeverity.Error, category); })];
    }

    private static ImmutableArray<string> GetReceiverNames(CoreSemantics.ReceiverShape shape)
    {
        var names = new List<string>();
        if ((shape & CoreSemantics.ReceiverShape.Register) != 0) { names.Add("Register"); }
        if ((shape & CoreSemantics.ReceiverShape.Memory) != 0) { names.Add("Memory"); }
        if ((shape & CoreSemantics.ReceiverShape.Port) != 0) { names.Add("port"); }
        if ((shape & CoreSemantics.ReceiverShape.PortIo) != 0) { names.Add("port"); }
        if ((shape & CoreSemantics.ReceiverShape.Stack) != 0) { names.Add("Stack"); }
        if ((shape & CoreSemantics.ReceiverShape.Frf) != 0) { names.Add("frf"); }
        if ((shape & CoreSemantics.ReceiverShape.Ipr) != 0) { names.Add("ipr"); }
        if ((shape & CoreSemantics.ReceiverShape.Cpu) != 0) { names.Add("cpu"); }
        if ((shape & CoreSemantics.ReceiverShape.Pair) != 0) { names.Add("Pair"); }
        return names.Count == 0 ? [] : [.. names];
    }

    private static string GetFlagsAffected(CoreSemantics.FlagEffect effect)
    {
        if (effect.Defined == CoreSemantics.FlagSet.None && effect.Undefined == CoreSemantics.FlagSet.None) { return "Ninguna"; }
        var parts = new List<string>();
        foreach (var (flag, name) in CoreSemantics.FlagCatalog.Names)
        {
            if ((effect.Defined & flag) != 0) { parts.Add($"frf.{name} (definida)"); }
            if ((effect.Undefined & flag) != 0) { parts.Add($"frf.{name} (indefinida)"); }
        }
        return parts.Count == 0 ? "Ninguna" : string.Join(", ", parts);
    }

    private static string GetGprRole(int index) => index switch
    {
        0 => "Retorno principal; acumulador en multiply/divide; volatil",
        1 => "Entrada 1; contador de flowLoop (gpr1 completo, 64 bits; debe cargarse antes del bucle, FASM5006) y conteo variable con gpr1:8; volatil",
        2 => "Entrada 2; parte alta en multiply/divide; registro de dirección de puertos (DX) para puertos de 2 bytes en port.outputIO/port.inputIO (la dirección se carga de forma explícita con gpr2.copy(port.X)); volatil",
        3 => "Preservado por el llamado (callee-saved)",
        4 => "Puntero de pila (Stack); no usable como indice SIB",
        5 => "Puntero de marco; preservado (callee-saved)",
        6 => "Preservado (callee-saved)",
        7 => "Preservado (callee-saved)",
        8 => "Entrada 3; volatil",
        9 => "Entrada 4; volatil",
        10 => "Volatil",
        11 => "Volatil",
        _ => "Preservado (callee-saved)",
    };

    private static string GetGprHardwareRef(int index) => index switch
    {
        0 => "RAX", 1 => "RCX", 2 => "RDX", 3 => "RBX", 4 => "RSP", 5 => "RBP",
        6 => "RSI", 7 => "RDI", 8 => "R8", 9 => "R9", 10 => "R10", 11 => "R11",
        12 => "R12", 13 => "R13", 14 => "R14", 15 => "R15", _ => "",
    };

    private static int GetFlagBit(CoreSemantics.FlagSet flag) => flag switch
    {
        CoreSemantics.FlagSet.Carry => 0, CoreSemantics.FlagSet.Parity => 2, CoreSemantics.FlagSet.Adjust => 4,
        CoreSemantics.FlagSet.Zero => 6, CoreSemantics.FlagSet.Sign => 7, CoreSemantics.FlagSet.Interrupt => 9,
        CoreSemantics.FlagSet.Direction => 10, CoreSemantics.FlagSet.Overflow => 11, _ => -1,
    };

    private static string GetPhysicalMeaning(string name) => name switch
    {
        "carry" => "Acarreo / prestamo sin signo (CF)", "parity" => "Paridad par del byte bajo (PF)",
        "adjust" => "Acarreo auxiliar BCD (AF)", "zero" => "Resultado igual a cero (ZF)",
        "sign" => "Bit mas significativo = 1 (SF)", "interrupt" => "Habilitacion de interrupciones (IF)",
        "direction" => "Direccion de bloques (DF: 0=adelante, 1=atras)", "overflow" => "Desbordamiento con signo (OF)",
        _ => "",
    };

    private static string GetWhoUpdates(string name) => name switch
    {
        "carry" => "add, sub, compare, shift*, rotate*, *bit, frf.carry(...)",
        "parity" => "Operaciones ALU estandar", "adjust" => "add, sub, compare",
        "zero" => "Casi toda la ALU, compare, test", "sign" => "Casi toda la ALU, compare, test",
        "interrupt" => "frf.interrupt(1 | 0)", "direction" => "frf.direction(1 | 0)",
        "overflow" => "add, sub, compare, multiply*", _ => "",
    };

    private static string GetCanonicalForm(string alias, CoreSemantics.FlagSet flags)
    {
        var names = CoreSemantics.FlagCatalog.Names.Where(f => (flags & f.Flag) != 0).Select(f => $"frf.{f.Name}");
        return string.Join(" / ", names);
    }

    private static string GetBitsEvaluated(CoreSemantics.FlagSet flags)
    {
        var parts = new List<string>();
        foreach (var (flag, name) in CoreSemantics.FlagCatalog.Names)
        {
            if ((flags & flag) != 0) { parts.Add(name switch { "carry" => "CF = 1", "zero" => "ZF = 1", "sign" => "SF = 1", "overflow" => "OF = 1", "parity" => "PF = 1", "direction" => "DF = 1", "interrupt" => "IF = 1", "adjust" => "AF = 1", _ => name }); }
        }
        return parts.Count == 0 ? "" : string.Join(" ", parts);
    }

    private static (string Id, string Message, CoreDiagnostics.DiagnosticSeverity Severity, string Category) GetDiagnosticMetadata(string code) => code switch
    {
        var c when c.StartsWith("FASM1") => (code, "", CoreDiagnostics.DiagnosticSeverity.Error, "Lexico"),
        var c when c.StartsWith("FASM2") => (code, "", CoreDiagnostics.DiagnosticSeverity.Error, "Proyecto/Datos"),
        var c when c.StartsWith("FASM3") => (code, "", CoreDiagnostics.DiagnosticSeverity.Error, "ATM"),
        var c when c.StartsWith("FASM4") => (code, "", CoreDiagnostics.DiagnosticSeverity.Error, "Operandos"),
        var c when c.StartsWith("FASM5") => (code, "", CoreDiagnostics.DiagnosticSeverity.Error, "Contratos"),
        _ => (code, "", CoreDiagnostics.DiagnosticSeverity.Error, "Desconocido"),
    };
}
