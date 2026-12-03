using FluentASM_IDE.Models;

namespace FluentASM_IDE.Services;

/// <summary>
/// Compila un proyecto FluentASM desde el IDE usando el mismo motor que el CLI.
/// </summary>
public interface IBuildService
{
    /// <summary>
    /// Compila el proyecto indicado y, si procede, escribe su imagen <c>.x64</c>.
    /// </summary>
    /// <param name="projectFilePath">Ruta absoluta o relativa del <c>.fproj</c>.</param>
    /// <param name="cancellationToken">Cancelación cooperativa entre fases.</param>
    Task<IdeBuildResult> BuildAsync(
        string projectFilePath,
        CancellationToken cancellationToken = default);
}
