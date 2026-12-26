using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using FluentASM.Build;
using FluentASM.Core.Diagnostics;
using FluentASM.Core.Encoding;
using FluentASM.Core.Execution;
using FluentASM.Core.Projects;
using FluentASM.Core.Semantics;
using FluentASM.Core.Syntax;
using FluentASM.Projects;

namespace FluentASM.Sample;

/// <summary>
/// Banco de pruebas manual de FluentASM. Ejecuta el lexer, el parser de M1, el
/// análisis semántico de M2, el emisor de imagen plana de M3 (entrada en el
/// offset 0, secciones contiguas y mapa exacto), la ejecución de M4 (en memoria
/// y arranque real en QEMU) y la publicación de workspace de F2D sobre los tres
/// ejemplos completos de <c>FLUENT_SYNTAX_X64.md</c> §7,
/// sobre dos ejemplos con error sintáctico intencional, sobre cuatro casos
/// negativos de M2, sobre dos casos de layout de M3 y, opcionalmente, sobre un
/// archivo indicado por ruta.
/// </summary>
internal static class Program
{
    /// <summary>
    /// Ejemplos con error sintáctico intencional: el original y la regresión
    /// del issue #73 (<c>dt.define&lt;&gt;</c> dentro de <c>.data</c>).
    /// </summary>
    private static readonly (string Title, string File)[] ErrorSamples =
    [
        ("error sintáctico", "errorSintactico.fasm"),
        ("regresión #73: dt.define<>", "dataRoto.fasm"),
    ];

    private const string BareMetalSample = "serialBareMetal.fasm";

    /// <summary>Nombre del archivo de arranque que se genera junto a los samples.</summary>
    private const string BootImageName = "serialBareMetal.img";

    /// <summary>Sample bare metal con <c>bitExtract</c> que escribe 'hola' por COM1.</summary>
    private const string BitExtractSerialSample = "bitExtractSerial.fasm";

    /// <summary>Nombre de la .img generada para el arranque de QEMU del sample bitExtract.</summary>
    private const string BitExtractBootImageName = "bitExtractSerial.img";

    private const string TestSerialSample = "testSerial.fasm";

    private const string TestSerialBootImageName = "testSerial.img";

    /// <summary>Marca serie que debe emitir el kernel de <c>bitExtractSerial.fasm</c>.</summary>
    private const string BitExtractSerialMarker = "hola";

    /// <summary>
    /// Segundos máximos que se espera la marca del kernel por COM1 antes de
    /// cerrar QEMU; en cuanto llega se corta la espera sin agotar el margen.
    /// </summary>
    private const int QemuTimeoutSeconds = 5;

    private static readonly (string Section, string File)[] ValidSamples =
    [
        ("7.1", "miCalculadoraCli.fasm"),
        ("7.2", "bucleDemo.fasm"),
        ("7.3", "serialBareMetal.fasm"),
        ("flowLoop con tupla de efectos", "bucleLoop.fasm"),
        ("miembros de .data", "simbolosMiembros.fasm"),
        ("bitExtract + add(bit:N)", "bitExtractDemo.fasm"),
        ("bitExtract serie COM1", "bitExtractSerial.fasm"),
        ("E/S por puertos (IN/OUT)", "portIoDemo.fasm"),
        ("test explícito sobre frf", "testExplicito.fasm"),
        ("test y terminación por NUL", "testSerial.fasm"),
        ("compare explícito sobre frf", "compareExplicito.fasm"),
        ("add unificado sobre tupla física", "addExplicito.fasm"),
        ("add multiprecisión y MSB de :32", "addDemo.fasm"),
    ];

    /// <summary>
    /// Rutinas de usuario que el ejecutor en memoria de M4 completa y el valor
    /// de 64 bits que dejan en <c>gpr0</c> (<c>RAX</c>).
    /// </summary>
    private static readonly (string Title, string File, long ExpectedGpr0)[] ExecutionSamples =
    [
        ("ejecución 7.1", "miCalculadoraCli.fasm", 30),
        ("ejecución 7.2", "bucleDemo.fasm", 10),
        ("ejecución con entrada reordenada", "entradaTardia.fasm", 0),
        ("ejecución copy 8→64 desde memoria", "copyExtiendeByte.fasm", 0xAB),
        ("ejecución copy 16→64 desde memoria", "copyExtiendeWord.fasm", 0xBEEF),
        ("ejecución copy 32→64 desde registro", "copyExtiende32.fasm", 0xFFFF_FFFF),
        ("ejecución copy 8→64 desde parámetro", "copyExtiendeParametro.fasm", 0xCD),
        ("ejecución flowLoop con gpr1 completo", "bucleLoop.fasm", 4),
        ("ejecución miembros de .data", "simbolosMiembros.fasm", 0x2140588E),
        ("ejecución bitExtract + add(bit:N)", "bitExtractDemo.fasm", 0xF7),
        ("ejecución compare con orden op1 - op2", "compareDemo.fasm", 1),
        ("ejecución add :32 (MSB a cero) y multiprecisión 128 bits", "addDemo.fasm", 3),
    ];

    /// <summary>
    /// Imágenes esperadas byte a byte de los ejemplos de §7 y del caso de
    /// entrada tardía; fijan la forma más corta determinista de §6, con la
    /// rutina de entrada en el offset 0 y sin relleno entre secciones.
    /// </summary>
    private static readonly (string Title, string File, int EntryOffset, string Hex)[] ImageSamples =
    [
        (
            "imagen 7.1",
            "miCalculadoraCli.fasm",
            0x00,
            "48 8B 0D 14 00 00 00 48 8B 15 15 00 00 00 E8 01 00 00 00 C3 "
            + "48 8B C1 48 01 D0 C3 "
            + "0A 00 00 00 00 00 00 00 14 00 00 00 00 00 00 00"),
        (
            "imagen 7.2",
            "bucleDemo.fasm",
            0x00,
            "31 C0 31 C9 48 8B 15 0C 00 00 00 48 01 C8 48 FF C1 48 39 D1 72 F5 C3 "
            + "05 00 00 00 00 00 00 00"),
        (
            "imagen 7.3",
            "serialBareMetal.fasm",
            0x00,
            "FA BA F8 03 00 00 8A 05 02 00 00 00 EE F4 41"),
        (
            "imagen con entrada reordenada",
            "entradaTardia.fasm",
            0x00,
            "31 C0 C3 31 C0 C3"),
        (
            "imagen copy con extensión a ceros",
            "copyExtiende.fasm",
            0x00,
            "48 0F B6 C1 66 0F B6 CA 48 0F B7 C2 8B C1 "
            + "48 0F B6 05 0C 00 00 00 8B 05 07 00 00 00 8A C1 48 8B CA C3 "
            + "AB 05 00 00 00"),
        (
            "imagen flowLoop REX.W (48 E2)",
            "bucleLoop.fasm",
            0x00,
            "31 C0 48 8B 0D 07 00 00 00 48 FF C0 48 E2 FA C3 04 00 00 00 00 00 00 00"),
        (
            "imagen miembros de .data",
            "simbolosMiembros.fasm",
            0x00,
            "49 C7 C3 04 00 00 00 4C 8D 0D 26 00 00 00 4D 8B D1 "
            + "4C 0F B7 05 1B 00 00 00 8B 15 15 00 00 00 48 0F B6 0D 0D 00 00 00 "
            + "48 8B C2 4C 01 C0 4C 01 D8 48 01 C8 C3 2E 2C 40 21"),
        (
            "imagen bitExtract + add(bit:N) (SHRX VEX)",
            "bitExtractDemo.fasm",
            0x00,
            "4C 8B 15 11 00 00 00 45 31 C9 C4 C2 B3 F7 C2 48 0F B6 C0 "
            + "48 83 C0 08 C3 EF CD AB 90 78 56 34 12"),
        (
            "imagen bitExtract serie COM1",
            "bitExtractSerial.fasm",
            0x00,
            "FA BA F8 03 00 00 48 C7 C1 04 00 00 00 8B 1D 15 00 00 00 45 31 C9 C4 E2 B3 F7 C3 "
            + "48 0F B6 C0 EE 49 83 C1 08 48 E2 EF F4 68 6F 6C 61"),
        (
            "imagen E/S por puertos (IN/OUT, 12 variantes)",
            "portIoDemo.fasm",
            0x00,
            "FA BA F8 03 00 00 66 BA F8 02 31 C0 E6 20 66 E7 20 E7 20 EE 66 EF EF "
            + "E4 60 66 E5 60 E5 60 EC 66 ED ED F4"),
        (
            "imagen test explícito (registros, inmediatos y REX)",
            "testExplicito.fasm",
            0x00,
            "31 C0 31 C9 45 31 C0 48 85 C0 84 C0 66 85 C0 85 C0 84 E4 84 C8 "
            + "A8 20 A8 01 41 F6 C0 20 66 A9 20 00 66 F7 C1 20 00 A9 00 00 00 80 "
            + "48 A9 00 00 00 40 48 F7 C1 00 00 00 40 A9 00 00 00 80 F7 C1 00 00 00 80 C3"),
        (
            "imagen compare explícito (anchos 8/16/32/64 y REX)",
            "compareExplicito.fasm",
            0x00,
            "31 C0 31 C9 31 D2 45 31 C0 40 8A E0 38 C8 38 EC 41 38 E0 "
            + "66 39 C8 39 C8 48 39 D1 C3"),
        (
            "imagen add unificado (ADD/ADC, anchos, acumuladores e inmediatos; contrastada con NASM)",
            "addExplicito.fasm",
            0x00,
            "31 C0 31 C9 31 D2 45 31 C0 40 8A E0 48 01 C8 01 C8 66 01 C8 "
            + "00 C8 00 EC 41 00 E0 48 11 C8 11 C8 66 11 C8 10 C8 10 EC 41 10 E0 "
            + "48 83 C0 08 48 83 C1 7F 48 05 00 04 00 00 48 81 C1 00 04 00 00 "
            + "83 C0 08 05 00 04 00 00 81 C1 FF FF FF 7F 66 83 C0 08 66 05 00 04 "
            + "66 81 C1 FF FF 04 C8 80 C1 C8 80 C4 FF 41 80 C0 FF 48 83 C0 08 "
            + "48 83 D0 08 48 83 D2 7F 48 15 00 04 00 00 48 81 D1 00 04 00 00 "
            + "83 D0 08 81 D1 00 04 00 00 66 15 00 04 14 C8 80 D1 C8 48 83 D2 00 "
            + "14 00 48 83 D0 08 C3 68 6F 6C 61 00 00 00 00"),
    ];

    /// <summary>Caso negativo de layout: <c>LOOP</c> no admite forma cercana.</summary>
    private const string LoopOverflowSample = "bucleLargo.fasm";

