using FluentASM.Core.Projects;

namespace FluentASM.Projects;

/// <summary>
/// Unidad de publicación multi-proyecto leída desde un <c>.fworkspace</c>
/// (<c>CONTRIBUTING.md</c>, Decisión 0019).
/// </summary>
/// <remarks>
/// <see cref="Projects"/> conserva el orden de declaración del workspace. La
/// aplicación se resuelve por <see cref="FluentProject.Kind"/> y es la única
/// que produce el artefacto público; las partes solo aportan fuentes.
/// </remarks>
public sealed class FluentWorkspace
{
    private readonly FluentProject[] projects;

    /// <summary>Crea un workspace validado a partir de sus proyectos.</summary>
    /// <param name="name">Nombre del workspace, coincidente con su archivo.</param>
    /// <param name="workspaceFilePath">Ruta absoluta del archivo <c>.fworkspace</c>.</param>
    /// <param name="projects">Proyectos en orden de declaración, con una única aplicación.</param>
    /// <exception cref="ArgumentException">No hay exactamente una aplicación.</exception>
    public FluentWorkspace(
        string name,
        string workspaceFilePath,
        IReadOnlyList<FluentProject> projects)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceFilePath);
        ArgumentNullException.ThrowIfNull(projects);

        Name = name;
        WorkspaceFilePath = Path.GetFullPath(workspaceFilePath);
        WorkspaceDirectory = Path.GetDirectoryName(WorkspaceFilePath)
            ?? Directory.GetCurrentDirectory();
        this.projects = [.. projects];

        var applications = this.projects.Where(project => project.IsApplication).ToArray();
        if (applications.Length != 1)
        {
            throw new ArgumentException(
                "El workspace debe declarar exactamente una aplicación.",
                nameof(projects));
        }

        Application = applications[0];
        Parts = [.. this.projects.Where(project => project.IsPart)];
    }

    /// <summary>Nombre del workspace; coincide con el nombre de su archivo.</summary>
    public string Name { get; }

    /// <summary>Ruta absoluta del archivo <c>.fworkspace</c>.</summary>
    public string WorkspaceFilePath { get; }

    /// <summary>Directorio que contiene el <c>.fworkspace</c>.</summary>
    public string WorkspaceDirectory { get; }

    /// <summary>Proyectos en el orden de declaración del workspace.</summary>
    public IReadOnlyList<FluentProject> Projects => projects;

    /// <summary>Proyecto que declara la entrada y produce el artefacto público.</summary>
    public FluentProject Application { get; }

    /// <summary>Proyectos internos que se componen en la aplicación, en orden de declaración.</summary>
    public IReadOnlyList<FluentProject> Parts { get; }

    /// <summary>
    /// Ruta del único artefacto público. El nombre lo declara la aplicación,
    /// pero el directorio es la raíz del workspace porque esa es la unidad de
    /// publicación (<c>CONTRIBUTING.md</c>, Decisión 0020).
    /// </summary>
    public string OutputPath => Path.Combine(WorkspaceDirectory, Application.OutputFileName);
}
