using System.Text;
using FluentASM.Core.Diagnostics;
using FluentASM.Core.Projects;

namespace FluentASM.Projects;

/// <summary>
/// Opciones de creación de un proyecto FluentASM en texto simple
/// (<c>CONTRIBUTING.md</c>, Decisión 0035).
/// </summary>
public sealed record ScaffoldOptions
{
    /// <summary>Nombre del proyecto; coincide con el archivo y con la raíz del fuente.</summary>
    public required string Name { get; init; }

    /// <summary>Arquitectura destino.</summary>
    public Architecture Architecture { get; init; } = Architecture.X64;

    /// <summary>Rutina de entrada; solo se escribe en una aplicación.</summary>
    public string EntryPoint { get; init; } = FprojSyntax.DefaultEntryPoint;

    /// <summary>Nombre del artefacto; por defecto, <c>&lt;nombre&gt;.x64</c>.</summary>
    public string? OutputFileName { get; init; }

    /// <summary>Indica que el proyecto es una parte de un workspace.</summary>
    public bool IsPart { get; init; }
}

/// <summary>
/// Crea en disco un proyecto simple: su <c>.fproj</c> y su fuente
/// <c>sourcesCode.fasm</c> (<c>CONTRIBUTING.md</c>, Decisión 0035).
/// </summary>
/// <remarks>
/// La plantilla mínima solo declara <c>.execute(...)</c> y <c>.initialize()</c>,
/// que son las secciones obligatorias. Nunca sobrescribe un destino existente y
/// escribe con finales de línea LF para que la generación sea determinista.
/// </remarks>
public static class ProjectScaffold
{
    /// <summary>Nombre convencional del archivo fuente de un proyecto.</summary>
    public const string SourceFileName = "sourcesCode.fasm";

    /// <summary>
    /// Crea <c>&lt;parentDirectory&gt;/&lt;nombre&gt;/</c> con el <c>.fproj</c> y
    /// el fuente del proyecto.
    /// </summary>
    /// <param name="parentDirectory">Directorio donde se crea la carpeta del proyecto.</param>
    /// <param name="options">Nombre, arquitectura, entrada y rol del proyecto.</param>
    public static ScaffoldResult Create(string parentDirectory, ScaffoldOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentDirectory);
        ArgumentNullException.ThrowIfNull(options);