    private static readonly (string Title, string File, string DiagnosticId, int Line, int Column)[] NegativeSamples =
    [
        ("negativo 1: dato duro", "datoDuro.fasm", "FASM2007", 7, 31),
        ("negativo 2: nombre legacy", "nombreLegacy.fasm", "FASM3012", 7, 21),
        ("negativo 3: corchetes retirados", "memoriaSinCapacidad.fasm", "FASM3026", 7, 22),
        ("negativo 4: entrada invalidada", "entradaInvalidada.fasm", "FASM5003", 9, 21),
        ("negativo 5: copy a registro más angosto", "copyDestinoAngosto.fasm", "FASM3022", 7, 33),
        ("negativo 6: copy con fuente .data más ancha", "copyCapacidadInsuficiente.fasm", "FASM3022", 10, 33),
        ("negativo 7: copyUnsigned retirado", "copyUnsignedRetirado.fasm", "FASM3012", 7, 26),
        ("negativo 8: puerto OUT legacy", "puertoLegacyOut.fasm", "FASM3012", 7, 21),
        ("negativo 9: puerto IN legacy", "puertoLegacyIn.fasm", "FASM3012", 7, 21),
        ("negativo 10: flowLoop sin tupla de efectos", "bucleSinTuple.fasm", "FASM4001", 7, 21),
        ("negativo 11: flowLoop con efecto inválido", "bucleEfectoInvalido.fasm", "FASM4001", 7, 27),
        ("negativo 12: flowLoop sin cargar gpr1", "bucleSinCargar.fasm", "FASM5006", 8, 27),
        ("negativo 13: flowLoop sobre gpr1 invalidado", "bucleSobreInvalidado.fasm", "FASM5003", 10, 27),
        ("negativo 14: Ipr legacy", "nombreLegacyIpr.fasm", "FASM3012", 7, 31),
        ("negativo 15: Frf legacy", "nombreLegacyFrf.fasm", "FASM3012", 7, 21),
        ("negativo 16: miembro de .data inválido", "miembroInvalido.fasm", "FASM2021", 10, 38),
        ("negativo 17: .length sin .value", "lengthSinValue.fasm", "FASM2021", 10, 38),
        ("negativo 18: posición fuera de capacidad", "posicionFuera.fasm", "FASM3027", 10, 41),
        ("negativo 19: puerto desconocido", "puertoDesconocido.fasm", "FASM2013", 8, 48),
        ("negativo 20: Port[...] retirado", "puertoLegacy.fasm", "FASM3026", 7, 21),
        ("negativo 21: loadAddress retirado", "loadAddressRetirado.fasm", "FASM3012", 10, 26),
        ("negativo 22: magnitud legacy Bit/Byte", "magnitudLegacy.fasm", "FASM3012", 7, 36),
        ("negativo 23: bitExtract con ancho inválido", "bitExtractAnchoInvalido.fasm", "FASM3024", 7, 37),
        ("negativo 24: bitExtract con operando no completo", "bitExtractOperandoInvalido.fasm", "FASM4001", 7, 21),
        ("negativo 25: add(bit:N) fuera de rango en :64", "addInmediatoFuera.fasm", "FASM3024", 8, 101),
        ("negativo 26: puerto de 2 bytes directo en address", "portDosBytesEnAddress.fasm", "FASM4001", 8, 43),
        ("negativo 27: address distinto de gpr2:16", "portAddressInvalido.fasm", "FASM4001", 8, 43),
        ("negativo 28: dato fuera del acumulador", "portDatoInvalido.fasm", "FASM4001", 8, 59),
        ("negativo 29: dirección gpr2:16 sin cargar", "portDireccionSinCargar.fasm", "FASM5006", 8, 43),
        ("negativo 30: dirección invalidada tras flowCall", "portDireccionInvalidada.fasm", "FASM5003", 11, 43),
    ];

    private static int Main(string[] args)
    {
        if (args.Length > 1)
        {
            Console.Error.WriteLine("Uso: FluentASM.Sample [ruta.fasm]");
            Console.Error.WriteLine("  Sin argumentos valida los ejemplos de FLUENT_SYNTAX_X64.md §7 y el error intencional.");
            return 2;
        }

        if (args.Length == 1 && string.Equals(args[0], "--test-0040", StringComparison.Ordinal))
        {
            return RunTest0040Suite();
        }

        if (args.Length == 1 && string.Equals(args[0], "--test-0043", StringComparison.Ordinal))
        {
            return RunTest0043Suite();
        }

        if (args.Length == 1 && string.Equals(args[0], "--test-0046", StringComparison.Ordinal))
        {
            return RunTest0046Suite();
        }

        return args.Length == 1
            ? AnalyzeFile(Path.GetFullPath(args[0]), showTokens: true)
            : RunSuite();
    }

    private static int RunTest0040Suite()
    {
        var directory = ResolveSamplesDirectory();
        if (directory is null)
        {
            Console.Error.WriteLine("No se encontró el directorio 'samples'.");
            return 2;
        }

        int diagnosticFailures = CheckTestDiagnostics();
        var image = ImageSamples.Single(sample => sample.File == "testExplicito.fasm");
        int imageFailures = CheckImage(
            Path.Combine(directory, image.File),
            image.EntryOffset,
            image.Hex);
        var (bootFailures, _) = CheckTestSerialBoot(directory);
        return diagnosticFailures + imageFailures + bootFailures == 0 ? 0 : 1;
    }

    private static int RunTest0043Suite()
    {
        var directory = ResolveSamplesDirectory();
        if (directory is null)
        {
            Console.Error.WriteLine("No se encontró el directorio 'samples'.");
            return 2;
        }

        int diagnosticFailures = CheckCompareDiagnostics();
        var image = ImageSamples.Single(sample => sample.File == "compareExplicito.fasm");
        int imageFailures = CheckImage(
            Path.Combine(directory, image.File),
            image.EntryOffset,
            image.Hex);
        return diagnosticFailures + imageFailures == 0 ? 0 : 1;
    }

    private static int RunTest0046Suite()
    {
        var directory = ResolveSamplesDirectory();
        if (directory is null)
        {
            Console.Error.WriteLine("No se encontró el directorio 'samples'.");
            return 2;
        }

        int diagnosticFailures = CheckAddDiagnostics();
        int imageFailures = 0;
        foreach (var file in new[] { "addExplicito.fasm", "addDemo.fasm", "bucleDemo.fasm" })
        {
            var image = ImageSamples.FirstOrDefault(sample => sample.File == file);
            if (image.File is not null && image.Hex.Length > 0)
            {
                imageFailures += CheckImage(Path.Combine(directory, image.File), image.EntryOffset, image.Hex);
            }
        }

        return diagnosticFailures + imageFailures == 0 ? 0 : 1;
    }

    private static int RunSuite()
    {
        var directory = ResolveSamplesDirectory();
        if (directory is null)
        {
            Console.Error.WriteLine(
                "No se encontró el directorio 'samples' junto al ejecutable ni en el árbol del repositorio.");
            return 2;
        }

        Console.WriteLine("FluentASM.Sample — validación de M1 (lexer + parser) + M2 (semántica) + M3 (imagen .x64)");
        Console.WriteLine($"Ejemplos: {directory}");

        var validFailures = 0;
        foreach (var (section, file) in ValidSamples)
        {
            WriteSeparator($"{section} válido", file);
            if (AnalyzeFile(Path.Combine(directory, file), showTokens: false) != 0)
            {
                validFailures++;
            }
        }

        var errorFailures = 0;
        foreach (var (title, file) in ErrorSamples)
        {
            WriteSeparator(title, file);
            if (CheckIntentionalError(Path.Combine(directory, file)) != 0)
            {
                errorFailures++;
            }
        }

        var negativeFailures = 0;
        foreach (var (title, file, id, line, column) in NegativeSamples)
        {
            WriteSeparator(title, file);
            if (CheckExpectedDiagnostic(Path.Combine(directory, file), id, line, column) != 0)
            {
                negativeFailures++;
            }
        }

        negativeFailures += CheckTestDiagnostics();
        negativeFailures += CheckCompareDiagnostics();
        negativeFailures += CheckAddDiagnostics();

        var scaffoldFailures = CheckScaffolding();
        var imageFailures = CheckImages(directory);

        var workspaceFailures = CheckWorkspacePublication();

        WriteBanner("M4 (Ejecución real)");
        var executionFailures = CheckExecution(directory);
        var (bootFailures, qemuStatus) = CheckBootImage(directory);
        var (bitExtractBootFailures, bitExtractQemuStatus) = CheckBitExtractBoot(directory);
        var (testBootFailures, testQemuStatus) = CheckTestSerialBoot(directory);
        bootFailures += bitExtractBootFailures + testBootFailures;

        Console.WriteLine();
        Console.WriteLine(new string('=', 72));
        if (validFailures == 0
            && errorFailures == 0
            && negativeFailures == 0
            && scaffoldFailures == 0
            && imageFailures == 0
            && workspaceFailures == 0
            && executionFailures == 0
            && bootFailures == 0)
        {
            var qemuSummary = (qemuStatus, bitExtractQemuStatus, testQemuStatus) switch
            {
                (QemuStatus.Verified, QemuStatus.Verified, QemuStatus.Verified) =>
                    "arranques reales en QEMU con -cpu max ('A', 'hola' y fin por NUL vía test por COM1)",
                _ when qemuStatus is QemuStatus.Skipped
                    || bitExtractQemuStatus is QemuStatus.Skipped
                    || testQemuStatus is QemuStatus.Skipped =>
                    "QEMU no instalado: rutas y comandos impresos para probar las .img",
                _ => "arranques reales en QEMU con -cpu max",
            };

            Console.WriteLine(
                $"RESUMEN: {ValidSamples.Length}/{ValidSamples.Length} ejemplos válidos con 0 diagnósticos; "
                + $"{ErrorSamples.Length}/{ErrorSamples.Length} errores sintácticos con posición exacta y AST parcial; "
                + $"{NegativeSamples.Length}/{NegativeSamples.Length} casos negativos M2 con diagnóstico y posición exactos; "
                + "1/1 creación de proyecto simple y workspace con plantillas deterministas y sin sobrescritura; "
                + $"{ImageSamples.Length}/{ImageSamples.Length} imágenes byte a byte deterministas "
                + "(entrada en 0 y sin relleno) y 1/1 desbordamiento de LOOP detectado; "
                + "1/1 workspace publicado con mapa coherente y sin artefactos en las partes; "
                + $"{ExecutionSamples.Length}/{ExecutionSamples.Length} rutinas ejecutadas en memoria con el gpr0 esperado; "
                + "1/1 imagen bare metal rechazada; "
                + $"3/3 imágenes .img booteables deterministas; {qemuSummary}.");
            return 0;
        }

        Console.WriteLine(
            $"RESUMEN: {validFailures} ejemplo(s) válido(s) con diagnósticos inesperados, "
            + $"{errorFailures} fallo(s) en el error sintáctico, "
            + $"{negativeFailures} fallo(s) en los casos negativos M2, "
            + $"{scaffoldFailures} fallo(s) en la creación de proyectos, "
            + $"{imageFailures} fallo(s) en la emisión de la imagen .x64, "
            + $"{workspaceFailures} fallo(s) en la publicación del workspace, "
            + $"{executionFailures} fallo(s) en la ejecución en memoria y "
            + $"{bootFailures} fallo(s) en la imagen de arranque o en QEMU.");
        return 1;
    }

