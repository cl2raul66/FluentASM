using System.Text;
using FluentASM.Core.Projects;
using FluentASM.Lsp;
using FluentASM.Projects;
using FluentASM_IDE.Common.Services;
using FluentASM_IDE.Models;
using Microsoft.Extensions.Logging;

namespace FluentASM_IDE.Services;

/// <summary>
/// Generaliza el estado de <see cref="ProjectService"/> para abrir un
/// <c>.fworkspace</c> y mantener una sesión por fuente, un proyecto activo y el
/// estado de la publicación.
/// </summary>
/// <remarks>
/// El servicio no toca la interfaz: prepara sesiones, registra el grupo de
/// documentos en el LSP y ofrece operaciones de activación y guardado. El
/// <em>shell</em> conserva la responsabilidad de volcar el estado del editor.
/// </remarks>
public sealed class WorkspaceService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly ProjectService _projectService;
    private readonly ILanguageService _languageService;
    private readonly ILogger<WorkspaceService>? _logger;

    private List<WorkspaceProjectState> _projects = [];
    private string[] _documentUris = [];

    public WorkspaceService(
        ProjectService projectService,
        ILanguageService languageService,
        ILogger<WorkspaceService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(projectService);
        ArgumentNullException.ThrowIfNull(languageService);

        _projectService = projectService;
        _languageService = languageService;
        _logger = logger;
    }

    /// <summary>Workspace abierto, o <see langword="null"/> en modo proyecto simple.</summary>
    public FluentWorkspace? Workspace { get; private set; }

    /// <summary>Indica si hay un workspace multi-proyecto abierto.</summary>
    public bool IsWorkspaceOpen => Workspace is not null;

    /// <summary>Proyectos del workspace en orden de declaración.</summary>
    public IReadOnlyList<WorkspaceProjectState> Projects => _projects;

    /// <summary>Proyecto activo del workspace.</summary>
    public WorkspaceProjectState? ActiveProject { get; private set; }

    /// <summary>Documento activo del proyecto activo.</summary>
    public WorkspaceDocumentSession? ActiveDocument => ActiveProject?.ActiveDocument;

    /// <summary>Estado compartido de la publicación abierta.</summary>
    public WorkspacePublicationState Publication { get; } = new();

    /// <summary>Nombre del proyecto activo, o del proyecto simple abierto.</summary>
    public string? ProjectName => IsWorkspaceOpen
        ? ActiveProject?.Project.Name
        : _projectService.ProjectName;

    /// <summary>Ruta del <c>.fproj</c> del proyecto activo, o del proyecto simple.</summary>
    public string? ProjectFilePath => IsWorkspaceOpen
        ? ActiveProject?.Project.ProjectFilePath
        : _projectService.ProjectFilePath;

    /// <summary>Directorio del proyecto activo, o del proyecto simple.</summary>
    public string? ProjectDirectory => IsWorkspaceOpen
        ? ActiveProject?.Project.ProjectDirectory
        : _projectService.ProjectDirectory;

    /// <summary>Ruta de la fuente activa, o de la fuente simple abierta.</summary>
    public string? SourceFilePath => IsWorkspaceOpen
        ? ActiveDocument?.FullPath
        : _projectService.SourceFilePath;

    /// <summary>Indica si hay un proyecto o workspace abierto.</summary>
    public bool HasProject => IsWorkspaceOpen || _projectService.HasProject;

    /// <summary>Indica si algún documento del workspace tiene cambios pendientes.</summary>
    public bool HasDirtyDocuments => _projects.Any(project => project.IsDirty);

    /// <summary>Número de documentos del workspace con cambios pendientes.</summary>
    public int DirtyDocumentCount =>
        _projects.Sum(project => project.Documents.Count(document => document.IsDirty));

    /// <summary>
    /// Busca el <c>.fworkspace</c> de una carpeta: primero
    /// <c>&lt;nombreCarpeta&gt;.fworkspace</c> y después el único de la carpeta.
    /// </summary>
    /// <param name="folderPath">Carpeta que se quiere abrir.</param>
    public static string? FindWorkspaceFile(string folderPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);

        folderPath = Path.TrimEndingDirectorySeparator(folderPath);
        var candidate = Path.Combine(folderPath, Path.GetFileName(folderPath) + ".fworkspace");
        if (File.Exists(candidate))
        {
            return candidate;
        }

        var files = Directory.GetFiles(folderPath, "*.fworkspace");
        return files.Length == 1 ? files[0] : null;
    }

    /// <summary>
    /// Abre un workspace multi-proyecto, crea una sesión por fuente y registra
    /// el grupo de análisis en el servicio de lenguaje.
    /// </summary>
    /// <param name="workspaceFilePath">Ruta del archivo <c>.fworkspace</c>.</param>
    public WorkspaceOpenResult OpenWorkspace(string workspaceFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceFilePath);

        WorkspaceReadResult read = WorkspaceReader.Read(workspaceFilePath);
        if (!read.Success || read.Workspace is not { } workspace)
        {
            return WorkspaceOpenResult.Failed(FormatDiagnostics(read.Diagnostics));
        }

        var projects = new List<WorkspaceProjectState>(workspace.Projects.Count);
        try
        {
            foreach (FluentProject project in workspace.Projects)
            {
                var documents = new List<WorkspaceDocumentSession>(project.Sources.Count);
                foreach (SourceFile source in project.Sources)
                {
                    string text = DocumentText.Normalize(File.ReadAllText(source.FullPath));
                    documents.Add(new WorkspaceDocumentSession(project, source, text));
                }

                projects.Add(new WorkspaceProjectState(project, documents));
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            _logger?.LogError(
                exception,
                "No se pudo leer una fuente del workspace {Workspace}.",
                workspaceFilePath);
            return WorkspaceOpenResult.Failed(
                $"No se pudo leer una fuente del workspace: {exception.Message}");
        }

        Close();
        Workspace = workspace;
        _projects = projects;
        ActiveProject = projects.Count > 0 ? projects[0] : null;
        Publication.Reset();
        RegisterLanguageServiceGroup(projects);

        _logger?.LogInformation(
            "Workspace abierto: {Name} ({Path}) con {Proyectos} proyecto(s).",
            workspace.Name,
            workspace.WorkspaceFilePath,
            projects.Count);

        return WorkspaceOpenResult.Succeeded(workspace, ActiveDocument?.FullPath);
    }

    /// <summary>Activa un proyecto por nombre y recuerda su documento activo.</summary>
    /// <param name="projectName">Nombre del proyecto declarado en el workspace.</param>
    public bool ActivateProject(string projectName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectName);

        WorkspaceProjectState? target = _projects.FirstOrDefault(
            project => string.Equals(project.Name, projectName, StringComparison.Ordinal));
        if (target is null)
        {
            return false;
        }

        ActiveProject = target;
        if (target.ActiveDocument is null && target.Documents.Count > 0)
        {
            target.ActiveDocument = target.Documents[0];
        }

        return true;
    }

    /// <summary>Activa una fuente concreta y su proyecto.</summary>
    /// <param name="fullPath">Ruta absoluta de la fuente.</param>
    public bool ActivateDocument(string fullPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullPath);

        foreach (WorkspaceProjectState project in _projects)
        {
            WorkspaceDocumentSession? document = project.Documents.FirstOrDefault(
                candidate => string.Equals(
                    candidate.FullPath,
                    fullPath,
                    StringComparison.OrdinalIgnoreCase));
            if (document is null)
            {
                continue;
            }

            project.ActiveDocument = document;
            ActiveProject = project;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Cambia al proyecto siguiente o anterior con <em>wrap</em> sobre el orden
    /// de declaración del workspace.
    /// </summary>
    /// <param name="delta"><c>1</c> para avanzar, <c>-1</c> para retroceder.</param>
    public WorkspaceProjectState? StepProject(int delta)
    {
        if (_projects.Count == 0 || ActiveProject is null)
        {
            return null;
        }

        int current = _projects.IndexOf(ActiveProject);
        if (current < 0)
        {
            current = 0;
        }

        int count = _projects.Count;
        int next = ((current + delta) % count + count) % count;
        ActiveProject = _projects[next];
        if (ActiveProject.ActiveDocument is null && ActiveProject.Documents.Count > 0)
        {
            ActiveProject.ActiveDocument = ActiveProject.Documents[0];
        }

        return ActiveProject;
    }

    /// <summary>
    /// Vuelca el texto y el estado de vista del editor en la sesión activa.
    /// </summary>
    /// <param name="text">Texto normalizado vigente del editor.</param>
    /// <param name="state">Estado de selección, scroll y deshacer capturado por el control.</param>
    public void CaptureActiveDocument(string text, EditorDocumentState? state)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (ActiveDocument is not { } document)
        {
            return;
        }

        document.Text = text;
        if (state is not null)
        {
            document.EditorState = state;
        }
    }

    /// <summary>Guarda la fuente activa con el formato canónico del repositorio.</summary>
    /// <param name="normalizedText">Texto normalizado del editor.</param>
    /// <param name="error">Mensaje de error de E/S, si lo hubo.</param>
    public bool SaveActiveDocument(string normalizedText, out string? error)
    {
        ArgumentNullException.ThrowIfNull(normalizedText);
        error = null;

        if (ActiveDocument is not { } document)
        {
            error = "No hay ninguna fuente activa en el workspace.";
            return false;
        }

        if (!TryWriteDocument(document, normalizedText, out error))
        {
            return false;
        }

        document.Text = normalizedText;
        document.SavedText = normalizedText;
        return true;
    }

    /// <summary>
    /// Guarda todos los documentos del workspace con cambios pendientes. El
    /// documento activo debe haberse formateado y volcado antes de llamar.
    /// </summary>
    /// <param name="error">Primer error de E/S, si lo hubo.</param>
    public int SaveDirtyDocuments(out string? error)
    {
        error = null;
        int saved = 0;
        foreach (WorkspaceProjectState project in _projects)
        {
            foreach (WorkspaceDocumentSession document in project.Documents)
            {
                if (!document.IsDirty)
                {
                    continue;
                }

                if (!TryWriteDocument(document, document.Text, out string? documentError))
                {
                    error ??= documentError;
                    continue;
                }

                document.SavedText = document.Text;
                saved++;
            }
        }

        return saved;
    }

    /// <summary>Cierra el workspace y libera el grupo del servicio de lenguaje.</summary>
    public void Close()
    {
        if (_documentUris.Length > 0)
        {
            _languageService.ClearDocumentGroup(_documentUris[0]);
            foreach (string uri in _documentUris)
            {
                _languageService.CloseDocument(uri);
            }
        }

        _documentUris = [];
        Workspace = null;
        _projects = [];
        ActiveProject = null;
        Publication.Reset();
    }

    private void RegisterLanguageServiceGroup(IReadOnlyList<WorkspaceProjectState> projects)
    {
        // El orden de composición del LSP debe ser el mismo que usa
        // WorkspacePublisher: la aplicación primero y las partes en orden de
        // declaración. El selector del dock conserva el orden original.
        var ordered = new List<WorkspaceProjectState>(projects.Count);
        if (projects.FirstOrDefault(project => project.Project.IsApplication) is { } application)
        {
            ordered.Add(application);
        }

        ordered.AddRange(projects.Where(project => !project.Project.IsApplication));

        var uris = ordered
            .SelectMany(project => project.Documents)
            .Select(document => document.DocumentUri)
            .ToList();
        if (uris.Count == 0)
        {
            return;
        }

        foreach (WorkspaceProjectState project in ordered)
        {
            foreach (WorkspaceDocumentSession document in project.Documents)
            {
                _languageService.OpenDocument(document.DocumentUri, document.Text);
            }
        }

        _documentUris = [.. uris];
        _languageService.SetDocumentGroup(_documentUris[0], _documentUris);
    }

    private bool TryWriteDocument(
        WorkspaceDocumentSession document,
        string normalizedText,
        out string? error)
    {
        error = null;
        try
        {
            string content = normalizedText.Length == 0 ? string.Empty : normalizedText + "\n";
            File.WriteAllText(document.FullPath, content, Utf8NoBom);
            _logger?.LogInformation("Archivo guardado: {Path}", document.FullPath);
            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            _logger?.LogError(exception, "No se pudo guardar '{Path}'.", document.FullPath);
            error = exception.Message;
            return false;
        }
    }

    private static string FormatDiagnostics(FluentASM.Core.Diagnostics.DiagnosticBag diagnostics)
    {
        var messages = new List<string>();
        foreach (FluentASM.Core.Diagnostics.Diagnostic diagnostic in diagnostics)
        {
            messages.Add(
                $"{(diagnostic.Severity == FluentASM.Core.Diagnostics.DiagnosticSeverity.Error ? "Error" : "Advertencia")} "
                + $"{diagnostic.Id}: {diagnostic.Message}");
        }

        return messages.Count == 0
            ? "No se pudo leer el workspace."
            : string.Join("; ", messages);
    }
}

/// <summary>Resultado de abrir un workspace multi-proyecto.</summary>
public sealed class WorkspaceOpenResult
{
    private WorkspaceOpenResult(
        bool success,
        FluentWorkspace? workspace,
        string? sourcePath,
        string? error)
    {
        Success = success;
        Workspace = workspace;
        SourcePath = sourcePath;
        Error = error;
    }

    /// <summary>Indica si el workspace se abrió correctamente.</summary>
    public bool Success { get; }

    /// <summary>Workspace resuelto.</summary>
    public FluentWorkspace? Workspace { get; }

    /// <summary>Ruta de la fuente activa inicial.</summary>
    public string? SourcePath { get; }

    /// <summary>Mensaje de error, si la apertura falló.</summary>
    public string? Error { get; }

    /// <summary>Crea un resultado correcto.</summary>
    public static WorkspaceOpenResult Succeeded(FluentWorkspace workspace, string? sourcePath) =>
        new(true, workspace, sourcePath, null);

    /// <summary>Crea un resultado fallido.</summary>
    public static WorkspaceOpenResult Failed(string error) =>
        new(false, null, null, error);
}
