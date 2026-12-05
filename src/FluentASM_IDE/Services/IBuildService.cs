using FluentASM.Projects;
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

    /// <summary>
    /// Publica la aplicación de un workspace componiendo sus fuentes con las de
    /// sus partes y escribe únicamente el <c>.x64</c> de la aplicación.
    /// </summary>
    /// <param name="workspace">Workspace leído y validado.</param>
    /// <param name="cancellationToken">Cancelación cooperativa entre fases.</param>
    Task<IdeBuildResult> PublishAsync(
        FluentWorkspace workspace,
        CancellationToken cancellationToken = default);
}
