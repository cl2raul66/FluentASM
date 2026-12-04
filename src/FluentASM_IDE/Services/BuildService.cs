using FluentASM.Build;
using FluentASM.Core.Diagnostics;
using FluentASM.Core.Projects;
using FluentASM.Lsp.Diagnostics;
using FluentASM.Projects;
using FluentASM_IDE.Models;

namespace FluentASM_IDE.Services;

/// <summary>
/// Implementación de <see cref="IBuildService"/> sobre el motor compartido
/// <see cref="ProjectCompiler"/> y el publicador <see cref="WorkspacePublisher"/>.
/// </summary>
/// <remarks>
/// El servicio no conoce el editor ni el <em>shell</em>: lee los proyectos,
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

    /// <inheritdoc />
    public Task<IdeBuildResult> PublishAsync(
        FluentWorkspace workspace,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        return Task.Run(() => PublishCore(workspace, cancellationToken), cancellationToken);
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
        CompileResult compilation;
        try
        {
            ReadSnapshots([project], snapshots, cancellationToken);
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

        var diagnostics = Combine(read.Diagnostics, compilation.Diagnostics);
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
        return WriteResult(
            project.Name,
            project.OutputPath,
            projectFilePath,
            image.Image,
            diagnostics,
            snapshots);
    }

    private IdeBuildResult PublishCore(
        FluentWorkspace workspace,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var snapshots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CompileResult compilation;
        try
        {
            ReadSnapshots(workspace.Projects, snapshots, cancellationToken);
            compilation = WorkspacePublisher.Publish(workspace, snapshots);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _incidents.RecordInfo(
                "IDE-BUILD",
                $"No se pudo leer una fuente del workspace: {exception.Message}",
                "BuildService.Publish",
                workspace.WorkspaceFilePath);
            return new IdeBuildResult(
                BuildOutcome.FailedInfrastructure,
                workspace.Application.Name,
                workspace.OutputPath,
                [],
                snapshots,
                exception.Message);
        }

        var diagnostics = new List<Diagnostic>(compilation.Diagnostics.Items.Count);
        diagnostics.AddRange(compilation.Diagnostics.Items);

        if (!compilation.Success || compilation.Image is not { } image)
        {
            return new IdeBuildResult(
                BuildOutcome.FailedDiagnostics,
                workspace.Application.Name,
                OutputPath: null,
                diagnostics,
                snapshots,
                ErrorMessage: null);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return WriteResult(
            workspace.Application.Name,
            workspace.OutputPath,
            workspace.WorkspaceFilePath,
            image.Image,
            diagnostics,
            snapshots);
    }

    private IdeBuildResult WriteResult(
        string projectName,
        string outputPath,
        string projectFilePath,
        byte[] image,
        IReadOnlyList<Diagnostic> diagnostics,
        IReadOnlyDictionary<string, string> snapshots)
    {
        if (!TryWriteImage(image, outputPath, projectFilePath, out string? error))
        {
            return new IdeBuildResult(
                BuildOutcome.FailedInfrastructure,
                projectName,
                outputPath,
                diagnostics,
                snapshots,
                error);
        }

        return new IdeBuildResult(
            BuildOutcome.Succeeded,
            projectName,
            outputPath,
            diagnostics,
            snapshots,
            ErrorMessage: null,
            ImageBytes: image);
    }

    private static void ReadSnapshots(
        IReadOnlyList<FluentProject> projects,
        Dictionary<string, string> snapshots,
        CancellationToken cancellationToken)
    {
        foreach (FluentProject project in projects)
        {
            foreach (SourceFile source in project.Sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                snapshots[source.FullPath] = File.ReadAllText(source.FullPath);
            }
        }
    }

    private static List<Diagnostic> Combine(DiagnosticBag first, DiagnosticBag second)
    {
        var diagnostics = new List<Diagnostic>(first.Items.Count + second.Items.Count);
        diagnostics.AddRange(first.Items);
        diagnostics.AddRange(second.Items);
        return diagnostics;
    }

    private bool TryWriteImage(
        byte[] image,
        string outputPath,
        string projectFilePath,
        out string? error)
    {
        string temporaryPath = outputPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temporaryPath, image);
            File.Move(temporaryPath, outputPath, overwrite: true);
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporaryPath);
            _incidents.RecordInfo(
                "IDE-BUILD",
                $"No se pudo escribir '{outputPath}': {exception.Message}",
                "BuildService.WriteImage",
                projectFilePath);
            error = exception.Message;
            return false;
        }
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
