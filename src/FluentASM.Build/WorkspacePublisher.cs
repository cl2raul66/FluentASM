using FluentASM.Core.Diagnostics;
using FluentASM.Core.Encoding;
using FluentASM.Core.Projects;
using FluentASM.Projects;

namespace FluentASM.Build;

/// <summary>
/// Publica una aplicación multi-proyecto componiendo las fuentes de la
/// aplicación y sus partes en una única compilación
/// (<c>CONTRIBUTING.md</c>, Decisión 0019).
/// </summary>
/// <remarks>
/// El publicador no emite instrucciones: selecciona y ordena los proyectos,
/// valida la publicación y delega en <see cref="ProjectCompiler"/>. Una parte
/// nunca genera un artefacto propio; solo la aplicación declara la salida.
/// </remarks>
public static class WorkspacePublisher
{
    /// <summary>
    /// Compila la aplicación del workspace junto con sus partes como una sola
    /// unidad de programa.
    /// </summary>
    /// <param name="workspace">Workspace validado con una aplicación y al menos una parte.</param>
    /// <param name="sourceTexts">
    /// Texto por ruta absoluta de origen. Si un archivo no está en el mapa, se
    /// lee de disco.
    /// </param>
    public static CompileResult Publish(
        FluentWorkspace workspace,
        IReadOnlyDictionary<string, string>? sourceTexts)
    {
        ArgumentNullException.ThrowIfNull(workspace);

        var diagnostics = new DiagnosticBag();
        if (!ValidatePublication(workspace, diagnostics))
        {
            return new CompileResult(null, diagnostics);
        }

        // La aplicación va primero para que su unidad raíz abra la composición;
        // las partes conservan el orden de declaración del workspace.
        var ordered = new List<FluentProject>(workspace.Projects.Count)
        {
            workspace.Application,
        };
        ordered.AddRange(workspace.Parts);

        return ProjectCompiler.CompileComposition(
            workspace.Application.EntryPoint,
            ordered,
            sourceTexts);
    }

    private static bool ValidatePublication(
        FluentWorkspace workspace,
        DiagnosticBag diagnostics)
    {
        if (workspace.Parts.Count == 0)
        {
            diagnostics.Error(
                WorkspaceDiagnosticIds.WorkspacePartMissing,
                "Un workspace multi-proyecto debe declarar al menos una parte con 'kind = "
                + $"{FprojSyntax.KindPart}'.");
        }

        foreach (var part in workspace.Parts)
        {
            if (part.Architecture == workspace.Application.Architecture)
            {
                continue;
            }

            diagnostics.Error(
                WorkspaceDiagnosticIds.WorkspaceArchitectureMismatch,
                $"La parte '{part.Name}' usa arquitectura {part.Architecture} y la aplicación "
                + $"'{workspace.Application.Name}' usa {workspace.Application.Architecture}; "
                + "toda la publicación debe compartirla.");
        }

        return !diagnostics.HasErrors;
    }
}