        var projectDirectory = Path.GetFullPath(Path.Combine(parentDirectory, options.Name));
        return CreateInDirectory(projectDirectory, options);
    }

    /// <summary>
    /// Crea el proyecto directamente en <paramref name="projectDirectory"/>,
    /// que debe ser una carpeta nueva.
    /// </summary>
    internal static ScaffoldResult CreateInDirectory(string projectDirectory, ScaffoldOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        ArgumentNullException.ThrowIfNull(options);

        var bag = new DiagnosticBag();
        Validate(options, bag);
        if (bag.HasErrors)
        {
            return ScaffoldResult.Failed(bag);
        }

        if (Directory.Exists(projectDirectory) || File.Exists(projectDirectory))
        {
            bag.Error(
                ScaffoldDiagnosticIds.TargetExists,
                $"El destino '{projectDirectory}' ya existe; no se sobrescribe.");
            return ScaffoldResult.Failed(bag);
        }

        var created = new List<string>(2);
        try
        {
            Directory.CreateDirectory(projectDirectory);

            var projectPath = Path.Combine(projectDirectory, options.Name + ".fproj");
            WriteFile(projectPath, BuildProjectFile(options));
            created.Add(Path.GetFileName(projectPath));

            var sourcePath = Path.Combine(projectDirectory, SourceFileName);
            WriteFile(sourcePath, BuildSourceFile(options));
            created.Add(Path.GetFileName(sourcePath));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            bag.Error(
                ScaffoldDiagnosticIds.WriteFailed,
                $"No se pudo crear el proyecto en '{projectDirectory}': {exception.Message}");
            return ScaffoldResult.Failed(bag, created);
        }

        return ScaffoldResult.Succeeded(created, bag);
    }

    /// <summary>Nombre de la rutina que genera la plantilla de un proyecto.</summary>
    internal static string RoutineId(ScaffoldOptions options) =>
        options.IsPart ? options.Name + "Run" : options.EntryPoint;

    /// <summary>Nombre del artefacto declarado por la plantilla.</summary>
    internal static string OutputFileName(ScaffoldOptions options) =>
        options.OutputFileName ?? options.Name + FprojSyntax.OutputExtension;

    /// <summary>Comprueba las opciones antes de escribir cualquier archivo.</summary>
    internal static void Validate(ScaffoldOptions options, DiagnosticBag bag)
    {
        if (!FprojSyntax.IsValidIdentifier(options.Name))
        {
            bag.Error(
                ScaffoldDiagnosticIds.InvalidName,
                $"El nombre de proyecto '{options.Name}' no es válido: debe empezar con "
                + "minúscula y usar camelCase (letras, dígitos y guion bajo).");
        }

        if (options.Architecture != Architecture.X64)
        {
            bag.Error(
                ScaffoldDiagnosticIds.ArchitectureUnsupported,
                $"Arquitectura '{options.Architecture}' no soportada; solo se admite "
                + $"'{ArchitectureNames.SupportedList}'.");
        }

        if (options.IsPart)
        {
            return;
        }

        if (!FprojSyntax.IsValidIdentifier(options.EntryPoint))
        {
            bag.Error(
                ScaffoldDiagnosticIds.InvalidName,
                $"El punto de entrada '{options.EntryPoint}' no es válido: debe empezar con "
                + "minúscula y usar camelCase (letras, dígitos y guion bajo).");
        }

        var output = OutputFileName(options);
        if (!IsPlainFileName(output))
        {
            bag.Error(
                ScaffoldDiagnosticIds.InvalidName,
                $"El nombre de salida '{output}' debe ser un archivo sin carpetas.");
        }
    }

    /// <summary>Texto del archivo <c>.fproj</c> que produce la plantilla.</summary>
    internal static string BuildProjectFile(ScaffoldOptions options)
    {
        var lines = new List<string>();
        if (options.IsPart)
        {
            lines.Add("// Parte de un workspace FluentASM — no se publica de forma independiente.");
            lines.Add($"// Aporta la rutina {RoutineId(options)} a la composición de su aplicación.");
        }
        else
        {
            lines.Add("// Proyecto FluentASM — x64 bare metal.");
            lines.Add("// El nombre debe coincidir con este archivo y con la raíz de sourcesCode.fasm.");
        }

        lines.Add(string.Empty);
        lines.Add($"name = {options.Name}");
        lines.Add($"architecture = {options.Architecture.ToCanonicalName()}");

        if (options.IsPart)
        {
            lines.Add($"kind = {FprojSyntax.KindPart}");
        }
        else
        {
            lines.Add($"entryPoint = {options.EntryPoint}");
        }

        lines.Add($"source = {SourceFileName}");

        if (!options.IsPart)
        {
            lines.Add($"output = {OutputFileName(options)}");
        }

        return string.Join("\n", lines) + "\n";
    }

    /// <summary>Texto del fuente mínimo que produce la plantilla.</summary>
    internal static string BuildSourceFile(ScaffoldOptions options)
    {
        var lines = new[]
        {
            options.Name,
            "    .execute(ex -> {",
            "        ex.routines(rt -> {",
            "            rt.define(d -> {",
            $"                d.id({RoutineId(options)})",
            "                d.run(() -> {",
            "                    Ipr.flowStackJump()",
            "                })",
            "            })",
            "        })",
            "    })",
            "    .initialize()",
        };

        return string.Join("\n", lines) + "\n";
    }

    /// <summary>Escribe un archivo de texto en UTF-8 sin BOM, sin traducir finales de línea.</summary>
    internal static void WriteFile(string path, string text) =>
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    private static bool IsPlainFileName(string value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !value.Contains('/')
        && !value.Contains('\\');
}
