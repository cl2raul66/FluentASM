using FluentASM.Core.Diagnostics;
using FluentASM.Core.Encoding;
using FluentASM.Core.Projects;
using FluentASM.Core.Semantics;
using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;

namespace FluentASM.Build;

/// <summary>
/// Compila un proyecto FluentASM completo: léxico, sintaxis, análisis semántico
/// y emisión de la imagen plana <c>.x64</c> (<c>CONTRIBUTING.md</c> §«Pipeline»).
/// </summary>
public static class ProjectCompiler
{
    /// <summary>
    /// Encadena todas las fases sobre los archivos declarados en el
    /// <c>.fproj</c> y devuelve la imagen resultante con sus diagnósticos.
    /// </summary>
    /// <remarks>
    /// En Fase 1 los archivos fuente comparten una única tabla de símbolos: sus
    /// definiciones de datos y rutinas se combinan en un solo programa antes de
    /// analizar y emitir, en el orden en que aparecen en el <c>.fproj</c>.
    /// </remarks>
    public static CompileResult Compile(FluentProject project) => Compile(project, sourceTexts: null);

    /// <summary>
    /// Compila el proyecto usando capturas de texto ya leídas, de modo que los
    /// diagnósticos y sus rangos correspondan exactamente al texto compilado.
    /// </summary>
    /// <param name="project">Proyecto resuelto desde el <c>.fproj</c>.</param>
    /// <param name="sourceTexts">
    /// Texto por ruta absoluta de origen. Si un archivo no está en el mapa, se
    /// lee de disco.
    /// </param>
    public static CompileResult Compile(
        FluentProject project,
        IReadOnlyDictionary<string, string>? sourceTexts)
    {
        ArgumentNullException.ThrowIfNull(project);
        return CompileComposition(project.EntryPoint, [project], sourceTexts);
    }

    /// <summary>
    /// Compila una publicación formada por una aplicación y sus partes como una
    /// única unidad de programa. Cada fuente valida su raíz contra su propio
    /// <c>.fproj</c>; los símbolos se resuelven entre todas las fuentes.
    /// </summary>
    /// <param name="entryPoint">Rutina de entrada de la aplicación.</param>
    /// <param name="projects">Proyectos en orden de composición.</param>
    /// <param name="sourceTexts">
    /// Texto por ruta absoluta de origen. Si un archivo no está en el mapa, se
    /// lee de disco.
    /// </param>
    public static CompileResult CompileComposition(
        string entryPoint,
        IReadOnlyList<FluentProject> projects,
        IReadOnlyDictionary<string, string>? sourceTexts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryPoint);
        ArgumentNullException.ThrowIfNull(projects);

        var diagnostics = new DiagnosticBag();
        var parsed = new List<ParsedSource>();
        var roots = new List<CompilationUnitSyntax>();

        foreach (var project in projects)
        {
            foreach (var source in project.Sources)
            {
                var text = sourceTexts is not null
                    && sourceTexts.TryGetValue(source.FullPath, out var snapshot)
                    ? snapshot
                    : File.ReadAllText(source.FullPath);
                var parseResult = Parser.Parse(Lexer.Tokenize(text, source.FullPath));
                foreach (var diagnostic in parseResult.Diagnostics)
                {
                    diagnostics.Add(diagnostic);
                }

                parsed.Add(new ParsedSource(project, source, parseResult.Root));
                roots.Add(parseResult.Root);
            }
        }

        if (parsed.Count == 0)
        {
            diagnostics.Error(
                DiagnosticIds.ProjectFieldMissing,
                "El proyecto no declara ningún archivo fuente en 'source'.");
            return new CompileResult(null, diagnostics);
        }

        if (diagnostics.HasErrors)
        {
            return new CompileResult(null, diagnostics);
        }

        foreach (var (project, source, root) in parsed)
        {
            ValidateProjectName(project, source, root, diagnostics);
        }

        if (diagnostics.HasErrors)
        {
            return new CompileResult(null, diagnostics);
        }

        var unit = SourceComposer.Combine(roots);
        var application = projects.FirstOrDefault(project => project.IsApplication) ?? projects[0];
        var semantics = SemanticAnalyzer.Analyze(unit, diagnostics, application.CpuTarget);
        if (!semantics.Success)
        {
            return new CompileResult(null, diagnostics);
        }

        var image = X64ImageBuilder.Build(unit, semantics, entryPoint, diagnostics);
        return new CompileResult(image.Success ? image : null, diagnostics);
    }

    private static void ValidateProjectName(
        FluentProject project,
        SourceFile source,
        CompilationUnitSyntax root,
        DiagnosticBag diagnostics)
    {
        if (root.ProjectName is not { } name)
        {
            return;
        }

        if (string.Equals(name.Text, project.Name, StringComparison.Ordinal))
        {
            return;
        }

        diagnostics.Error(
            DiagnosticIds.ProjectNameMismatch,
            $"La raíz '{name.Text}' de '{source.RelativePath}' no coincide con el nombre del proyecto '{project.Name}'.",
            name.Location,
            name.Span);
    }

    private sealed record ParsedSource(
        FluentProject Project,
        SourceFile Source,
        CompilationUnitSyntax Root);
}

/// <summary>
/// Resultado de compilar un proyecto: imagen plana (si se generó) y todos los
/// diagnósticos emitidos por las fases.
/// </summary>
/// <param name="Image">Imagen plana construida, o <see langword="null"/> si hubo errores.</param>
/// <param name="Diagnostics">Diagnósticos de léxico, sintaxis, semántica y layout.</param>
public sealed record CompileResult(ImageBuildResult? Image, DiagnosticBag Diagnostics)
{
    /// <summary>Indica si la imagen se generó sin diagnósticos de error.</summary>
    public bool Success => Image is not null && !Diagnostics.HasErrors;
}
