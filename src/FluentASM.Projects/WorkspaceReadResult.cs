using FluentASM.Core.Diagnostics;

namespace FluentASM.Projects;

/// <summary>
/// Resultado de leer o interpretar un archivo <c>.fworkspace</c>.
/// </summary>
public sealed class WorkspaceReadResult
{
    private WorkspaceReadResult(FluentWorkspace? workspace, DiagnosticBag diagnostics)
    {
        Workspace = workspace;
        Diagnostics = diagnostics;
    }

    /// <summary>Workspace resuelto, o <see langword="null"/> si la lectura falló.</summary>
    public FluentWorkspace? Workspace { get; }

    /// <summary>Diagnósticos emitidos durante la lectura del workspace y sus proyectos.</summary>
    public DiagnosticBag Diagnostics { get; }

    /// <summary>Indica si el workspace se resolvió sin errores.</summary>
    public bool Success => Workspace is not null && !Diagnostics.HasErrors;

    /// <summary>Crea un resultado correcto.</summary>
    public static WorkspaceReadResult Succeeded(FluentWorkspace workspace, DiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(diagnostics);
        return new WorkspaceReadResult(workspace, diagnostics);
    }

    /// <summary>Crea un resultado fallido con los diagnósticos acumulados.</summary>
    public static WorkspaceReadResult Failed(DiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        return new WorkspaceReadResult(null, diagnostics);
    }
}