    private static int AnalyzeFile(string path, bool showTokens)
    {
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"No se encontró el archivo '{path}'.");
            return 2;
        }

        var text = File.ReadAllText(path);
        var lexResult = Lexer.Tokenize(text, path);
        var parseResult = Parser.Parse(lexResult);
        var semanticResult = SemanticAnalyzer.Analyze(parseResult.Root, parseResult.Diagnostics);
        var errors = CountErrors(parseResult);

        Console.WriteLine($"Archivo: {path}");
        Console.WriteLine();

        if (showTokens)
        {
            foreach (var token in lexResult.Tokens)
            {
                Console.WriteLine(
                    $"{token.Location.Line,4}:{token.Location.Column,-4} {token.Kind,-13} {Describe(token)}");
            }

            Console.WriteLine();
        }

        Console.WriteLine(
            $"Resumen AST: proyecto '{parseResult.Root.ProjectName?.Text ?? "<sin nombre>"}', "
            + $"{parseResult.Root.Data?.Definitions.Count ?? 0} dato(s), "
            + $"{parseResult.Root.Execute?.Routines.Count ?? 0} rutina(s), "
            + (parseResult.Root.Initialize is null ? "sin .initialize()." : "'.initialize()' presente."));
        Console.WriteLine();
        Console.WriteLine("AST:");
        Console.WriteLine(AstDumper.Dump(parseResult.Root));
        Console.WriteLine();
        WriteSemanticSummary(semanticResult);
        Console.WriteLine();
        Console.WriteLine(
            $"{lexResult.Tokens.Count} tokens, {parseResult.Diagnostics.Count} diagnósticos ({errors} errores).");

        foreach (var diagnostic in parseResult.Diagnostics)
        {
            Console.Error.WriteLine(Format(diagnostic));
        }

        if (errors == 0)
        {
            Console.WriteLine("RESULTADO: OK — AST generado y análisis semántico sin errores.");
            return 0;
        }

        Console.WriteLine($"RESULTADO: FALLO — {errors} error(es) léxico(s), sintáctico(s) o semántico(s).");
        return 1;
    }

    private static int CheckIntentionalError(string path)
    {
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"No se encontró el archivo '{path}'.");
            return 1;
        }

        var text = File.ReadAllText(path);
        var parseResult = Parser.Parse(Lexer.Tokenize(text, path));
        _ = SemanticAnalyzer.Analyze(parseResult.Root, parseResult.Diagnostics);
        var errors = parseResult.Diagnostics
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();

        Console.WriteLine($"Archivo: {path}");
        Console.WriteLine();
        Console.WriteLine("AST parcial:");
        Console.WriteLine(AstDumper.Dump(parseResult.Root));
        Console.WriteLine();
        Console.WriteLine($"{parseResult.Diagnostics.Count} diagnósticos ({errors.Count} errores).");

        foreach (var diagnostic in parseResult.Diagnostics)
        {
            Console.WriteLine(Format(diagnostic));
        }

        var syntaxError = errors.FirstOrDefault(
            diagnostic => diagnostic.Id.StartsWith("FASM1", StringComparison.Ordinal));

        if (syntaxError is null)
        {
            Console.WriteLine("RESULTADO: FALLO — no se emitió ningún diagnóstico FASM1xxx.");
            return 1;
        }

        if (syntaxError.Span is not { Length: > 0 } span)
        {
            Console.WriteLine("RESULTADO: FALLO — el diagnóstico no tiene un span válido.");
            return 1;
        }

        if (syntaxError.Location is not { } location)
        {
            Console.WriteLine("RESULTADO: FALLO — el diagnóstico no tiene posición.");
            return 1;
        }

        var wholeFile = errors.FirstOrDefault(
            diagnostic => diagnostic.Span is { } candidate
                && candidate.Start == 0
                && candidate.End == text.Length);
        if (wholeFile is not null)
        {
            Console.WriteLine(
                $"RESULTADO: FALLO — {wholeFile.Id} abarca el archivo completo "
                + $"(span 0..{text.Length}) en lugar de la línea editada.");
            return 1;
        }

        var expected = ComputePosition(text, span.Start);
        Console.WriteLine();
        WriteCaret(text, location, span);
        Console.WriteLine(
            $"Diagnóstico: {syntaxError.Id} en línea {location.Line}, columna {location.Column}, "
            + $"span {span.Start}..{span.End} (longitud {span.Length}).");

        if (expected != (location.Line, location.Column))
        {
            Console.WriteLine(
                $"RESULTADO: FALLO — el span empieza en línea {expected.Line}, columna {expected.Column}.");
            return 1;
        }

        if (parseResult.Root.ProjectName is null
            || parseResult.Root.Execute is null
            || parseResult.Root.Initialize is null)
        {
            Console.WriteLine("RESULTADO: FALLO — el AST parcial perdió el nombre, .execute(...) o .initialize().");
            return 1;
        }

        if (parseResult.Root.Execute.Routines.Count == 0)
        {
            Console.WriteLine("RESULTADO: FALLO — el AST parcial perdió las rutinas de .execute(...).");
            return 1;
        }

        Console.WriteLine(
            "RESULTADO: OK — error detectado con posición exacta y AST parcial utilizable.");
        return 0;
    }

    private static void WriteSemanticSummary(SemanticResult result)
    {
        var symbols = result.Symbols;
        Console.WriteLine("Resumen semántico:");
        Console.WriteLine(
            $"  Símbolos .data: {symbols.DataSymbols.Count}, rutinas: {symbols.Routines.Count}, "
            + $"etiquetas locales: {symbols.LabelCount}.");

        foreach (var data in symbols.DataSymbols)
        {
            Console.WriteLine(
                $"  data {data.Name}: capacidad {data.Capacity.Display} ({data.BitSize} bits, {data.ByteSize} byte(s)).");
        }

        foreach (var routine in symbols.Routines)
        {
            var parameters = routine.Parameters.Count == 0
                ? "sin parámetros"
                : string.Join(
                    ", ",
                    routine.Parameters.Select(parameter => $"{parameter.Name} -> gpr{parameter.RegisterIndex}"));
            var returns = routine.Returns is { } returnsReference
                ? returnsReference.Display
                : "sin retorno declarado";
            Console.WriteLine($"  rutina {routine.DisplayName}: {parameters}; retorno {returns}.");
        }

        Console.WriteLine(
            $"  Diagnósticos semánticos: {result.Diagnostics.Count} "
            + $"({(result.Success ? "0 errores" : "con errores")}), "
            + $"contratos flowCall verificados: {result.ContractsVerified}.");
    }

    private static int CheckTestDiagnostics()
    {
        WriteBanner("FASM 0040 — diagnósticos de test explícito");
        const string flags = "(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test";
        var cases = new (string Title, string Body, string ExpectedId)[]
        {
            ("sintaxis legacy", $"gpr0.copy(defaultValue)\\n                    gpr0.test(gpr0)\\n                    ipr.flowStackJump()", DiagnosticIds.LegacyName),
            ("tupla receptora incompleta", $"gpr0.copy(defaultValue)\\n                    (frf.zero).test(gpr0)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("mask sin value", $"gpr0.copy(defaultValue)\\n                    {flags}(mask gpr0)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("anchos incompatibles", $"gpr0.copy(defaultValue)\\n                    gpr1.copy(defaultValue)\\n                    {flags}(value gpr0:8 mask gpr1:16)\\n                    ipr.flowStackJump()", DiagnosticIds.WidthMismatch),
            ("bit fuera de rango de byte", $"gpr0.copy(defaultValue)\\n                    {flags}(value gpr0:8 mask bit:8)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidMagnitude),
            ("bit 32 no representable en 64 bits", $"gpr0.copy(defaultValue)\\n                    {flags}(value gpr0 mask bit:32)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidMagnitude),
            ("conflicto AH + REX", $"gpr0.copy(defaultValue)\\n                    gpr8.copy(defaultValue)\\n                    {flags}(value gpr0:8..15 mask gpr8:8)\\n                    ipr.flowStackJump()", DiagnosticIds.High8Low8Conflict),
            ("registro no cargado", $"{flags}(gpr0)\\n                    ipr.flowStackJump()", DiagnosticIds.CallInputNotLoaded),
            ("máscara no cargada", $"gpr0.copy(defaultValue)\\n                    {flags}(value gpr0 mask gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.CallInputNotLoaded),
            ("AF indefinida después de test", $"gpr0.copy(defaultValue)\\n                    {flags}(gpr0)\\n                    ipr.flowJump(@fin if frf.adjust)\\n                @fin:\\n                    ipr.flowStackJump()", DiagnosticIds.UndefinedFlag),
        };

        var failures = 0;
        foreach (var (title, body, expectedId) in cases)
        {
            string normalizedBody = body.Replace("\\n", Environment.NewLine, StringComparison.Ordinal);
            var source = $$"""
                testDiagnostic
                    .execute(ex -> {
                        ex.routines(rt -> {
                            rt.define(d -> {
                                d.id(main)
                                d.run(() -> {
                {{normalizedBody}}
                                })
                            })
                        })
                    })
                    .initialize()
                """;
            var parse = Parser.Parse(Lexer.Tokenize(source, $"<test-{title}>"));
            _ = SemanticAnalyzer.Analyze(parse.Root, parse.Diagnostics);
            bool found = parse.Diagnostics.Any(diagnostic => diagnostic.Id == expectedId);
            Console.WriteLine($"  {(found ? "OK" : "FALLO")} — {title}: esperado {expectedId}; recibido {string.Join(", ", parse.Diagnostics.Select(diagnostic => diagnostic.Id + ": " + diagnostic.Message).Distinct())}.");
            if (!found)
            {
                failures++;
            }
        }

        var invalidatedSource = """
            testInvalidated
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr1.copy(defaultValue)
                                ipr.flowCall(c -> c.target(consume).inputs(gpr1))
                                (frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(gpr1)
                                ipr.flowStackJump()
                            })
                        })
                        rt.define(d -> {
                            d.id(consume)
                            d.run((arg<byte:8>) -> {
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var invalidatedParse = Parser.Parse(Lexer.Tokenize(invalidatedSource, "<test-invalidated>"));
        _ = SemanticAnalyzer.Analyze(invalidatedParse.Root, invalidatedParse.Diagnostics);
        bool invalidatedFound = invalidatedParse.Diagnostics.Any(diagnostic => diagnostic.Id == DiagnosticIds.InvalidatedInputRead);
        Console.WriteLine($"  {(invalidatedFound ? "OK" : "FALLO")} — operando invalidado tras flowCall: esperado {DiagnosticIds.InvalidatedInputRead}; recibido {string.Join(", ", invalidatedParse.Diagnostics.Select(diagnostic => diagnostic.Id).Distinct())}.");
        if (!invalidatedFound)
        {
            failures++;
        }

        var definedFlagsSource = $$"""
            testDefinedFlags
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr0.copy(defaultValue)
                                {{flags}}(gpr0)
                                ipr.flowJump(@fin if frf.carry)
                                ipr.flowJump(@fin if frf.overflow)
                            @fin:
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var definedFlagsParse = Parser.Parse(Lexer.Tokenize(definedFlagsSource, "<test-defined-flags>"));
        _ = SemanticAnalyzer.Analyze(definedFlagsParse.Root, definedFlagsParse.Diagnostics);
        bool flagsAreDefined = definedFlagsParse.Diagnostics.All(diagnostic => diagnostic.Id != DiagnosticIds.UndefinedFlag);
        Console.WriteLine($"  {(flagsAreDefined ? "OK" : "FALLO")} — CF y OF quedan definidas en cero tras test (sin FASM4012).");
        if (!flagsAreDefined)
        {
            failures++;
        }

        return failures;
    }

    /// <summary>
    /// FASM 0043 — diagnósticos y contratos de <c>compare</c> explícito sobre
    /// <c>frf</c>: forma retirada <c>gprN.compare(...)</c>, tupla canónica,
    /// operandos, anchos, conflicto REX, carga e invalidación, miembros de
    /// <c>.data</c> fuera de <c>copy</c> y <c>with</c> como palabra contextual.
    /// </summary>
    private static int CheckCompareDiagnostics()
    {
        WriteBanner("FASM 0043 — diagnósticos de compare explícito");
        const string flags = "(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare";
        var cases = new (string Title, string Body, string ExpectedId)[]
        {
            ("sintaxis legacy", $"gpr0.copy(defaultValue)\\n                    gpr1.copy(defaultValue)\\n                    gpr1.compare(gpr2)\\n                    ipr.flowStackJump()", DiagnosticIds.LegacyName),
            ("tupla receptora incompleta", $"gpr0.copy(defaultValue)\\n                    gpr1.copy(defaultValue)\\n                    (frf.zero; frf.carry).compare(gpr0 with gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("tupla reordenada", $"gpr0.copy(defaultValue)\\n                    gpr1.copy(defaultValue)\\n                    (frf.carry; frf.zero; frf.overflow; frf.parity; frf.adjust).compare(gpr0 with gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("un solo operando", $"gpr0.copy(defaultValue)\\n                    {flags}(gpr0)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("operandos con coma", $"gpr0.copy(defaultValue)\\n                    gpr1.copy(defaultValue)\\n                    {flags}(gpr0, gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("anchos incompatibles", $"gpr0.copy(defaultValue)\\n                    gpr1.copy(defaultValue)\\n                    {flags}(gpr0:32 with gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.WidthMismatch),
            ("conflicto AH + REX", $"gpr0.copy(defaultValue)\\n                    gpr8.copy(defaultValue)\\n                    {flags}(gpr0:8..15 with gpr8:8)\\n                    ipr.flowStackJump()", DiagnosticIds.High8Low8Conflict),
            ("registro no cargado", $"{flags}(gpr1 with gpr2)\\n                    ipr.flowStackJump()", DiagnosticIds.CallInputNotLoaded),
        };

        var failures = 0;
        foreach (var (title, body, expectedId) in cases)
        {
            failures += CheckDiagnosticCase(title, body, expectedId);
        }

        // Miembro de .data usado como operando de compare (fuera de copy).
        string dataValueSource = $$"""
            compareValue
                .data(dt -> {
                    dt.define<byte:8>(d -> d.id(limite).value(5))
                })
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr0.copy(defaultValue)
                                gpr1.copy(limite.value)
                                {{flags}}(gpr0 with limite.value)
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var dataValueParse = Parser.Parse(Lexer.Tokenize(dataValueSource, "<compare-value>"));
        _ = SemanticAnalyzer.Analyze(dataValueParse.Root, dataValueParse.Diagnostics);
        bool dataValueFound = dataValueParse.Diagnostics.Any(diagnostic => diagnostic.Id == DiagnosticIds.InvalidVerb);
        Console.WriteLine(
            $"  {(dataValueFound ? "OK" : "FALLO")} — .value fuera de copy: esperado {DiagnosticIds.InvalidVerb}; "
            + $"recibido {string.Join(", ", dataValueParse.Diagnostics.Select(diagnostic => diagnostic.Id + ": " + diagnostic.Message).Distinct())}.");
        if (!dataValueFound)
        {
            failures++;
        }

        // Operando invalidado tras ipr.flowCall(...) (FASM5003).
        string invalidatedSource = """
            compareInvalidated
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr0.copy(defaultValue)
                                gpr1.copy(defaultValue)
                                gpr2.copy(defaultValue)
                                ipr.flowCall(c -> c.target(consume).inputs(gpr1))
                                (frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(gpr1 with gpr2)
                                ipr.flowStackJump()
                            })
                        })
                        rt.define(d -> {
                            d.id(consume)
                            d.run((arg<byte:8>) -> {
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var invalidatedParse = Parser.Parse(Lexer.Tokenize(invalidatedSource, "<compare-invalidated>"));
        _ = SemanticAnalyzer.Analyze(invalidatedParse.Root, invalidatedParse.Diagnostics);
        bool invalidatedFound = invalidatedParse.Diagnostics.Any(diagnostic => diagnostic.Id == DiagnosticIds.InvalidatedInputRead);
        Console.WriteLine(
            $"  {(invalidatedFound ? "OK" : "FALLO")} — operando invalidado tras flowCall: esperado {DiagnosticIds.InvalidatedInputRead}; "
            + $"recibido {string.Join(", ", invalidatedParse.Diagnostics.Select(diagnostic => diagnostic.Id).Distinct())}.");
        if (!invalidatedFound)
        {
            failures++;
        }

        // 'with' sigue siendo un identificador de usuario válido fuera de compare.
        string withIdentifierSource = """
            withUsuario
                .data(dt -> {
                    dt.define<byte:8>(d -> d.id(with).value(5))
                })
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(conWith)
                            d.run((entrada<byte:8>) -> {
                                gpr0.copy(entrada)
                                gpr1.copy(with.value)
                                ipr.flowStackJump()
                            })
                        })
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr1.copy(defaultValue)
                                ipr.flowCall(c -> c.target(conWith).inputs(gpr1))
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var withIdentifierParse = Parser.Parse(Lexer.Tokenize(withIdentifierSource, "<with-usuario>"));
        _ = SemanticAnalyzer.Analyze(withIdentifierParse.Root, withIdentifierParse.Diagnostics);
        bool withIdentifierClean = withIdentifierParse.Diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error);
        Console.WriteLine(
            $"  {(withIdentifierClean ? "OK" : "FALLO")} — 'with' como identificador de usuario (dato y rutina) compila sin errores; "
            + $"recibido {string.Join(", ", withIdentifierParse.Diagnostics.Select(diagnostic => diagnostic.Id + ": " + diagnostic.Message).Distinct())}.");
        if (!withIdentifierClean)
        {
            failures++;
        }

        // AF queda definida tras compare (a diferencia de test): leer frf.adjust no emite FASM4012.
        string definedFlagsSource = $$"""
            compareDefinedFlags
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr0.copy(defaultValue)
                                gpr1.copy(defaultValue)
                                {{flags}}(gpr0 with gpr1)
                                ipr.flowJump(@fin if frf.adjust)
                                ipr.flowJump(@fin if frf.carry)
                                ipr.flowJump(@fin if frf.overflow)
                                ipr.flowJump(@fin if frf.parity)
                            @fin:
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var definedFlagsParse = Parser.Parse(Lexer.Tokenize(definedFlagsSource, "<compare-defined-flags>"));
        _ = SemanticAnalyzer.Analyze(definedFlagsParse.Root, definedFlagsParse.Diagnostics);
        bool flagsAreDefined = definedFlagsParse.Diagnostics.All(diagnostic => diagnostic.Id != DiagnosticIds.UndefinedFlag);
        Console.WriteLine($"  {(flagsAreDefined ? "OK" : "FALLO")} — ZF, CF, OF, PF y AF quedan definidas tras compare (sin FASM4012).");
        if (!flagsAreDefined)
        {
            failures++;
        }

        return failures;
    }

    /// <summary>
    /// FASM 0046 — diagnósticos y contratos de <c>add</c> unificado (<c>ADD</c>
    /// y <c>ADC</c>): formas retiradas, tupla física, palabra contextual
    /// <c>plus</c>, rangos inmediatos, anchos, conflicto REX, protección de
    /// <c>Stack</c>, banderas definidas e invalidación/carga de operandos.
    /// </summary>
    private static int CheckAddDiagnostics()
    {
        WriteBanner("FASM 0046 — diagnósticos de add unificado");
        const string f = "frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust";
        const string init = "gpr0.copy(defaultValue)\\n                    gpr1.copy(defaultValue)\\n                    gpr2.copy(defaultValue)\\n                    gpr8.copy(defaultValue)";
        var cases = new (string Title, string Body, string ExpectedId)[]
        {
            ("sintaxis legacy gprN.add", $"{init}\\n                    gpr0.add(gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.LegacyName),
            ("sintaxis legacy addWithCarry", $"{init}\\n                    gpr0.addWithCarry(gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.LegacyName),
            ("tupla incompleta", $"{init}\\n                    (gpr0; frf.zero; frf.carry).add(gpr0 plus gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("tupla reordenada", $"{init}\\n                    (gpr0; frf.carry; frf.zero; frf.overflow; frf.parity; frf.adjust).add(gpr0 plus gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("falta plus (coma)", $"{init}\\n                    (gpr0; {f}).add(gpr0, gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("op1 distinto de dst", $"{init}\\n                    (gpr0; {f}).add(gpr1 plus gpr2)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("frf.carry fuera de posición final", $"{init}\\n                    (gpr0; {f}).add(gpr0 plus frf.carry plus gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("defaultValue sin plus frf.carry", $"{init}\\n                    (gpr0; {f}).add(gpr0 plus defaultValue)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("gpr4 / Stack en add", $"{init}\\n                    (gpr4; {f}).add(gpr4 plus gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidVerb),
            ("byte:N en add", $"{init}\\n                    (gpr0; {f}).add(gpr0 plus byte:1)\\n                    ipr.flowStackJump()", DiagnosticIds.ByteContextExpected),
            ("anchos incompatibles", $"{init}\\n                    (gpr0:32; {f}).add(gpr0:32 plus gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.WidthMismatch),
            ("conflicto AH + REX", $"{init}\\n                    (gpr0:8..15; {f}).add(gpr0:8..15 plus gpr8:8)\\n                    ipr.flowStackJump()", DiagnosticIds.High8Low8Conflict),
            ("bit:0 en ADD", $"{init}\\n                    (gpr0; {f}).add(gpr0 plus bit:0)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidMagnitude),
            ("bit:2147483648 en :64", $"{init}\\n                    (gpr0; {f}).add(gpr0 plus bit:2147483648)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidMagnitude),
            ("bit:256 en :8", $"{init}\\n                    (gpr0:8; {f}).add(gpr0:8 plus bit:256)\\n                    ipr.flowStackJump()", DiagnosticIds.InvalidMagnitude),
            ("plus frf.carry tras divide", $"{init}\\n                    gpr3.copy(defaultValue)\\n                    (gpr2;gpr0).divide(gpr3)\\n                    (gpr0; {f}).add(gpr0 plus gpr1 plus frf.carry)\\n                    ipr.flowStackJump()", DiagnosticIds.UndefinedFlag),
            ("frf.carry tras Stack.release", $"{init}\\n                    Stack.reserve(byte:8)\\n                    Stack.release(byte:8)\\n                    (gpr0; {f}).add(gpr0 plus gpr1 plus frf.carry)\\n                    ipr.flowStackJump()", DiagnosticIds.UndefinedFlag),
            ("operando sin cargar", $"(gpr0; {f}).add(gpr0 plus gpr1)\\n                    ipr.flowStackJump()", DiagnosticIds.CallInputNotLoaded),
        };

        var failures = 0;
        foreach (var (title, body, expectedId) in cases)
        {
            failures += CheckDiagnosticCase(title, body, expectedId);
        }

        // Miembro de .data distinto de .value.length en add (fuera de copy).
        string dataValueSource = $$"""
            addValueSource
                .data(dt -> {
                    dt.define<byte:8>(d -> d.id(limite).value(5))
                })
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr0.copy(defaultValue)
                                (gpr0; {{f}}).add(gpr0 plus limite.value)
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var dataValueParse = Parser.Parse(Lexer.Tokenize(dataValueSource, "<add-value-source>"));
        _ = SemanticAnalyzer.Analyze(dataValueParse.Root, dataValueParse.Diagnostics);
        bool dataValueFound = dataValueParse.Diagnostics.Any(diagnostic => diagnostic.Id == DiagnosticIds.InvalidVerb);
        Console.WriteLine(
            $"  {(dataValueFound ? "OK" : "FALLO")} — .value fuera de copy: esperado {DiagnosticIds.InvalidVerb}; "
            + $"recibido {string.Join(", ", dataValueParse.Diagnostics.Select(diagnostic => diagnostic.Id + ": " + diagnostic.Message).Distinct())}.");
        if (!dataValueFound)
        {
            failures++;
        }

        // suma de símbolo.value.length (capacidad declarada en bytes) como inmediato válido.
        string dataLengthSource = $$"""
            addLengthSource
                .data(dt -> {
                    dt.define<byte:8>(d -> d.id(mensaje).value("hola"))
                })
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr0.copy(defaultValue)
                                (gpr0; {{f}}).add(gpr0 plus mensaje.value.length)
                                (gpr0; {{f}}).add(gpr0 plus mensaje.value.length plus frf.carry)
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var dataLengthParse = Parser.Parse(Lexer.Tokenize(dataLengthSource, "<add-length-source>"));
        _ = SemanticAnalyzer.Analyze(dataLengthParse.Root, dataLengthParse.Diagnostics);
        bool dataLengthClean = dataLengthParse.Diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error);
        Console.WriteLine($"  {(dataLengthClean ? "OK" : "FALLO")} — 'símbolo.value.length' válido como inmediato de ADD y ADC; "
            + $"recibido {string.Join(", ", dataLengthParse.Diagnostics.Select(diagnostic => diagnostic.Id + ": " + diagnostic.Message).Distinct())}.");
        if (!dataLengthClean)
        {
            failures++;
        }

        // Operando invalidado tras ipr.flowCall(...) (FASM5003).
        string invalidatedSource = $$"""
            addInvalidated
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr0.copy(defaultValue)
                                gpr1.copy(defaultValue)
                                gpr2.copy(defaultValue)
                                ipr.flowCall(c -> c.target(consume).inputs(gpr1))
                                (gpr0; {{f}}).add(gpr0 plus gpr1)
                                ipr.flowStackJump()
                            })
                        })
                        rt.define(d -> {
                            d.id(consume)
                            d.run((arg<byte:8>) -> {
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var invalidatedParse = Parser.Parse(Lexer.Tokenize(invalidatedSource, "<add-invalidated>"));
        _ = SemanticAnalyzer.Analyze(invalidatedParse.Root, invalidatedParse.Diagnostics);
        bool invalidatedFound = invalidatedParse.Diagnostics.Any(diagnostic => diagnostic.Id == DiagnosticIds.InvalidatedInputRead);
        Console.WriteLine(
            $"  {(invalidatedFound ? "OK" : "FALLO")} — operando invalidado tras flowCall: esperado {DiagnosticIds.InvalidatedInputRead}; "
            + $"recibido {string.Join(", ", invalidatedParse.Diagnostics.Select(diagnostic => diagnostic.Id).Distinct())}.");
        if (!invalidatedFound)
        {
            failures++;
        }

        // 'plus' sigue siendo un identificador de usuario válido fuera de add.
        string plusIdentifierSource = """
            plusUsuario
                .data(dt -> {
                    dt.define<byte:8>(d -> d.id(plus).value(5))
                })
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(conPlus)
                            d.run((entrada<byte:8>) -> {
                                gpr0.copy(entrada)
                                gpr1.copy(plus.value)
                                ipr.flowStackJump()
                            })
                        })
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr1.copy(defaultValue)
                                ipr.flowCall(c -> c.target(conPlus).inputs(gpr1))
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var plusIdentifierParse = Parser.Parse(Lexer.Tokenize(plusIdentifierSource, "<plus-usuario>"));
        _ = SemanticAnalyzer.Analyze(plusIdentifierParse.Root, plusIdentifierParse.Diagnostics);
        bool plusIdentifierClean = plusIdentifierParse.Diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error);
        Console.WriteLine($"  {(plusIdentifierClean ? "OK" : "FALLO")} — 'plus' como identificador de usuario (dato y rutina) compila sin errores; "
            + $"recibido {string.Join(", ", plusIdentifierParse.Diagnostics.Select(diagnostic => diagnostic.Id + ": " + diagnostic.Message).Distinct())}.");
        if (!plusIdentifierClean)
        {
            failures++;
        }

        // Las cinco banderas quedan definidas tras ADD/ADC (sin FASM4012).
        string definedFlagsSource = $$"""
            addDefinedFlags
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
                                gpr0.copy(defaultValue)
                                gpr1.copy(defaultValue)
                                (gpr0; {{f}}).add(gpr0 plus gpr1)
                                ipr.flowJump(@fin if frf.adjust)
                                ipr.flowJump(@fin if frf.carry)
                                ipr.flowJump(@fin if frf.overflow)
                                ipr.flowJump(@fin if frf.parity)
                                ipr.flowJump(@fin if frf.zero)
                            @fin:
                                ipr.flowStackJump()
                            })
                        })
                    })
                })
                .initialize()
            """;
        var definedFlagsParse = Parser.Parse(Lexer.Tokenize(definedFlagsSource, "<add-defined-flags>"));
        _ = SemanticAnalyzer.Analyze(definedFlagsParse.Root, definedFlagsParse.Diagnostics);
        bool flagsAreDefined = definedFlagsParse.Diagnostics.All(diagnostic => diagnostic.Id != DiagnosticIds.UndefinedFlag);
        Console.WriteLine($"  {(flagsAreDefined ? "OK" : "FALLO")} — ZF, CF, OF, PF y AF quedan definidas tras add (sin FASM4012).");
        if (!flagsAreDefined)
        {
            failures++;
        }

        return failures;
    }

    private static int CheckDiagnosticCase(string title, string body, string expectedId)
    {
        string normalizedBody = body.Replace("\\n", Environment.NewLine, StringComparison.Ordinal);
        var source = $$"""
            testDiagnostic
                .execute(ex -> {
                    ex.routines(rt -> {
                        rt.define(d -> {
                            d.id(main)
                            d.run(() -> {
            {{normalizedBody}}
                            })
                        })
                    })
                })
                .initialize()
            """;
        var parse = Parser.Parse(Lexer.Tokenize(source, $"<compare-{title}>"));
        _ = SemanticAnalyzer.Analyze(parse.Root, parse.Diagnostics);
        bool found = parse.Diagnostics.Any(diagnostic => diagnostic.Id == expectedId);
        Console.WriteLine(
            $"  {(found ? "OK" : "FALLO")} — {title}: esperado {expectedId}; "
            + $"recibido {string.Join(", ", parse.Diagnostics.Select(diagnostic => diagnostic.Id + ": " + diagnostic.Message).Distinct())}.");
        return found ? 0 : 1;
    }

    private static int CheckExpectedDiagnostic(string path, string expectedId, int expectedLine, int expectedColumn)
    {
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"No se encontró el archivo '{path}'.");
            return 1;
        }

        var text = File.ReadAllText(path);
        var lexResult = Lexer.Tokenize(text, path);
        var parseResult = Parser.Parse(lexResult);
        var semanticResult = SemanticAnalyzer.Analyze(parseResult.Root, parseResult.Diagnostics);

        Console.WriteLine($"Archivo: {path}");
        Console.WriteLine(
            $"{parseResult.Diagnostics.Count} diagnósticos "
            + $"({CountErrors(parseResult)} errores), {semanticResult.ContractsVerified} contrato(s) verificado(s).");
        Console.WriteLine();

        foreach (var diagnostic in parseResult.Diagnostics)
        {
            Console.WriteLine(Format(diagnostic));
        }

        var expected = parseResult.Diagnostics.FirstOrDefault(
            diagnostic => diagnostic.Id == expectedId
                && diagnostic.Location is { } location
                && location.Line == expectedLine
                && location.Column == expectedColumn);

        if (expected is null)
        {
            Console.WriteLine(
                $"RESULTADO: FALLO — no se emitió {expectedId} en línea {expectedLine}, columna {expectedColumn}.");
            return 1;
        }

        if (expected.Span is not { Length: > 0 } span || expected.Location is not { } exact)
        {
            Console.WriteLine($"RESULTADO: FALLO — {expectedId} no tiene span o posición válidos.");
            return 1;
        }

        var computed = ComputePosition(text, span.Start);
        WriteCaret(text, exact, span);

        var locationMatches = exact.Line == expectedLine && exact.Column == expectedColumn;
        var spanOnLine = computed.Line == expectedLine;
        if (!locationMatches || !spanOnLine)
        {
            Console.WriteLine(
                $"RESULTADO: FALLO — {expectedId} declara línea {exact.Line}, columna {exact.Column}, "
                + $"pero se esperaba línea {expectedLine}, columna {expectedColumn} "
                + $"(span en línea {computed.Line}, columna {computed.Column}).");
            return 1;
        }

        Console.WriteLine(
            $"RESULTADO: OK — {expectedId} detectado en línea {exact.Line}, columna {exact.Column}, "
            + $"span {span.Start}..{span.End}.");
        return 0;
    }

    /// <summary>
    /// Compila a imagen plana los ejemplos de §7 y el caso de entrada tardía, y
    /// comprueba offsets, bytes exactos y determinismo; después valida el caso
    /// negativo de <c>LOOP</c> fuera de rango.
    /// </summary>
    private static int CheckImages(string directory)
    {
        var failures = 0;

        foreach (var (title, file, entryOffset, expectedHex) in ImageSamples)
        {
            WriteSeparator(title, file);
            if (CheckImage(Path.Combine(directory, file), entryOffset, expectedHex) != 0)
            {
                failures++;
            }
        }

        WriteSeparator("negativo de layout: LOOP fuera de rango", LoopOverflowSample);
        if (CheckLoopOverflow(Path.Combine(directory, LoopOverflowSample)) != 0)
        {
            failures++;
        }

        return failures;
    }

    private static int CheckImage(string path, int entryOffset, string expectedHex)
    {
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"No se encontró el archivo '{path}'.");
            return 1;
        }

        var first = BuildImage(path, out var diagnostics);
        if (!first.Success)
        {
            WriteDiagnostics(diagnostics);
            Console.WriteLine(
                $"RESULTADO: FALLO — no se generó la imagen ({diagnostics.Count} diagnóstico(s)).");
            return 1;
        }

        Console.WriteLine(first.Map.Format());
        var hex = ToHex(first.Image);
        Console.WriteLine($"Hex ({first.Image.Length} byte(s)): {hex}");

        var second = BuildImage(path, out _);
        var deterministic = second.Success && first.Image.SequenceEqual(second.Image);
        Console.WriteLine();
        Console.WriteLine(
            $"Determinismo: {(deterministic ? "idéntico en dos compilaciones" : "DIFIERE entre compilaciones")}.");
        Console.WriteLine(
            $"Entrada: offset 0x{first.Map.EntryOffset:X8} (esperado 0x{entryOffset:X8}).");

        if (!deterministic)
        {
            Console.WriteLine("RESULTADO: FALLO — dos compilaciones del mismo fuente producen bytes distintos.");
            return 1;
        }

        if (first.Map.EntryOffset != entryOffset)
        {
            Console.WriteLine($"RESULTADO: FALLO — la entrada quedó en 0x{first.Map.EntryOffset:X8}.");
            return 1;
        }

        if (!string.Equals(hex, expectedHex, StringComparison.Ordinal))
        {
            Console.WriteLine($"RESULTADO: FALLO — bytes distintos de los esperados:{Environment.NewLine}  {expectedHex}");
            return 1;
        }

        Console.WriteLine("RESULTADO: OK — imagen determinista con los bytes esperados.");
        return 0;
    }

    private static int CheckLoopOverflow(string path)
    {
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"No se encontró el archivo '{path}'.");
            return 1;
        }

        var image = BuildImage(path, out var diagnostics);
        WriteDiagnostics(diagnostics);

        var overflow = diagnostics.FirstOrDefault(
            diagnostic => diagnostic.Id == DiagnosticIds.RelativeOutOfRange);
        if (image.Success || overflow is null)
        {
            Console.WriteLine("RESULTADO: FALLO — falta el diagnóstico FASM4022 de LOOP fuera de rango.");
            return 1;
        }

        if (overflow.Location is not { } location || location.Line != 150 || location.Column != 43)
        {
            Console.WriteLine(
                $"RESULTADO: FALLO — FASM4022 en línea {overflow.Location?.Line}, "
                + $"columna {overflow.Location?.Column}; se esperaba 150, 43.");
            return 1;
        }

        Console.WriteLine(
            $"RESULTADO: OK — {overflow.Id} en línea 150, columna 43; el layout rechaza LOOP fuera de rel8.");
        return 0;
    }

    /// <summary>
    /// Lee y publica el workspace multi-proyecto <c>src/myCalculator</c>, comprueba
    /// que la imagen y su mapa son coherentes y que las partes no generan
    /// artefactos (F2D, issue #54).
    /// </summary>
    private static int CheckScaffolding()
    {
        WriteBanner("Creación de proyectos (fluentasm new)");

        var first = CreateScaffoldTempDirectory();
        var second = CreateScaffoldTempDirectory();
        try
        {
            var failures = 0;
            if (!CheckSimpleScaffold(first, second))
            {
                failures++;
            }

            if (!CheckWorkspaceScaffold(first))
            {
                failures++;
            }

            if (!CheckScaffoldRefusal(first))
            {
                failures++;
            }

            return failures;
        }
        finally
        {
            TryDeleteScaffoldDirectory(first);
            TryDeleteScaffoldDirectory(second);
        }
    }

    private static bool CheckSimpleScaffold(string first, string second)
    {
        WriteSeparator("proyecto simple", "fluentasm new demoScaffold");
        var options = new ScaffoldOptions { Name = "demoScaffold" };
        var result = ProjectScaffold.Create(first, options);
        if (!result.Success)
        {
            WriteDiagnostics(result.Diagnostics);
            Console.WriteLine("RESULTADO: FALLO — no se creó el proyecto simple.");
            return false;
        }

        var read = FprojReader.Read(
            Path.Combine(first, "demoScaffold", "demoScaffold.fproj"));
        var compilation = read.Project is { } project
            ? ProjectCompiler.Compile(project)
            : null;
        var compiles = compilation is { Success: true, Image: not null };

        var repeated = ProjectScaffold.Create(second, options);
        var deterministic = repeated.Success
            && SameContent(
                Path.Combine(first, "demoScaffold", "demoScaffold.fproj"),
                Path.Combine(second, "demoScaffold", "demoScaffold.fproj"))
            && SameContent(
                Path.Combine(first, "demoScaffold", ProjectScaffold.SourceFileName),
                Path.Combine(second, "demoScaffold", ProjectScaffold.SourceFileName));

        Console.WriteLine(
            $"  Archivos: {string.Join(", ", result.CreatedFiles)}; lectura: {read.Success}; "
            + $"compilación: {compiles}; determinismo: {deterministic}.");

        if (!read.Success || !compiles || !deterministic)
        {
            WriteDiagnostics(read.Diagnostics);
            if (compilation is not null)
            {
                WriteDiagnostics(compilation.Diagnostics);
            }

            Console.WriteLine(
                "RESULTADO: FALLO — el proyecto simple no se lee, no compila o no es determinista.");
            return false;
        }

        Console.WriteLine(
            "RESULTADO: OK — el proyecto simple se lee, compila y se genera de forma determinista.");
        return true;
    }

    private static bool CheckWorkspaceScaffold(string root)
    {
        WriteSeparator(
            "workspace multi-proyecto",
            "fluentasm new workspace multiScaffold --app coreScaffold "
            + "--part sumaScaffold --part restaScaffold");
        var result = WorkspaceScaffold.Create(
            root,
            "multiScaffold",
            "coreScaffold",
            ["sumaScaffold", "restaScaffold"]);
        if (!result.Success)
        {
            WriteDiagnostics(result.Diagnostics);
            Console.WriteLine("RESULTADO: FALLO — no se creó el workspace.");
            return false;
        }

        var read = WorkspaceReader.Read(
            Path.Combine(root, "multiScaffold", "multiScaffold.fworkspace"));
        if (!read.Success || read.Workspace is not { } workspace)
        {
            WriteDiagnostics(read.Diagnostics);
            Console.WriteLine("RESULTADO: FALLO — el workspace generado no se pudo leer.");
            return false;
        }

        var publication = WorkspacePublisher.Publish(workspace, sourceTexts: null);
        var image = publication.Image;
        var publishes = publication.Success && image is not null;
        var outputAtRoot = string.Equals(
            Path.GetDirectoryName(workspace.OutputPath),
            workspace.WorkspaceDirectory,
            StringComparison.OrdinalIgnoreCase);
        var partsUntouched = EnumerateArtifacts(workspace.Parts).Count == 0;

        Console.WriteLine($"  Archivos: {string.Join(", ", result.CreatedFiles)}.");
        Console.WriteLine(
            $"  Lectura: {read.Success}; publicación: {publishes}"
            + (image is null ? string.Empty : $" ({image.Image.Length} byte(s))")
            + $"; salida en la raíz: {outputAtRoot}; partes sin artefactos: {partsUntouched}.");

        if (!publishes || !outputAtRoot || !partsUntouched)
        {
            WriteDiagnostics(publication.Diagnostics);
            Console.WriteLine("RESULTADO: FALLO — el workspace generado no publica correctamente.");
            return false;
        }

        Console.WriteLine(
            "RESULTADO: OK — el workspace se lee, publica en la raíz y no deja artefactos en las partes.");
        return true;
    }

    private static bool CheckScaffoldRefusal(string root)
    {
        WriteSeparator("destino existente", "fluentasm new demoScaffold");
        var projectDirectory = Path.Combine(root, "demoScaffold");
        var before = Directory.GetFiles(projectDirectory, "*", SearchOption.AllDirectories).Length;
        var result = ProjectScaffold.Create(root, new ScaffoldOptions { Name = "demoScaffold" });
        var after = Directory.GetFiles(projectDirectory, "*", SearchOption.AllDirectories).Length;
        var rejects = !result.Success
            && result.Diagnostics.Any(
                diagnostic => diagnostic.Id == ScaffoldDiagnosticIds.TargetExists);
        var untouched = before == after && result.CreatedFiles.Count == 0;

        Console.WriteLine(
            $"  Rechazo con {ScaffoldDiagnosticIds.TargetExists}: {rejects}; "
            + $"archivos antes/después: {before}/{after}.");

        if (!rejects || !untouched)
        {
            WriteDiagnostics(result.Diagnostics);
            Console.WriteLine(
                "RESULTADO: FALLO — un destino existente no se rechazó sin escribir.");
            return false;
        }

        Console.WriteLine(
            $"RESULTADO: OK — el destino existente se rechaza con {ScaffoldDiagnosticIds.TargetExists} "
            + "y no se escribe nada.");
        return true;
    }

    private static string CreateScaffoldTempDirectory() =>
        Directory.CreateTempSubdirectory("fluentasm-scaffold-").FullName;

    private static void TryDeleteScaffoldDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool SameContent(string left, string right) =>
        File.Exists(left)
        && File.Exists(right)
        && File.ReadAllBytes(left).SequenceEqual(File.ReadAllBytes(right));

    private static int CheckWorkspacePublication()
    {
        WriteBanner("F2D (publicación de workspace y mapa de imagen)");

        var path = ResolveWorkspaceFile();
        if (path is null)
        {
            Console.WriteLine(
                "RESULTADO: FALLO — no se encontró 'src/myCalculator/myCalculator.fworkspace'.");
            return 1;
        }

        Console.WriteLine($"Workspace: {path}");
        var read = WorkspaceReader.Read(path);
        if (!read.Success || read.Workspace is not { } workspace)
        {
            WriteDiagnostics(read.Diagnostics);
            Console.WriteLine("RESULTADO: FALLO — el workspace no se pudo leer.");
            return 1;
        }

        Console.WriteLine(
            $"  '{workspace.Name}': aplicación '{workspace.Application.Name}' y "
            + $"{workspace.Parts.Count} parte(s) ({string.Join(", ", workspace.Parts.Select(part => part.Name))}).");
        Console.WriteLine($"  Salida pública: {workspace.OutputPath}");

        var before = EnumerateArtifacts(workspace.Parts);
        var first = WorkspacePublisher.Publish(workspace, sourceTexts: null);
        var second = WorkspacePublisher.Publish(workspace, sourceTexts: null);
        var after = EnumerateArtifacts(workspace.Parts);

        if (!first.Success || first.Image is not { } image)
        {
            WriteDiagnostics(first.Diagnostics);
            Console.WriteLine("RESULTADO: FALLO — el workspace no generó imagen.");
            return 1;
        }

        var deterministic = second.Success
            && second.Image is { } repeated
            && repeated.Image.SequenceEqual(image.Image);

        string[] routines = ["main", "sumar", "restar"];
        var symbols = image.Map.Symbols;
        var missingRoutines = routines
            .Where(name => !symbols.Any(symbol => symbol.Kind == ImageSymbolKind.Routine
                && string.Equals(symbol.Name, name, StringComparison.Ordinal)))
            .ToArray();
        var entry = symbols.FirstOrDefault(symbol => symbol.Kind == ImageSymbolKind.Routine
            && string.Equals(symbol.Name, image.Map.EntryPoint, StringComparison.Ordinal));
        var entryMatches = entry is not null && entry.Offset == image.Map.EntryOffset;
        var partsUntouched = before.Count == 0
            && after.Count == 0
            && before.SequenceEqual(after);
        var outputAtWorkspaceRoot = string.Equals(
            Path.GetDirectoryName(workspace.OutputPath),
            workspace.WorkspaceDirectory,
            StringComparison.OrdinalIgnoreCase);
        var mapCoherent = TryValidateMap(image.Map, image.Image, out var mapError);
        var format = image.Map.Format();
        var formatMentionsRoutines = routines.All(
            name => format.Contains(name, StringComparison.Ordinal));

        Console.WriteLine(
            $"  Imagen: {image.Image.Length} byte(s); mapa: {image.Map.Sections.Count} sección(es), "
            + $"{symbols.Count} símbolo(s), {image.Map.Instructions.Count} instrucción(es).");
        Console.WriteLine(
            $"  Determinismo: {deterministic}; entrada '{image.Map.EntryPoint}' coherente: {entryMatches}; "
            + $"mapa ↔ bytes: {mapCoherent}; rutinas en el mapa: "
            + (missingRoutines.Length == 0
                ? "main, sumar, restar"
                : "faltan " + string.Join(", ", missingRoutines)) + ".");
        Console.WriteLine(
            $"  Salida en la raíz del workspace: {outputAtWorkspaceRoot}; "
            + $"partes sin artefactos: {partsUntouched}.");

        var invalidText = $"name = {workspace.Name}{Environment.NewLine}"
            + "project = src/core/core.fproj" + Environment.NewLine;
        var invalid = WorkspaceReader.Parse(invalidText, workspace.WorkspaceFilePath);
        var invalidRejected = !invalid.Success
            && invalid.Workspace is null
            && invalid.Diagnostics.HasErrors;
        Console.WriteLine(
            $"  Workspace sin partes rechazado con diagnósticos: {invalidRejected}.");

        if (!deterministic || !entryMatches || !mapCoherent || !partsUntouched
            || !outputAtWorkspaceRoot || !formatMentionsRoutines || !invalidRejected)
        {
            if (!mapCoherent)
            {
                Console.WriteLine($"  Detalle del mapa: {mapError}");
            }

            Console.WriteLine("RESULTADO: FALLO — la publicación del workspace no cumple el contrato.");
            return 1;
        }

        Console.WriteLine(
            "RESULTADO: OK — el workspace produce una única imagen determinista, "
            + "el mapa coincide con sus bytes y las partes no generan artefactos.");
        return 0;
    }

    /// <summary>
    /// Comprueba que el mapa describe exactamente la imagen: tamaño total,
    /// secciones contiguas sin relleno oculto, entrada en el offset 0,
    /// símbolos dentro de sus límites, instrucciones ordenadas y con los bytes
    /// finales, y cada instrucción asociada a una rutina existente.
    /// </summary>
    private static bool TryValidateMap(ImageMap map, byte[] image, out string error)
    {
        if (map.Sections.Count == 0)
        {
            error = "el mapa no declara secciones";
            return false;
        }

        if (map.ImageSize != image.Length)
        {
            error = $"el mapa declara {map.ImageSize} byte(s) y la imagen tiene {image.Length}";
            return false;
        }

        if (map.EntryOffset != 0)
        {
            error = $"la entrada quedó en 0x{map.EntryOffset:X8} en lugar del offset 0";
            return false;
        }

        var sections = new Dictionary<string, ImageSection>(StringComparer.Ordinal);
        var cursor = 0;
        foreach (var section in map.Sections.OrderBy(section => section.Offset))
        {
            if (section.Offset < 0
                || section.Size < 0
                || section.Offset != cursor
                || (long)section.Offset + section.Size > image.Length)
            {
                error = $"la sección '{section.Name}' no es contigua o sale de la imagen";
                return false;
            }

            sections[section.Name] = section;
            cursor += section.Size;
        }

        if (cursor != image.Length)
        {
            error = $"las secciones suman {cursor} byte(s) y la imagen tiene {image.Length}";
            return false;
        }

        foreach (var symbol in map.Symbols)
        {
            if (!sections.TryGetValue(symbol.Section, out var section))
            {
                error = $"el símbolo '{symbol.Name}' apunta a la sección desconocida '{symbol.Section}'";
                return false;
            }

            if (symbol.Offset < section.Offset
                || symbol.Size < 0
                || (long)symbol.Offset + symbol.Size > (long)section.Offset + section.Size)
            {
                error = $"el símbolo '{symbol.Name}' sale de la sección '{section.Name}'";
                return false;
            }
        }

        var previousEnd = 0;
        foreach (var instruction in map.Instructions)
        {
            if (instruction.Bytes.Length == 0
                || instruction.Offset < previousEnd
                || (long)instruction.Offset + instruction.Bytes.Length > image.Length)
            {
                error = $"la instrucción en 0x{instruction.Offset:X8} sale de la imagen o se solapa";
                return false;
            }

            if (!image
                .AsSpan(instruction.Offset, instruction.Bytes.Length)
                .SequenceEqual(instruction.Bytes))
            {
                error = $"los bytes de la instrucción en 0x{instruction.Offset:X8} no coinciden";
                return false;
            }

            if (!map.Symbols.Any(symbol => symbol.Kind == ImageSymbolKind.Routine
                && string.Equals(symbol.Name, instruction.Routine, StringComparison.Ordinal)))
            {
                error = $"la instrucción en 0x{instruction.Offset:X8} apunta a la rutina "
                    + $"desconocida '{instruction.Routine}'";
                return false;
            }

            previousEnd = instruction.Offset + instruction.Bytes.Length;
        }

        if (map.EntryOffset < 0 || map.EntryOffset >= image.Length)
        {
            error = "la entrada del mapa sale de la imagen";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>Enumera los artefactos de publicación presentes junto a las partes.</summary>
    private static List<string> EnumerateArtifacts(IReadOnlyList<FluentProject> projects)
    {
        var artifacts = new List<string>();
        foreach (var project in projects)
        {
            foreach (var source in project.Sources)
            {
                var directory = Path.GetDirectoryName(source.FullPath);
                if (directory is null)
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(
                    directory,
                    "*.*",
                    SearchOption.TopDirectoryOnly))
                {
                    if (Path.GetExtension(file) is ".x64" or ".img" or ".bin")
                    {
                        artifacts.Add(file);
                    }
                }
            }
        }

        artifacts.Sort(StringComparer.OrdinalIgnoreCase);
        return artifacts;
    }

    /// <summary>Localiza el workspace de validación F2C/F2D desde la raíz del repositorio.</summary>
    private static string? ResolveWorkspaceFile()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(
                current.FullName,
                "src",
                "myCalculator",
                "myCalculator.fworkspace");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return null;
    }

    /// <summary>
    /// Ejecuta en memoria las imágenes de M4, comprueba el valor de <c>gpr0</c>
    /// y verifica que la imagen *bare metal* se rechace por usar instrucciones
    /// privilegiadas.
    /// </summary>
    private static int CheckExecution(string directory)
    {
        var failures = 0;

        foreach (var (title, file, expected) in ExecutionSamples)
        {
            WriteSeparator(title, file);
            if (CheckInMemoryRun(Path.Combine(directory, file), expected) != 0)
            {
                failures++;
            }
        }

        WriteSeparator("rechazo bare metal: instrucción privilegiada", BareMetalSample);
        if (CheckBareMetalRejection(Path.Combine(directory, BareMetalSample)) != 0)
        {
            failures++;
        }

        return failures;
    }

    private static int CheckInMemoryRun(string path, long expected)
    {
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"No se encontró el archivo '{path}'.");
            return 1;
        }

        var image = BuildImage(path, out var diagnostics);
        if (!image.Success)
        {
            WriteDiagnostics(diagnostics);
            Console.WriteLine("RESULTADO: FALLO — no se generó la imagen.");
            return 1;
        }

        var first = InMemoryRunner.Run(image.Image, image.Map);
        var second = InMemoryRunner.Run(image.Image, image.Map);
        Console.WriteLine(
            $"Ejecución en memoria: gpr0 = {first.ReturnValue} (esperado {expected}), "
            + $"segunda ejecución: {second.ReturnValue}.");

        if (!first.Success)
        {
            Console.WriteLine($"RESULTADO: FALLO — la imagen no se ejecutó: {first.Error}");
            return 1;
        }

        if (first.ReturnValue != expected || second.ReturnValue != expected)
        {
            Console.WriteLine(
                $"RESULTADO: FALLO — gpr0 = {first.ReturnValue}/{second.ReturnValue}, se esperaba {expected}.");
            return 1;
        }

        Console.WriteLine("RESULTADO: OK — rutina ejecutada en memoria con el gpr0 esperado.");
        return 0;
    }

    private static int CheckBareMetalRejection(string path)
    {
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"No se encontró el archivo '{path}'.");
            return 1;
        }

        var image = BuildImage(path, out _);
        if (!image.Success)
        {
            Console.WriteLine("RESULTADO: FALLO — no se generó la imagen bare metal.");
            return 1;
        }

        var result = InMemoryRunner.Run(image.Image, image.Map);
        Console.WriteLine($"Ejecución en memoria: ejecutado={result.Executed}, error=\"{result.Error}\".");

        if (result.Executed)
        {
            Console.WriteLine("RESULTADO: FALLO — el ejecutor aceptó una imagen bare metal.");
            return 1;
        }

        if (result.Error is null || !result.Error.Contains("'cli'", StringComparison.Ordinal))
        {
            Console.WriteLine("RESULTADO: FALLO — el rechazo no identifica la instrucción privilegiada.");
            return 1;
        }

        Console.WriteLine("RESULTADO: OK — imagen bare metal rechazada antes de reservar memoria ejecutable.");
        return 0;
    }

    /// <summary>
    /// Genera <c>serialBareMetal.img</c> junto a los samples, comprueba firma,
    /// tamaño, layout, integridad del kernel y determinismo, y arranca la imagen
    /// en QEMU cuando la herramienta está instalada.
    /// </summary>
    private static (int Failures, QemuStatus Status) CheckBootImage(string directory) =>
        CheckBootImage(directory, "imagen de arranque y arranque en QEMU", BareMetalSample, BootImageName, "A");

    /// <summary>
    /// Arranca en QEMU la <c>.img</c> del sample <c>bitExtractSerial</c> y exige
    /// la marca 'hola' por COM1: valida de extremo a extremo la codificación VEX
    /// de <c>bitExtract</c> y el inmediato <c>add(bit:N)</c> contra una CPU con
    /// BMI2 (<c>-cpu max</c>), independiente de la CPU del anfitrión.
    /// </summary>
    private static (int Failures, QemuStatus Status) CheckBitExtractBoot(string directory) =>
        CheckBootImage(
            directory,
            "imagen bare metal con bitExtract en QEMU (-cpu max)",
            BitExtractSerialSample,
            BitExtractBootImageName,
            BitExtractSerialMarker);

    /// <summary>Arranca en QEMU el sample que usa <c>test</c> para detener la salida COM1 en NUL.</summary>
    private static (int Failures, QemuStatus Status) CheckTestSerialBoot(string directory) =>
        CheckBootImage(
            directory,
            "imagen bare metal: test detiene la salida COM1 en NUL",
            TestSerialSample,
            TestSerialBootImageName,
            "hola");

    private static (int Failures, QemuStatus Status) CheckBootImage(
        string directory,
        string title,
        string sample,
        string bootImageName,
        string expectedSerial)
    {
        WriteSeparator(title, sample);

        var image = BuildImage(Path.Combine(directory, sample), out _);
        if (!image.Success)
        {
            Console.WriteLine("RESULTADO: FALLO — no se generó la imagen bare metal.");
            return (1, QemuStatus.Failed);
        }

        var first = BareMetalBootImageBuilder.Build(image.Image);
        if (!first.Success)
        {
            Console.WriteLine($"RESULTADO: FALLO — no se pudo empaquetar la .img: {first.Error}");
            return (1, QemuStatus.Failed);
        }

        var second = BareMetalBootImageBuilder.Build(image.Image);
        var layout = first.Layout;
        var signature = first.Image[510] == 0x55 && first.Image[511] == 0xAA;
        var multiple = first.Image.Length % BareMetalBootImageBuilder.BootSectorSize == 0;
        var deterministic = second.Success && first.Image.SequenceEqual(second.Image);
        var embedded = first.Image
            .AsSpan(layout.KernelFileOffset, layout.KernelLength)
            .SequenceEqual(image.Image);
        var layoutIsValid = layout.KernelFileOffset == layout.BootSectorSize + layout.StubSize
            && layout.KernelAddress == BareMetalBootImageBuilder.PayloadAddress + layout.StubSize
            && layout.ChunkCount >= 1;

        Console.WriteLine(
            $"  .img: {first.Image.Length} byte(s); múltiplo de 512: {multiple}; firma 0x55AA: {signature}.");
        Console.WriteLine(
            $"  MBR: {layout.BootSectorSize} byte(s); stub: {layout.StubSize} byte(s) en "
            + $"0x{layout.KernelAddress - layout.StubSize:X}; imagen .x64: {layout.KernelLength} byte(s) "
            + $"en 0x{layout.KernelAddress:X}; bloques de 32 KiB: {layout.ChunkCount}.");
        Console.WriteLine(
            $"  Imagen embebida idéntica: {embedded}; determinista: {deterministic}; "
            + $"layout coherente: {layoutIsValid}.");

        if (!multiple || !signature || !embedded || !deterministic || !layoutIsValid)
        {
            Console.WriteLine("RESULTADO: FALLO — la imagen de arranque no cumple el formato esperado.");
            return (1, QemuStatus.Failed);
        }

        var bootPath = Path.Combine(directory, bootImageName);
        try
        {
            File.WriteAllBytes(bootPath, first.Image);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"RESULTADO: FALLO — no se pudo escribir '{bootPath}': {exception.Message}");
            return (1, QemuStatus.Failed);
        }

        Console.WriteLine($"  Imagen escrita: {bootPath}");
        Console.WriteLine("RESULTADO: OK — .img determinista con el kernel .x64 intacto.");

        var status = RunQemu(bootPath, expectedSerial);
        return (status == QemuStatus.Failed ? 1 : 0, status);
    }

    /// <summary>
    /// Arranca la <c>.img</c> en QEMU con la salida de COM1 volcada a un archivo
    /// temporal (evita el buffering de <c>-serial stdio</c> en Windows), espera
    /// la marca del kernel y cierra el proceso. Si QEMU no está instalado no se
    /// considera un fallo: se imprime la ruta de la imagen y el comando exacto.
    /// </summary>
    /// <param name="imagePath">Ruta de la <c>.img</c> booteable.</param>
    /// <param name="expectedSerial">Marca que el kernel debe emitir por COM1.</param>
    private static QemuStatus RunQemu(string imagePath, string expectedSerial)
    {
        var qemu = FindQemu();
        var command = FormatQemuCommand(imagePath);

        if (qemu is null)
        {
            Console.WriteLine(
                "QEMU no está instalado en este equipo (ni en PATH ni en las rutas estándar): "
                + "se omite el arranque real sin fallar la validación.");
            Console.WriteLine($"  Imagen de arranque: {imagePath}");
            Console.WriteLine($"  Comando manual: {command}");
            return QemuStatus.Skipped;
        }

        var serialPath = Path.Combine(
            Path.GetTempPath(),
            $"fluentasm-serial-{Guid.NewGuid():N}.log");

        Console.WriteLine($"  QEMU: {qemu}");
        Console.WriteLine($"  Comando manual: {command}");
        Console.WriteLine($"  Captura serie: {serialPath}");

        var startInfo = new ProcessStartInfo
        {
            FileName = qemu,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        foreach (var cpuArgument in QemuRuntime.CpuArguments)
        {
            startInfo.ArgumentList.Add(cpuArgument);
        }

        startInfo.ArgumentList.Add("-drive");
        startInfo.ArgumentList.Add(BuildDriveOption(imagePath));
        startInfo.ArgumentList.Add("-serial");
        startInfo.ArgumentList.Add($"file:{serialPath}");
        startInfo.ArgumentList.Add("-display");
        startInfo.ArgumentList.Add("none");
        startInfo.ArgumentList.Add("-no-reboot");

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                Console.WriteLine("RESULTADO: FALLO — no se pudo iniciar QEMU.");
                return QemuStatus.Failed;
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            Console.WriteLine($"RESULTADO: FALLO — no se pudo iniciar QEMU: {exception.Message}");
            return QemuStatus.Failed;
        }

        var errorBuffer = new StringBuilder();
        var errorReader = Task.Run(() => CollectStderr(process.StandardError, errorBuffer));

        var serial = Array.Empty<byte>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(QemuTimeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (TryReadSerial(serialPath, out var captured))
            {
                serial = captured;
                if (ContainsSerial(captured, expectedSerial))
                {
                    break;
                }
            }

            if (process.HasExited)
            {
                break;
            }

            Thread.Sleep(50);
        }

        if (!process.HasExited)
        {
            process.Kill();
        }

        process.WaitForExit(5000);
        _ = errorReader.Wait(TimeSpan.FromSeconds(2));

        // Última lectura con el proceso ya cerrado: QEMU pudo volcar el resto al
        // terminar y el archivo deja de estar bloqueado.
        if (TryReadSerial(serialPath, out var finalSerial))
        {
            serial = finalSerial;
        }

        string stderr;
        lock (errorBuffer)
        {
            stderr = errorBuffer.ToString();
        }

        Console.WriteLine($"  Salida serie: [{DescribeSerial(serial)}]");
        TryDelete(serialPath);

        if (ContainsSerial(serial, expectedSerial))
        {
            Console.WriteLine($"RESULTADO: OK — QEMU arrancó la .img y el kernel emitió '{expectedSerial}' por COM1.");
            return QemuStatus.Verified;
        }

        Console.WriteLine(
            $"RESULTADO: FALLO — QEMU no emitió '{expectedSerial}' por COM1 en {QemuTimeoutSeconds} segundo(s).");
        if (stderr.Length > 0)
        {
            Console.WriteLine($"  stderr de QEMU: {stderr.Trim()}");
        }

        return QemuStatus.Failed;
    }

    /// <summary>Indica si la captura serie contiene la marca esperada.</summary>
    private static bool ContainsSerial(byte[] serial, string expectedSerial)
    {
        if (serial.Length < expectedSerial.Length)
        {
            return false;
        }

        return Encoding.UTF8.GetString(serial).Contains(expectedSerial, StringComparison.Ordinal);
    }

    /// <summary>
    /// Busca <c>qemu-system-x86_64</c> en el <c>PATH</c> y en las ubicaciones
    /// estándar de Windows, Linux y macOS.
    /// </summary>
    private static string? FindQemu()
    {
        string[] names = OperatingSystem.IsWindows()
            ? ["qemu-system-x86_64.exe", "qemu-system-x86_64"]
            : ["qemu-system-x86_64"];

        foreach (var name in names)
        {
            if (FindOnPath(name) is { } onPath)
            {
                return onPath;
            }
        }

        foreach (var candidate in StandardQemuPaths())
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        foreach (var entry in path.Split(
            Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(entry.Trim('"'), fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
                // Entradas del PATH con caracteres inválidos: se ignoran.
            }
        }

        return null;
    }

    private static IEnumerable<string> StandardQemuPaths()
    {
        if (OperatingSystem.IsWindows())
        {
            string[] roots =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ];

            foreach (var root in roots)
            {
                if (!string.IsNullOrWhiteSpace(root))
                {
                    yield return Path.Combine(root, "qemu", "qemu-system-x86_64.exe");
                }
            }

            yield return @"C:\msys64\mingw64\bin\qemu-system-x86_64.exe";
            yield break;
        }

        yield return "/usr/bin/qemu-system-x86_64";
        yield return "/usr/local/bin/qemu-system-x86_64";
        yield return "/opt/homebrew/bin/qemu-system-x86_64";
    }

    private static string FormatQemuCommand(string imagePath) =>
        $"qemu-system-x86_64 {QemuRuntime.CpuCommandLine} "
        + $"-drive {BuildDriveOption(imagePath)} -serial stdio -display none -no-reboot";

    private static string BuildDriveOption(string imagePath)
    {
        var file = imagePath.Contains(',') || imagePath.Contains(' ')
            ? $"\"{imagePath}\""
            : imagePath;
        return $"format=raw,file={file},if=ide";
    }

    private static string DescribeSerial(IReadOnlyList<byte> bytes)
    {
        if (bytes.Count == 0)
        {
            return "sin datos";
        }

        var hex = string.Join(
            ' ',
            bytes.Select(value => value.ToString("X2", CultureInfo.InvariantCulture)));
        var text = new string(
            bytes.Select(value => value is >= 0x20 and < 0x7F ? (char)value : '.').ToArray());
        return $"{hex} | {text}";
    }

    /// <summary>
    /// Lee la captura de COM1 mientras QEMU la mantiene abierta, pidiendo solo
    /// lectura y compartiendo escritura y borrado. Devuelve <see langword="false"/>
    /// mientras el archivo no exista todavía.
    /// </summary>
    private static bool TryReadSerial(string path, out byte[] bytes)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[stream.Length];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            bytes = buffer[..read];
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // QEMU aún no ha creado el archivo o lo bloquea momentáneamente.
            bytes = [];
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // QEMU todavía lo mantiene abierto: quedará en el directorio temporal.
        }
        catch (UnauthorizedAccessException)
        {
            // Sin permisos para borrar la captura temporal.
        }
    }

    private static void CollectStderr(StreamReader stderr, StringBuilder buffer)
    {
        try
        {
            var text = stderr.ReadToEnd();
            lock (buffer)
            {
                buffer.Append(text);
            }
        }
        catch (IOException)
        {
            // QEMU se cerró mientras se leía su stderr.
        }
        catch (ObjectDisposedException)
        {
            // El flujo se cerró mientras se leía.
        }
    }

    private static ImageBuildResult BuildImage(string path, out DiagnosticBag diagnostics)
    {
        var text = File.ReadAllText(path);
        var parseResult = Parser.Parse(Lexer.Tokenize(text, path));
        var bag = parseResult.Diagnostics;
        var semanticResult = SemanticAnalyzer.Analyze(parseResult.Root, bag);
        diagnostics = bag;
        return X64ImageBuilder.Build(parseResult.Root, semanticResult, "main", bag);
    }

    private static string ToHex(IReadOnlyList<byte> bytes) =>
        string.Join(
            ' ',
            bytes.Select(value => value.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));

    private static void WriteDiagnostics(DiagnosticBag diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            Console.WriteLine(Format(diagnostic));
        }
    }

    private static string? ResolveSamplesDirectory()
    {
        var besideExecutable = Path.Combine(AppContext.BaseDirectory, "samples");
        if (Directory.Exists(besideExecutable))
        {
            return besideExecutable;
        }

        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "src", "FluentASM.Sample", "samples");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return null;
    }

    private static void WriteBanner(string title)
    {
        Console.WriteLine();
        Console.WriteLine(new string('=', 72));
        Console.WriteLine(title);
        Console.WriteLine(new string('=', 72));
    }

    private static void WriteSeparator(string title, string file)
    {
        Console.WriteLine();
        Console.WriteLine(new string('-', 72));
        Console.WriteLine($"[{title}] {file}");
        Console.WriteLine();
    }

    private static void WriteCaret(string text, SourceLocation location, TextSpan span)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var lineText = location.Line - 1 < lines.Length ? lines[location.Line - 1] : string.Empty;
        var gutter = location.Line.ToString();
        var padding = new string(' ', Math.Max(location.Column - 1, 0));
        var carets = new string('^', Math.Max(span.Length, 1));

        Console.WriteLine($"  {gutter} | {lineText}");
        Console.WriteLine($"  {new string(' ', gutter.Length)} | {padding}{carets}");
        Console.WriteLine();
    }

    /// <summary>
    /// Recalcula la línea y columna (base 1) de un desplazamiento con las mismas
    /// reglas que el lexer: <c>\r\n</c> cuenta como un solo salto de línea y las
    /// columnas avanzan por carácter, incluidas las tabulaciones.
    /// </summary>
    private static (int Line, int Column) ComputePosition(string text, int offset)
    {
        var line = 1;
        var column = 1;
        var end = Math.Clamp(offset, 0, text.Length);

        for (var index = 0; index < end; index++)
        {
            var current = text[index];
            if (current == '\r')
            {
                if (index + 1 >= text.Length || text[index + 1] != '\n')
                {
                    line++;
                    column = 1;
                }

                continue;
            }

            if (current == '\n')
            {
                line++;
                column = 1;
                continue;
            }

            column++;
        }

        return (line, column);
    }

    private static int CountErrors(ParseResult result) =>
        result.Diagnostics.Count(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    private static string Format(Diagnostic diagnostic)
    {
        var span = diagnostic.Span is { } value
            ? $" [span {value.Start}..{value.End}, longitud {value.Length}]"
            : string.Empty;
        return $"{diagnostic}{span}";
    }

    private static string Describe(Token token) => token.Kind switch
    {
        TokenKind.Integer => $"{token.Text} (valor {token.IntegerValue})",
        TokenKind.String => $"{token.Text} (texto \"{Escape(token.StringValue)}\")",
        TokenKind.Magnitude => $"{token.Text} ({token.Magnitude})",
        TokenKind.EndOfFile => "<fin de archivo>",
        _ => token.Text,
    };

    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            switch (character)
            {
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\0':
                    builder.Append("\\0");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '"':
                    builder.Append("\\\"");
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        return builder.ToString();
    }

    /// <summary>Resultado del arranque real de la imagen en QEMU.</summary>
    private enum QemuStatus
    {
        /// <summary>QEMU arrancó la imagen y el kernel emitió <c>A</c> por COM1.</summary>
        Verified,

        /// <summary>QEMU no está instalado; se imprimió la ruta y el comando.</summary>
        Skipped,

        /// <summary>QEMU está instalado pero no se obtuvo la salida esperada.</summary>
        Failed,
    }
}


