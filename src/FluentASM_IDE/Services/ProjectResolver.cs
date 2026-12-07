using FluentASM.Core.Projects;
using FluentASM.Projects;
using Microsoft.Extensions.Logging;

namespace FluentASM_IDE.Services;

/// <summary>
/// Resuelve el proyecto y, si procede, el workspace al que pertenece un
/// archivo fuente antes de abrirlo en el IDE.
/// </summary>
/// <remarks>
/// El IDE trabaja con proyectos, no con archivos sueltos. La resolución se
/// hace en dos pasos: primero se busca el <c>.fproj</c> que declara la fuente
/// y después el <c>.fworkspace</c> que incluye ese proyecto. Un workspace
/// tiene prioridad porque es la unidad de publicación.
/// </remarks>
public sealed class ProjectResolver
{
    private readonly ILogger<ProjectResolver>? _logger;

    /// <summary>Crea el resolver con el registro de incidencias del IDE.</summary>
    public ProjectResolver(ILogger<ProjectResolver>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Resuelve el contexto de apertura de un archivo <c>.fasm</c>.
    /// </summary>
    /// <param name="sourcePath">Ruta del archivo fuente, absoluta o relativa.</param>
    /// <returns>
    /// Un resultado de tipo <see cref="SourceProjectKind.Workspace"/>,
    /// <see cref="SourceProjectKind.Project"/> o <see cref="SourceProjectKind.None"/>.
    /// </returns>
    public SourceProjectResolution Resolve(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        string fullSourcePath;
        try
        {
            fullSourcePath = Path.GetFullPath(sourcePath);
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or NotSupportedException
            or PathTooLongException)
        {
            return SourceProjectResolution.None(sourcePath, $"Ruta no válida: {exception.Message}");
        }

        if (!File.Exists(fullSourcePath))
        {
            return SourceProjectResolution.None(
                fullSourcePath,
                $"No se encontró el archivo fuente «{fullSourcePath}».");
        }

        List<string> projectCandidates = FindProjectsDeclaring(fullSourcePath);
        if (projectCandidates.Count == 0)
        {
            return SourceProjectResolution.None(
                fullSourcePath,
                $"No se encontró un proyecto (.fproj) que declare «{Path.GetFileName(fullSourcePath)}». "
                + "Abre su proyecto o workspace para editarlo.");
        }

        if (projectCandidates.Count > 1)
        {
            string projects = string.Join(", ", projectCandidates.Select(Path.GetFileName));
            return SourceProjectResolution.None(
                fullSourcePath,
                $"Varios proyectos declaran «{Path.GetFileName(fullSourcePath)}»: {projects}. "
                + "Abre uno explícitamente.");
        }

        string projectPath = projectCandidates[0];
        List<string> workspaceCandidates = FindWorkspacesIncluding(projectPath);
        if (workspaceCandidates.Count > 1)
        {
            string workspaces = string.Join(", ", workspaceCandidates.Select(Path.GetFileName));
            return SourceProjectResolution.None(
                fullSourcePath,
                $"El proyecto «{Path.GetFileNameWithoutExtension(projectPath)}» pertenece a varios "
                + $"workspaces: {workspaces}. Abre uno explícitamente.");
        }

        if (workspaceCandidates.Count == 1)
        {
            string workspacePath = workspaceCandidates[0];
            _logger?.LogInformation(
                "Fuente {Source} resuelta en el workspace {Workspace} ({Project}).",
                fullSourcePath,
                workspacePath,
                projectPath);
            return SourceProjectResolution.Workspace(fullSourcePath, projectPath, workspacePath);
        }

        _logger?.LogInformation(
            "Fuente {Source} resuelta en el proyecto {Project}.",
            fullSourcePath,
            projectPath);
        return SourceProjectResolution.Project(fullSourcePath, projectPath);
    }

    private static List<string> FindProjectsDeclaring(string sourcePath)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string directory in EnumerateAncestors(Path.GetDirectoryName(sourcePath)))
        {
            foreach (string projectPath in EnumerateFiles(directory, "*.fproj"))
            {
                FprojReadResult read = FprojReader.Read(projectPath);
                if (!read.Success || read.Project is not { } project)
                {
                    continue;
                }

                if (project.Sources.Any(source => PathsEqual(source.FullPath, sourcePath)))
                {
                    candidates.Add(Path.GetFullPath(projectPath));
                }
            }
        }

