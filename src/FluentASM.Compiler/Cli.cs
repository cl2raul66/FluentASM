using System.Reflection;
using FluentASM.Build;
using FluentASM.Core.Diagnostics;
using FluentASM.Core.Encoding;
using FluentASM.Core.Execution;
using FluentASM.Core.Projects;
using FluentASM.Projects;

namespace FluentASM.Compiler;

/// <summary>
/// Interfaz de línea de comandos <c>fluentasm</c>.
/// </summary>
internal static class Cli
{
    private const string BuildCommand = "build";
    private const string RunCommand = "run";
    private const string BootImageCommand = "boot-image";
    private const string InfoCommand = "info";
    private const string NewCommand = "new";
    private const string WorkspaceKeyword = "workspace";
    private const string AppOption = "--app";
    private const string PartOption = "--part";
    private const string ArchitectureOption = "--arch";
    private const string EntryOption = "--entry";
    private const string DirectoryOption = "--dir";
    private const string MapOption = "--map";
    private const string OutputOption = "--output";
    private const string ShortOutputOption = "-o";
    private const string QemuOption = "--qemu";
    private const string ProjectExtension = ".fproj";
    private const string WorkspaceExtension = ".fworkspace";

    private const string UsageText = """
        fluentasm — compilador de FluentASM (Fase 1, x64 bare metal)

        Uso:
          fluentasm build <ruta.fproj|ruta.fworkspace> [--map]
                                                Publica la aplicación y escribe su imagen .x64.
          fluentasm run <ruta.fproj>            Compila y ejecuta la imagen en memoria; imprime gpr0.
          fluentasm boot-image <ruta.fproj> [-o <ruta.img>] [--qemu]
                                                Empaqueta la imagen en una .img arrancable por QEMU.
          fluentasm info  <ruta.fproj>          Muestra la configuración resuelta del proyecto.
          fluentasm new <nombre> [--arch x64] [--entry <rutina>] [--output <archivo.x64>]
                       [--dir <carpeta>]
                                                Crea un proyecto simple con su .fproj y sourcesCode.fasm.
          fluentasm new workspace <nombre> --app <nombre> --part <nombre> [--part <nombre>]...
                                    [--arch x64] [--dir <carpeta>]
                                                Crea un workspace con una aplicación y sus partes.
          fluentasm --help | -h                 Muestra esta ayuda.
          fluentasm --version | -v              Muestra la versión del compilador.

        Opciones de build:
          --map    Imprime el mapa de la imagen: secciones, símbolos e instrucciones.

        Publicación:
          Un .fproj compila un proyecto simple. Un .fworkspace publica la aplicación
          compuesta por sus partes y escribe una única .x64 en la raíz del workspace.

        Creación:
          Un proyecto simple crea <carpeta>/<nombre>/<nombre>.fproj y sourcesCode.fasm.
          Un workspace crea <carpeta>/<nombre>/<nombre>.fworkspace y los proyectos bajo src/.
          Nunca se sobrescribe un destino existente. --dir elige la carpeta contenedora
          (por defecto, el directorio actual).

        Opciones de boot-image:
          -o, --output <ruta.img>  Destino de la imagen de arranque (por defecto, junto a la .x64).
          --qemu                   Imprime el comando QEMU que arranca la .img generada.

        Estado actual (M4): léxico, sintaxis, validación Tipo 1/ATM, emisión de la
        imagen plana .x64, ejecución en memoria y arranque bare metal en QEMU.
        """;

    /// <summary>Ejecuta la CLI y devuelve el código de salida del proceso.</summary>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args.Length == 0)
        {
            error.WriteLine(UsageText);
            return CliExitCodes.Usage;
        }

