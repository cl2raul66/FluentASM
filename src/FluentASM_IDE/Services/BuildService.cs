using FluentASM.Build;
using FluentASM.Core.Diagnostics;
using FluentASM.Core.Projects;
using FluentASM.Lsp.Diagnostics;
using FluentASM_IDE.Models;

namespace FluentASM_IDE.Services;

/// <summary>
/// Implementación de <see cref="IBuildService"/> sobre el motor compartido
/// <see cref="ProjectCompiler"/>.
/// </summary>
/// <remarks>
/// El servicio no conoce el editor ni el <em>shell</em>: lee el <c>.fproj</c>,
/// compila en un hilo de trabajo y escribe la imagen de forma atómica. La
/// política de estados y de diagnósticos vive en <c>MainPageViewModel</c>.
/// </remarks>
public sealed class BuildService : IBuildService
{
    private static readonly IReadOnlyDictionary<string, string> EmptySnapshots =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private readonly IncidentRecorder _incidents;

    public BuildService(IncidentRecorder incidents)
    {
        ArgumentNullException.ThrowIfNull(incidents);
        _incidents = incidents;
    }

    /// <inheritdoc />
    public Task<IdeBuildResult> BuildAsync(
        string projectFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectFilePath);

        string fullPath = Path.GetFullPath(projectFilePath);
        return Task.Run(() => BuildCore(fullPath, cancellationToken), cancellationToken);
    }

    private IdeBuildResult BuildCore(string projectFilePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        FprojReadResult read = FprojReader.Read(projectFilePath);
        if (!read.Success || read.Project is not { } project)
        {
            return new IdeBuildResult(
                BuildOutcome.FailedDiagnostics,
                Path.GetFileNameWithoutExtension(projectFilePath),
                OutputPath: null,
                read.Diagnostics.Items,
                EmptySnapshots,
                ErrorMessage: null);
        }

        var snapshots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (SourceFile source in project.Sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            snapshots[source.FullPath] = File.ReadAllText(source.FullPath);
        }

        cancellationToken.ThrowIfCancellationRequested();

        CompileResult compilation;
        try
        {
            compilation = ProjectCompiler.Compile(project, snapshots);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _incidents.RecordInfo(
                "IDE-BUILD",
                $"No se pudo leer una fuente del proyecto: {exception.Message}",
                "BuildService.Compile",
                projectFilePath);
            return new IdeBuildResult(
                BuildOutcome.FailedInfrastructure,
                project.Name,
                project.OutputPath,
                read.Diagnostics.Items,
                snapshots,
                exception.Message);
        }

        var diagnostics = new List<Diagnostic>(
            read.Diagnostics.Items.Count + compilation.Diagnostics.Items.Count);
        diagnostics.AddRange(read.Diagnostics.Items);
        diagnostics.AddRange(compilation.Diagnostics.Items);

        if (!compilation.Success || compilation.Image is not { } image)
        {
            return new IdeBuildResult(
                BuildOutcome.FailedDiagnostics,
                project.Name,
                OutputPath: null,
                diagnostics,
                snapshots,
                ErrorMessage: null);
        }

        cancellationToken.ThrowIfCancellationRequested();

        string outputPath = project.OutputPath;
        string temporaryPath = outputPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temporaryPath, image.Image);
            File.Move(temporaryPath, outputPath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporaryPath);
            _incidents.RecordInfo(
                "IDE-BUILD",
                $"No se pudo escribir '{outputPath}': {exception.Message}",
                "BuildService.WriteImage",
                projectFilePath);
            return new IdeBuildResult(
                BuildOutcome.FailedInfrastructure,
                project.Name,
                outputPath,
                diagnostics,
                snapshots,
                exception.Message);
        }

        return new IdeBuildResult(
            BuildOutcome.Succeeded,
            project.Name,
            outputPath,
            diagnostics,
            snapshots,
            ErrorMessage: null,
            ImageBytes: image.Image);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // El temporal se deja para que el sistema lo limpie; el fallo real
            // ya se comunica al usuario.
        }
    }
}
