using FluentASM.Core.Diagnostics;

namespace FluentASM.Projects;

/// <summary>
/// Resultado de crear un proyecto o un workspace en texto simple.
/// </summary>
public sealed class ScaffoldResult
{
    private ScaffoldResult(IReadOnlyList<string> createdFiles, DiagnosticBag diagnostics)
    {
        CreatedFiles = createdFiles;
        Diagnostics = diagnostics;
    }

    /// <summary>
    /// Archivos creados, relativos al directorio raíz del proyecto o workspace,
    /// en el orden en que se escribieron.
    /// </summary>
    public IReadOnlyList<string> CreatedFiles { get; }

    /// <summary>Diagnósticos emitidos durante la creación.</summary>
    public DiagnosticBag Diagnostics { get; }

    /// <summary>Indica si la creación terminó sin errores.</summary>
    public bool Success => !Diagnostics.HasErrors;

    /// <summary>Crea un resultado correcto.</summary>
    public static ScaffoldResult Succeeded(
        IReadOnlyList<string> createdFiles,
        DiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(createdFiles);
        ArgumentNullException.ThrowIfNull(diagnostics);
        return new ScaffoldResult([.. createdFiles], diagnostics);
    }

    /// <summary>Crea un resultado fallido, conservando los archivos escritos antes del fallo.</summary>
    public static ScaffoldResult Failed(
        DiagnosticBag diagnostics,
        IReadOnlyList<string>? createdFiles = null)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        return new ScaffoldResult(createdFiles is null ? [] : [.. createdFiles], diagnostics);
    }
}