        return args[0] switch
        {
            "--help" or "-h" => ShowHelp(output),
            "--version" or "-v" => ShowVersion(output),
            BuildCommand => RunBuild(args, output, error),
            RunCommand => RunImage(args, output, error),
            BootImageCommand => RunBootImage(args, output, error),
            InfoCommand => RunProjectCommand(args, output, error, Info),
            NewCommand => RunNew(args, output, error),
            _ => UnknownCommand(args[0], error),
        };
    }

    private static int ShowHelp(TextWriter output)
    {
        output.WriteLine(UsageText);
        return CliExitCodes.Success;
    }

    private static int ShowVersion(TextWriter output)
    {
        output.WriteLine($"fluentasm {GetVersion()}");
        return CliExitCodes.Success;
    }

    private static int UnknownCommand(string command, TextWriter error)
    {
        error.WriteLine($"Comando desconocido '{command}'.");
        error.WriteLine();
        error.WriteLine(UsageText);
        return CliExitCodes.Usage;
    }

    private static int RunProjectCommand(
        string[] args,
        TextWriter output,
        TextWriter error,
        Func<FluentProject, TextWriter, int> handler)
    {
        if (args.Length != 2)
        {
            error.WriteLine($"El comando '{args[0]}' requiere exactamente una ruta a un archivo .fproj.");
            error.WriteLine();
            error.WriteLine(UsageText);
            return CliExitCodes.Usage;
        }

        var result = FprojReader.Read(args[1]);
        WriteDiagnostics(result.Diagnostics, error);

        if (!result.Success || result.Project is not { } project)
        {
            return CliExitCodes.Diagnostics;
        }

        return handler(project, output);
    }

    private static int RunNew(string[] args, TextWriter output, TextWriter error)
    {
        var isWorkspace = args.Length > 1
            && string.Equals(args[1], WorkspaceKeyword, StringComparison.Ordinal);
        var start = isWorkspace ? 2 : 1;

        string? name = null;
        string? application = null;
        string? directory = null;
        string? architectureName = null;
        string? entryPoint = null;
        string? outputName = null;
        var parts = new List<string>();

        for (var index = start; index < args.Length; index++)
        {
            var argument = args[index];
            switch (argument)
            {
                case AppOption:
                    if (!TryReadOptionValue(args, ref index, argument, error, out application))
                    {
                        return CliExitCodes.Usage;
                    }

                    continue;

                case PartOption:
                    if (!TryReadOptionValue(args, ref index, argument, error, out var part))
                    {
                        return CliExitCodes.Usage;
                    }

                    parts.Add(part!);
                    continue;

                case ArchitectureOption:
                    if (!TryReadOptionValue(args, ref index, argument, error, out architectureName))
                    {
                        return CliExitCodes.Usage;
                    }

                    continue;

                case EntryOption:
                    if (!TryReadOptionValue(args, ref index, argument, error, out entryPoint))
                    {
                        return CliExitCodes.Usage;
                    }

                    continue;

                case OutputOption or ShortOutputOption:
                    if (!TryReadOptionValue(args, ref index, argument, error, out outputName))
                    {
                        return CliExitCodes.Usage;
                    }

                    continue;

                case DirectoryOption:
                    if (!TryReadOptionValue(args, ref index, argument, error, out directory))
                    {
                        return CliExitCodes.Usage;
                    }

                    continue;

                default:
                    if (argument.StartsWith('-'))
                    {
                        return UsageError(
                            $"Opción desconocida '{argument}' para el comando '{NewCommand}'.",
                            error);
                    }

                    if (name is not null)
                    {
                        return UsageError(
                            $"El comando '{NewCommand}' admite un solo nombre de proyecto o workspace.",
                            error);
                    }

                    name = argument;
                    continue;
            }
        }

        if (name is null)
        {
            return UsageError(
                isWorkspace
                    ? $"El comando '{NewCommand} {WorkspaceKeyword}' requiere el nombre del workspace."
                    : $"El comando '{NewCommand}' requiere el nombre del proyecto.",
                error);
        }

        if (isWorkspace && application is null)
        {
            return UsageError(
                $"El comando '{NewCommand} {WorkspaceKeyword}' requiere '--app <nombre>'.",
                error);
        }

        if (!isWorkspace && (application is not null || parts.Count > 0))
        {
            return UsageError(
                "'--app' y '--part' solo se admiten con 'fluentasm new workspace'.",
                error);
        }

        if (isWorkspace && (entryPoint is not null || outputName is not null))
        {
            return UsageError(
                "'--entry' y '--output' pertenecen a 'fluentasm new <proyecto>'; en un workspace "
                + "los declara la aplicación.",
                error);
        }

        var architecture = Architecture.X64;
        if (architectureName is not null
            && !ArchitectureNames.TryParse(architectureName, out architecture))
        {
            return UsageError(
                $"Arquitectura '{architectureName}' no soportada; solo se admite "
                + $"'{ArchitectureNames.SupportedList}'.",
                error);
        }

        var parentDirectory = directory ?? Directory.GetCurrentDirectory();
        var result = isWorkspace
            ? WorkspaceScaffold.Create(parentDirectory, name, application!, parts, architecture)
            : ProjectScaffold.Create(
                parentDirectory,
                new ScaffoldOptions
                {
                    Name = name,
                    Architecture = architecture,
                    EntryPoint = entryPoint ?? FprojSyntax.DefaultEntryPoint,
                    OutputFileName = outputName,
                });

        WriteDiagnostics(result.Diagnostics, error);
        if (!result.Success)
        {
            return CliExitCodes.Diagnostics;
        }

        var root = Path.GetFullPath(Path.Combine(parentDirectory, name));
        var kind = isWorkspace ? "Workspace" : "Proyecto";
        output.WriteLine($"{kind} '{name}' creado en {root}");
        foreach (var file in result.CreatedFiles)
        {
            output.WriteLine($"  {file}");
        }

        output.WriteLine();
        output.WriteLine("Siguiente paso:");
        var target = Path.Combine(
            root,
            name + (isWorkspace ? WorkspaceExtension : ProjectExtension));
        output.WriteLine($"  fluentasm build {target}");
        return CliExitCodes.Success;
    }

    private static bool TryReadOptionValue(
        string[] args,
        ref int index,
        string option,
        TextWriter error,
        out string? value)
    {
        if (index + 1 >= args.Length)
        {
            error.WriteLine($"La opción '{option}' requiere un valor.");
            error.WriteLine();
            error.WriteLine(UsageText);
            value = null;
            return false;
        }

        value = args[++index];
        return true;
    }

    private static int RunBuild(string[] args, TextWriter output, TextWriter error)
    {
        var showMap = false;
        string? path = null;

        for (var index = 1; index < args.Length; index++)
        {
            var argument = args[index];
            if (string.Equals(argument, MapOption, StringComparison.Ordinal))
            {
                showMap = true;
                continue;
            }

            if (path is not null)
            {
                return UsageError(
                    $"El comando '{BuildCommand}' admite una sola ruta a un archivo .fproj o .fworkspace.",
                    error);
            }

            path = argument;
        }

        if (path is null)
        {
            return UsageError(
                $"El comando '{BuildCommand}' requiere la ruta a un archivo .fproj o .fworkspace.",
                error);
        }

        var extension = Path.GetExtension(path);
        if (string.Equals(extension, WorkspaceExtension, StringComparison.OrdinalIgnoreCase))
        {
            return BuildWorkspace(path, showMap, output, error);
        }

        if (string.Equals(extension, ProjectExtension, StringComparison.OrdinalIgnoreCase))
        {
            return BuildProject(path, showMap, output, error);
        }

        return UsageError(
            $"La ruta '{path}' no es un archivo .fproj ni .fworkspace.",
            error);
    }

    private static int BuildProject(string path, bool showMap, TextWriter output, TextWriter error)
    {
        var result = FprojReader.Read(path);
        WriteDiagnostics(result.Diagnostics, error);

        if (!result.Success || result.Project is not { } project)
        {
            return CliExitCodes.Diagnostics;
        }

        WriteProjectSummary(project, output);
        output.WriteLine();

        return WriteBuiltImage(
            ProjectCompiler.Compile(project),
            project.OutputPath,
            showMap,
            output,
            error);
    }

    private static int BuildWorkspace(string path, bool showMap, TextWriter output, TextWriter error)
    {
        WorkspaceReadResult result = WorkspaceReader.Read(path);
        WriteDiagnostics(result.Diagnostics, error);

        if (!result.Success || result.Workspace is not { } workspace)
        {
            return CliExitCodes.Diagnostics;
        }

        WriteWorkspaceSummary(workspace, output);
        output.WriteLine();

        return WriteBuiltImage(
            WorkspacePublisher.Publish(workspace, sourceTexts: null),
            workspace.OutputPath,
            showMap,
            output,
            error);
    }

    private static int WriteBuiltImage(
        CompileResult compilation,
        string outputPath,
        bool showMap,
        TextWriter output,
        TextWriter error)
    {
        if (!compilation.Success || compilation.Image is not { } image)
        {
            WriteDiagnostics(compilation.Diagnostics, error);
            output.WriteLine(
                $"Compilación fallida: {compilation.Diagnostics.Count} diagnóstico(s). "
                + "No se escribió ninguna imagen.");
            return CliExitCodes.Diagnostics;
        }

        try
        {
            File.WriteAllBytes(outputPath, image.Image);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"No se pudo escribir '{outputPath}': {exception.Message}");
            return CliExitCodes.Diagnostics;
        }

        output.WriteLine(
            $"Imagen .x64 escrita: {outputPath} ({image.Image.Length} byte(s)).");
        output.WriteLine(
            $"Entrada '{image.Map.EntryPoint}' en el offset 0x{image.Map.EntryOffset:X8}; "
            + $"{image.Map.Symbols.Count} símbolo(s), {image.Map.Instructions.Count} instrucción(es).");

        foreach (var section in image.Map.Sections)
        {
            output.WriteLine(
                $"  {section.Name,-9} 0x{section.Offset:X8}  {section.Size} byte(s)");
        }

        if (showMap)
        {
            output.WriteLine();
            output.Write(image.Map.Format());
        }

        return CliExitCodes.Success;
    }

    private static int RunImage(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length != 2)
        {
            return UsageError(
                $"El comando '{RunCommand}' requiere exactamente una ruta a un archivo .fproj.", error);
        }

        var result = FprojReader.Read(args[1]);
        WriteDiagnostics(result.Diagnostics, error);

        if (!result.Success || result.Project is not { } project)
        {
            return CliExitCodes.Diagnostics;
        }

        if (CompileForExecution(project, error) is not { } image)
        {
            return CliExitCodes.Diagnostics;
        }

        var execution = InMemoryRunner.Run(image.Image, image.Map);
        if (!execution.Success)
        {
            error.WriteLine(execution.Error);
            return CliExitCodes.Diagnostics;
        }

        output.WriteLine(
            $"Ejecutado '{project.Name}' en memoria: {image.Image.Length} byte(s), "
            + $"entrada en el offset 0x{image.Map.EntryOffset:X8}.");
        output.WriteLine($"gpr0 (RAX) = {execution.ReturnValue} (0x{execution.ReturnValue:X16})");
        return CliExitCodes.Success;
    }

    private static int RunBootImage(string[] args, TextWriter output, TextWriter error)
    {
        string? path = null;
        string? outputPath = null;
        var showQemu = false;

        for (var index = 1; index < args.Length; index++)
        {
            var argument = args[index];
            if (string.Equals(argument, QemuOption, StringComparison.Ordinal))
            {
                showQemu = true;
                continue;
            }

            if (string.Equals(argument, OutputOption, StringComparison.Ordinal)
                || string.Equals(argument, ShortOutputOption, StringComparison.Ordinal))
            {
                if (index + 1 >= args.Length)
                {
                    return UsageError($"La opción '{argument}' requiere una ruta de destino.", error);
                }

                if (outputPath is not null)
                {
                    return UsageError("La ruta de destino de la imagen .img se indicó más de una vez.", error);
                }

                outputPath = args[++index];
                continue;
            }

            if (path is not null)
            {
                return UsageError(
                    $"El comando '{BootImageCommand}' admite una sola ruta a un archivo .fproj.", error);
            }

            path = argument;
        }

        if (path is null)
        {
            return UsageError(
                $"El comando '{BootImageCommand}' requiere la ruta a un archivo .fproj.", error);
        }

        var result = FprojReader.Read(path);
        WriteDiagnostics(result.Diagnostics, error);

        if (!result.Success || result.Project is not { } project)
        {
            return CliExitCodes.Diagnostics;
        }

        if (CompileForExecution(project, error) is not { } image)
        {
            return CliExitCodes.Diagnostics;
        }

        var boot = BareMetalBootImageBuilder.Build(image.Image);
        if (!boot.Success)
        {
            error.WriteLine(boot.Error);
            return CliExitCodes.Diagnostics;
        }

        var target = outputPath is null
            ? Path.ChangeExtension(project.OutputPath, ".img")
            : Path.GetFullPath(outputPath);

        try
        {
            File.WriteAllBytes(target, boot.Image);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"No se pudo escribir '{target}': {exception.Message}");
            return CliExitCodes.Diagnostics;
        }

        var stubAddress = boot.Layout.KernelAddress - boot.Layout.StubSize;
        output.WriteLine(
            $"Imagen de arranque escrita: {target} ({boot.Image.Length} byte(s), "
            + $"firma 0x{boot.Image[510]:X2}{boot.Image[511]:X2}).");
        output.WriteLine(
            $"  MBR: {boot.Layout.BootSectorSize} byte(s); stub: {boot.Layout.StubSize} byte(s) en "
            + $"0x{stubAddress:X}; imagen .x64: {boot.Layout.KernelLength} byte(s) en "
            + $"0x{boot.Layout.KernelAddress:X} ({boot.Layout.ChunkCount} bloque(s) de 32 KiB).");

        if (showQemu)
        {
            output.WriteLine();
            output.WriteLine("Ejecuta esta orden para arrancar la imagen en QEMU:");
            output.WriteLine($"  {FormatQemuCommand(target)}");
        }

        return CliExitCodes.Success;
    }

    /// <summary>
    /// Compila el proyecto para ejecutarlo o empaquetarlo. A diferencia de
    /// <c>build</c> no escribe la imagen en disco salvo que el comando lo pida.
    /// </summary>
    private static ImageBuildResult? CompileForExecution(FluentProject project, TextWriter error)
    {
        var compilation = ProjectCompiler.Compile(project);
        WriteDiagnostics(compilation.Diagnostics, error);

        if (!compilation.Success || compilation.Image is not { } image)
        {
            error.WriteLine(
                $"Compilación fallida: {compilation.Diagnostics.Count} diagnóstico(s). "
                + "No se generó ninguna imagen.");
            return null;
        }

        return image;
    }

    private static string FormatQemuCommand(string imagePath)
    {
        var file = imagePath.Contains(',') || imagePath.Contains(' ')
            ? $"\"{imagePath}\""
            : imagePath;
        return $"qemu-system-x86_64 {QemuRuntime.CpuCommandLine} "
            + $"-drive format=raw,file={file},if=ide -serial stdio -display none -no-reboot";
    }

    private static int UsageError(string message, TextWriter error)
    {
        error.WriteLine(message);
        error.WriteLine();
        error.WriteLine(UsageText);
        return CliExitCodes.Usage;
    }

    private static int Info(FluentProject project, TextWriter output)
    {
        WriteProjectSummary(project, output);
        return CliExitCodes.Success;
    }

    private static void WriteProjectSummary(FluentProject project, TextWriter output)
    {
        output.WriteLine($"name:         {project.Name}");
        output.WriteLine($"architecture: {project.Architecture.ToCanonicalName()}");
        output.WriteLine($"entryPoint:   {project.EntryPoint}");
        output.WriteLine($"output:       {project.OutputPath}");

        foreach (var source in project.Sources)
        {
            var state = source.Exists ? "ok" : "falta";
            output.WriteLine($"source:       {source.RelativePath} -> {source.FullPath} [{state}]");
        }
    }

    private static void WriteWorkspaceSummary(FluentWorkspace workspace, TextWriter output)
    {
        output.WriteLine($"name:         {workspace.Name}");
        output.WriteLine($"application:  {workspace.Application.Name}");
        output.WriteLine($"entryPoint:   {workspace.Application.EntryPoint}");
        output.WriteLine($"output:       {workspace.OutputPath}");

        foreach (var project in workspace.Projects)
        {
            var role = project.IsApplication ? FprojSyntax.KindApplication : FprojSyntax.KindPart;
            output.WriteLine($"project:      {project.Name} [{role}] -> {project.ProjectFilePath}");

            foreach (var source in project.Sources)
            {
                var state = source.Exists ? "ok" : "falta";
                output.WriteLine($"source:       {source.RelativePath} -> {source.FullPath} [{state}]");
            }
        }
    }

    private static void WriteDiagnostics(DiagnosticBag diagnostics, TextWriter error)
    {
        foreach (var diagnostic in diagnostics)
        {
            error.WriteLine(diagnostic);
        }
    }

    private static string GetVersion()
    {
        var informationalVersion = typeof(Cli).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            return "0.0.0-local";
        }

        var metadataIndex = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        return metadataIndex < 0
            ? informationalVersion
            : informationalVersion[..metadataIndex];
    }
}