        return [.. candidates.OrderBy(path => path, StringComparer.OrdinalIgnoreCase)];
    }

    private static List<string> FindWorkspacesIncluding(string projectPath)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string directory in EnumerateAncestors(Path.GetDirectoryName(projectPath)))
        {
            foreach (string workspacePath in EnumerateFiles(directory, "*.fworkspace"))
            {
                WorkspaceReadResult read = WorkspaceReader.Read(workspacePath);
                if (!read.Success || read.Workspace is not { } workspace)
                {
                    continue;
                }

                if (workspace.Projects.Any(project => PathsEqual(project.ProjectFilePath, projectPath)))
                {
                    candidates.Add(Path.GetFullPath(workspacePath));
                }
            }
        }

        return [.. candidates.OrderBy(path => path, StringComparer.OrdinalIgnoreCase)];
    }

    private static IEnumerable<string> EnumerateAncestors(string? directory)
    {
        string? current = directory;
        while (!string.IsNullOrEmpty(current))
        {
            yield return current;

            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent)
                || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            current = parent;
        }
    }

    private static IEnumerable<string> EnumerateFiles(string directory, string pattern)
    {
        string[] files;
        try
        {
            files = Directory.GetFiles(directory, pattern);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (string file in files)
        {
            yield return file;
        }
    }

    private static bool PathsEqual(string left, string right)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(left),
                Path.GetFullPath(right),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or NotSupportedException
            or PathTooLongException)
        {
            return false;
        }
    }
}

/// <summary>Tipo de contexto al que pertenece una fuente.</summary>
public enum SourceProjectKind
{
    /// <summary>No se encontró un proyecto que declare la fuente.</summary>
    None,

    /// <summary>La fuente pertenece a un proyecto simple.</summary>
    Project,

    /// <summary>La fuente pertenece a un proyecto incluido en un workspace.</summary>
    Workspace
}

/// <summary>
/// Resultado de resolver el proyecto y el workspace de un archivo fuente.
/// </summary>
public sealed class SourceProjectResolution
{
    private SourceProjectResolution(
        SourceProjectKind kind,
        string sourceFilePath,
        string? projectFilePath,
        string? workspaceFilePath,
        string? error)
    {
        Kind = kind;
        SourceFilePath = sourceFilePath;
        ProjectFilePath = projectFilePath;
        WorkspaceFilePath = workspaceFilePath;
        Error = error;
    }

    /// <summary>Tipo de contexto resuelto.</summary>
    public SourceProjectKind Kind { get; }

    /// <summary>Ruta absoluta de la fuente.</summary>
    public string SourceFilePath { get; }

    /// <summary>Ruta absoluta del <c>.fproj</c>, si se resolvió.</summary>
    public string? ProjectFilePath { get; }

    /// <summary>Ruta absoluta del <c>.fworkspace</c>, si se resolvió.</summary>
    public string? WorkspaceFilePath { get; }

    /// <summary>Motivo del fallo, si no se resolvió un contexto.</summary>
    public string? Error { get; }

    /// <summary>Indica si la fuente se puede abrir con un proyecto válido.</summary>
    public bool Success => Kind != SourceProjectKind.None;

    /// <summary>Crea un resultado sin proyecto.</summary>
    public static SourceProjectResolution None(string sourceFilePath, string error) =>
        new(SourceProjectKind.None, sourceFilePath, null, null, error);

    /// <summary>Crea un resultado para un proyecto simple.</summary>
    public static SourceProjectResolution Project(string sourceFilePath, string projectFilePath) =>
        new(SourceProjectKind.Project, sourceFilePath, projectFilePath, null, null);

    /// <summary>Crea un resultado para un proyecto incluido en un workspace.</summary>
    public static SourceProjectResolution Workspace(
        string sourceFilePath,
        string projectFilePath,
        string workspaceFilePath) =>
        new(SourceProjectKind.Workspace, sourceFilePath, projectFilePath, workspaceFilePath, null);
}
