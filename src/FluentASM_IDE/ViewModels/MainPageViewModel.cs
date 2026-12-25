using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FluentASM.Core.Execution;
using FluentASM.Lsp.Diagnostics;
using FluentASM.Projects;
using FluentASM_IDE.Common.Services;
using FluentASM_IDE.Messages;
using FluentASM_IDE.Models;
using FluentASM_IDE.Services;
using CoreSeverity = FluentASM.Core.Diagnostics.DiagnosticSeverity;

namespace FluentASM_IDE.ViewModels;

/// <summary>
/// ViewModel del <em>shell</em>: coordina los atajos globales, la gestión de
/// proyecto y los paneles externos (dock de estado y paleta de comandos).
/// <para>
/// El documento, el cursor, los diagnósticos y el IntelliSense pertenecen al
/// componente de edición (<see cref="EditorViewModel"/>), que es independiente
/// del shell. Aquí solo se resuelve qué hacer cuando el editor pide una acción
/// que lo trasciende.
/// </para>
/// </summary>
public partial class MainPageViewModel : UiThreadRecipient,
    IRecipient<PaletteCommandExecutedMessage>,
    IRecipient<DocumentDirtyChangedMessage>,
    IRecipient<OpenIncidentsPaletteMessage>,
    IRecipient<ActivateWorkspaceProjectMessage>,
    IRecipient<ActivateWorkspaceDocumentMessage>
{
    public const string WindowTitle = "FluentASM IDE";

    private readonly ProjectService _projectService;
    private readonly WorkspaceService _workspaceService;
    private readonly IBuildService _buildService;
    private readonly IQemuRunnerService _qemuRunner;
    private readonly IncidentRecorder _incidentRecorder;
    private bool _operationInProgress;
    private int _operationSequence;
    private string? _lastOutputPath;
    private long? _lastOutputSize;
    private string? _lastImagePath;

    /// <summary>Componente de edición independiente del shell.</summary>
    public EditorViewModel Editor { get; }

    /// <summary>Dock de estado inferior; recibe las variaciones por mensajería.</summary>
    public StatusDockViewModel StatusDock { get; }

    /// <summary>Paleta de comandos y ayuda independiente del shell.</summary>
    public CommandPaletteViewModel CommandPalette { get; }

    /// <summary>Paleta de incidencias (errores y advertencias) independiente del shell.</summary>
    public IncidentsPaletteViewModel IncidentsPalette { get; }

    /// <summary>Servicio de apertura y guardado de proyectos (.fproj + .fasm).</summary>
    public ProjectService ProjectService => _projectService;

    /// <summary>Servicio de workspaces multi-proyecto y sesiones por fuente.</summary>
    public WorkspaceService WorkspaceService => _workspaceService;

    /// <summary>Indica si hay un workspace multi-proyecto abierto.</summary>
    public bool IsWorkspaceOpen => _workspaceService.IsWorkspaceOpen;

    public string StatusText
    {
        get => StatusDock.StatusText;
        set => StatusDock.StatusText = value;
    }

    /// <summary>Mensaje por defecto de la superficie de bienvenida sin proyecto.</summary>
    public const string DefaultWelcomeMessage = "Abre un proyecto para comenzar.";

    private string _welcomeMessage = DefaultWelcomeMessage;

    /// <summary>
    /// Mensaje contextual de la bienvenida que se muestra cuando no hay un
    /// documento abierto. Nunca describe opciones de escritura.
    /// </summary>
    public string WelcomeMessage
    {
        get => _welcomeMessage;
        private set => SetProperty(ref _welcomeMessage, value);
    }

    private BuildState _compilation = BuildState.NotCompiled;

    /// <summary>Estado persistente de la última compilación.</summary>
    public BuildState Compilation
    {
        get => _compilation;
        private set
        {
            if (_compilation == value)
            {
                return;
            }

            _compilation = value;
            if (_workspaceService.IsWorkspaceOpen)
            {
                _workspaceService.Publication.Compilation = value;
            }

            Messenger.Send(new BuildStateChangedMessage(value));
        }
    }

    private ExecutionState _execution = ExecutionState.NotRun;

    /// <summary>Estado persistente del último intento de ejecución.</summary>
    public ExecutionState Execution
    {
        get => _execution;
        private set
        {
            if (_execution == value)
            {
                return;
            }

            _execution = value;
            if (_workspaceService.IsWorkspaceOpen)
            {
                _workspaceService.Publication.Execution = value;
            }

            Messenger.Send(new ExecutionStateChangedMessage(value));
        }
    }

    public bool IsCommandPaletteOpen
    {
        get => CommandPalette.IsOpen;
        set => CommandPalette.IsOpen = value;
    }

    /// <summary>Indica si alguna de las dos paletas está abierta.</summary>
    public bool IsAnyPaletteOpen => CommandPalette.IsOpen || IncidentsPalette.IsOpen;

    public string CommandQuery
    {
        get => CommandPalette.CommandQuery;
        set => CommandPalette.CommandQuery = value;
    }

    public ObservableCollection<CommandPaletteItem> FilteredCommands => CommandPalette.FilteredCommands;

    /// <summary>Nombre del proyecto abierto (campo <c>name</c> del <c>.fproj</c>).</summary>
    public string ProjectName { get; private set; } = string.Empty;

    /// <summary>Ruta del archivo fuente <c>.fasm</c> abierto.</summary>
    public string SourceFilePath { get; private set; } = string.Empty;

    /// <summary>Indica si hay un proyecto real abierto (no el ejemplo en memoria).</summary>
    public bool IsProjectOpen { get; private set; }

    /// <summary>Indica si hay cambios sin guardar en el documento o workspace abierto.</summary>
    public bool HasUnsavedChanges => Editor.IsDirty || _workspaceService.HasDirtyDocuments;

    /// <summary>Se dispara cuando el usuario pide abrir un proyecto o archivo.</summary>
    public event Action? OpenProjectRequested;

    /// <summary>Se dispara cuando el usuario pide guardar el archivo fuente.</summary>
    public event Action? SaveRequested;

    /// <summary>Se dispara cuando la paleta de comandos se abre y hay que enfocarla.</summary>
    public event Action? PaletteOpened;

    /// <summary>Se dispara cuando la paleta de incidencias se abre y hay que enfocarla.</summary>
    public event Action? IncidentsPaletteOpened;

    /// <summary>
    /// Crea el ViewModel del shell con las dependencias inyectadas por el
    /// contenedor de la aplicación.
    /// </summary>
    public MainPageViewModel(
        ProjectService projectService,
        WorkspaceService workspaceService,
        IBuildService buildService,
        IQemuRunnerService qemuRunner,
        IncidentRecorder incidentRecorder,
        IMessenger messenger,
        EditorViewModel editor,
        StatusDockViewModel statusDock,
        CommandPaletteViewModel commandPalette,
        IncidentsPaletteViewModel incidentsPalette)
        : base(messenger)
    {
        ArgumentNullException.ThrowIfNull(projectService);
        ArgumentNullException.ThrowIfNull(workspaceService);
        ArgumentNullException.ThrowIfNull(buildService);
        ArgumentNullException.ThrowIfNull(qemuRunner);
        ArgumentNullException.ThrowIfNull(incidentRecorder);
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(statusDock);
        ArgumentNullException.ThrowIfNull(commandPalette);
        ArgumentNullException.ThrowIfNull(incidentsPalette);

        _projectService = projectService;
        _workspaceService = workspaceService;
        _buildService = buildService;
        _qemuRunner = qemuRunner;
        _incidentRecorder = incidentRecorder;
        Editor = editor;
        StatusDock = statusDock;
        CommandPalette = commandPalette;
        IncidentsPalette = incidentsPalette;

        Editor.ShellCommandRequested += OnShellCommandRequested;

        IsActive = true;

        // La paleta ya está construida: publica la vista persistida para que la
        // descripción de /statusdock-view sea correcta desde el arranque.
        StatusDock.PublishViewMode();
    }

    /// <summary>
    /// Aplica el tema a los componentes independientes mediante mensajería.
    /// </summary>
    public void UpdateTheme(bool isDark)
        => Messenger.Send(new ThemeChangedMessage(isDark));

    /// <summary>Abre la paleta de comandos y ayuda (Ctrl+/).</summary>
    public void OpenCommandPalette()
    {
        // Las dos paletas son independientes, pero no se superponen: abrir una
        // cierra la otra.
        IncidentsPalette.Close();
        CommandPalette.OpenCommands();
        PaletteOpened?.Invoke();
    }

    /// <summary>Abre la paleta de incidencias: errores y advertencias (Ctrl+.).</summary>
    public void OpenIncidentsPalette() => OpenIncidentsPaletteCore(null);

    /// <summary>
    /// Abre la paleta de incidencias filtrada por una de sus dos listas. La
    /// usan los contadores del dock de estado.
    /// </summary>
    public void OpenIncidentsPalette(IncidentSection section) => OpenIncidentsPaletteCore(section);

    /// <summary>
    /// Puerta única de la paleta de incidencias. Sin documento o sin
    /// incidencias no se abre: el estado se comunica en el dock en vez de
    /// mostrar una superficie vacía.
    /// </summary>
    private void OpenIncidentsPaletteCore(IncidentSection? section)
    {
        if (!Editor.HasOpenDocument)
        {
            StatusText = IdeStatusMessages.NoActiveDocument;
            return;
        }

        if (!IncidentsPalette.HasIncidents)
        {
            StatusText = IdeStatusMessages.NoActiveIncidents;
            return;
        }

        CommandPalette.Close();

        bool opened = section is { } requested
            ? IncidentsPalette.Open(requested)
            : IncidentsPalette.Open();

        if (!opened)
        {
            StatusText = IdeStatusMessages.NoActiveIncidents;
            return;
        }

        ClearStaleIncidentsStatus();
        IncidentsPaletteOpened?.Invoke();
    }

    /// <summary>
    /// Borra el aviso de «sin incidencias» cuando la paleta se abre con datos:
    /// el mensaje anterior dejaría de ser cierto y contradiría la lista.
    /// </summary>
    private void ClearStaleIncidentsStatus()
    {
        if (string.Equals(StatusText, IdeStatusMessages.NoActiveDocument, StringComparison.Ordinal) ||
            string.Equals(StatusText, IdeStatusMessages.NoActiveIncidents, StringComparison.Ordinal))
        {
            StatusText = string.Empty;
        }
    }

    /// <summary>
    /// Muestra la superficie de bienvenida con un mensaje contextual. Se usa
    /// cuando la activación de un archivo no permite resolver un proyecto.
    /// </summary>
    /// <param name="message">Mensaje concreto; si es nulo o vacío se usa el predeterminado.</param>
    public void ShowWelcomeWithoutProject(string? message = null)
    {
        WelcomeMessage = string.IsNullOrWhiteSpace(message)
            ? DefaultWelcomeMessage
            : message;
    }

    /// <summary>Abre la paleta con un prefijo ya escrito (por ejemplo, «/»).</summary>
    [RelayCommand]
    public void OpenCommandPaletteWithPrefix(string prefix) => CommandPalette.OpenWithPrefix(prefix);

    /// <summary>Cierra la paleta de comandos.</summary>
    [RelayCommand]
    public void CloseCommandPalette() => CommandPalette.Close();

    /// <summary>Cierra la paleta de incidencias.</summary>
    [RelayCommand]
    public void CloseIncidentsPalette() => IncidentsPalette.Close();

    /// <summary>
    /// Abre un proyecto simple y activa la fuente indicada, la carga en el
    /// componente de edición y sincroniza el título y el estado del shell.
    /// </summary>
    /// <param name="sourcePath">Fuente que se quiere activar dentro del proyecto.</param>
    /// <param name="projectFilePath">Ruta del <c>.fproj</c>; obligatoria.</param>
    public void OpenProject(string sourcePath, string projectFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectFilePath);

        var fullSourcePath = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullSourcePath))
        {
            throw new FileNotFoundException($"No se encontró el archivo fuente '{fullSourcePath}'.");
        }

        ProjectOpenResult openResult = _projectService.OpenFproj(projectFilePath, fullSourcePath);
        if (!openResult.Success)
        {
            StatusText = $"Error al abrir proyecto: {openResult.Error}";
            return;
        }

        string sourceText;
        try
        {
            sourceText = File.ReadAllText(_projectService.SourceFilePath!);
        }
        catch (Exception ex)
        {
            StatusText = $"No se pudo leer el archivo fuente: {ex.Message}";
            return;
        }

        _workspaceService.Close();
        IsProjectOpen = _projectService.HasProject;
        ProjectName = _projectService.ProjectName ?? string.Empty;
        SourceFilePath = _projectService.SourceFilePath ?? string.Empty;
        WelcomeMessage = DefaultWelcomeMessage;

        // El editor es el dueño del documento: abre el archivo en el LSP y
        // publica el texto normalizado para que la vista lo muestre. La línea
        // base se toma del texto realmente cargado: abrir no es una edición y
        // ninguna normalización de RichEditBox puede marcarlo como modificado.
        Editor.OpenDocument(DocumentText.Normalize(sourceText), SourceFilePath);
        EditorDocumentState? loadedState = Editor.CaptureDocumentState();
        if (loadedState is not null)
        {
            Editor.UpdateCurrentText(loadedState.Text);
        }

        Editor.MarkSaved(loadedState?.Text ?? Editor.CurrentText);
        Editor.ClearBuildDiagnostics();
        _operationSequence++;
        Compilation = BuildState.NotCompiled;
        Execution = ExecutionState.NotRun;
        ResetPublicationArtifacts();
        PublishWorkspaceProjects();

        UpdateProjectPresentation();
        if (_projectService.IsPart)
        {
            StatusText = $"Parte abierta: {ProjectName} ({SourceFilePath}). "
                + "Solo se publica desde su workspace.";
        }
        else
        {
            StatusText = $"Proyecto abierto: {ProjectName} ({SourceFilePath})";
        }
    }

    /// <summary>
    /// Abre un workspace multi-proyecto y activa la fuente indicada o, si no se
    /// indica, el primer documento declarado.
    /// </summary>
    /// <param name="workspaceFilePath">Ruta del archivo <c>.fworkspace</c>.</param>
    /// <param name="initialSourcePath">
    /// Fuente que se quiere activar. Si es nula o no pertenece al workspace, se
    /// usa el primer documento.
    /// </param>
    public bool OpenWorkspace(string workspaceFilePath, string? initialSourcePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceFilePath);

        WorkspaceOpenResult result = _workspaceService.OpenWorkspace(workspaceFilePath);
        if (!result.Success)
        {
            StatusText = $"Error al abrir workspace: {result.Error}";
            return false;
        }

        _projectService.Clear();
        IsProjectOpen = true;
        WelcomeMessage = DefaultWelcomeMessage;
        _operationSequence++;
        Compilation = _workspaceService.Publication.Compilation;
        Execution = _workspaceService.Publication.Execution;
        ResetPublicationArtifacts();
        ActivateActiveWorkspaceDocument();

        StatusText = $"Workspace abierto: {_workspaceService.Workspace?.Name} "
            + $"({_workspaceService.Projects.Count} proyecto(s))";

        if (!string.IsNullOrWhiteSpace(initialSourcePath))
        {
            ActivateWorkspaceDocument(initialSourcePath);
        }

        return true;
    }

    /// <summary>Activa un proyecto del workspace y restaura su documento recordado.</summary>
    /// <param name="projectName">Nombre del proyecto declarado en el workspace.</param>
    public bool ActivateWorkspaceProject(string projectName)
    {
        if (!_workspaceService.IsWorkspaceOpen)
        {
            return false;
        }

        if (string.Equals(
                _workspaceService.ActiveProject?.Name,
                projectName,
                StringComparison.Ordinal))
        {
            return true;
        }

        CaptureActiveWorkspaceDocument();
        if (!_workspaceService.ActivateProject(projectName))
        {
            return false;
        }

        ActivateActiveWorkspaceDocument();
        StatusText = $"Proyecto activo: {ProjectName}";
        Editor.RequestFocus();
        return true;
    }

    /// <summary>Activa una fuente concreta sin cambiar de proyecto.</summary>
    /// <param name="fullPath">Ruta absoluta de la fuente.</param>
    public bool ActivateWorkspaceDocument(string fullPath)
    {
        if (!_workspaceService.IsWorkspaceOpen)
        {
            return false;
        }

        if (string.Equals(
                _workspaceService.ActiveDocument?.FullPath,
                fullPath,
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        CaptureActiveWorkspaceDocument();
        if (!_workspaceService.ActivateDocument(fullPath))
        {
            return false;
        }

        ActivateActiveWorkspaceDocument();
        StatusText = $"Documento activo: {Path.GetFileName(fullPath)}";
        Editor.RequestFocus();
        return true;
    }

    /// <summary>
    /// Cambia al proyecto siguiente o anterior del workspace con <em>wrap</em>.
    /// No recorre fuentes dentro de un mismo proyecto.
    /// </summary>
    /// <param name="delta"><c>1</c> para avanzar, <c>-1</c> para retroceder.</param>
    public void CycleWorkspaceProject(int delta)
    {
        if (!_workspaceService.IsWorkspaceOpen || _workspaceService.Projects.Count <= 1)
        {
            return;
        }

        CaptureActiveWorkspaceDocument();
        if (_workspaceService.StepProject(delta) is null)
        {
            return;
        }

        ActivateActiveWorkspaceDocument();
        StatusText = $"Proyecto activo: {ProjectName}";
    }

    /// <summary>
    /// Guarda el documento vigente. En un workspace se formatea y guarda la
    /// fuente activa; el resto de documentos conserva sus cambios en memoria
    /// hasta el siguiente build, que guarda toda la publicación.
    /// </summary>
    public bool SaveSource()
    {
        if (!string.IsNullOrWhiteSpace(Editor.CurrentText))
        {
            Editor.RequestFormatForSave();
        }

        string text = Editor.CurrentText;
        if (_workspaceService.IsWorkspaceOpen)
        {
            CaptureActiveWorkspaceDocument();
            if (!_workspaceService.SaveActiveDocument(text, out string? error))
            {
                StatusText = $"No se pudo guardar el archivo: {error}";
                return false;
            }

            Editor.MarkSaved(text);
            PublishWorkspaceProjects();
            StatusText = $"Guardado: {SourceFilePath}";
            return true;
        }

        if (!_projectService.SaveSource(text))
        {
            StatusText = "No se pudo guardar el archivo.";
            return false;
        }

        Editor.MarkSaved(text);
        StatusText = $"Guardado: {SourceFilePath}";
        return true;
    }

    /// <summary>
    /// Número real de documentos con cambios pendientes en la publicación
    /// abierta, incluidos los documentos inactivos del workspace.
    /// </summary>
    public int UnsavedDocumentCount => _workspaceService.IsWorkspaceOpen
        ? _workspaceService.Projects.Sum(
            project => project.Documents.Count(IsDocumentDirty))
        : (Editor.IsDirty ? 1 : 0);

    /// <summary>
    /// Guarda todos los documentos sucios antes de cerrar el IDE. El documento
    /// activo conserva la política actual de formato al guardar; los inactivos
    /// se escriben tal como están en su sesión. No compila ni ejecuta.
    /// </summary>
    /// <returns><c>true</c> si no queda ningún documento sucio.</returns>
    public bool SaveAllForClose()
    {
        if (!_workspaceService.IsWorkspaceOpen)
        {
            return SaveSource();
        }

        if (!string.IsNullOrWhiteSpace(Editor.CurrentText))
        {
            Editor.RequestFormatForSave();
        }

        CaptureActiveWorkspaceDocument();
        _workspaceService.SaveDirtyDocuments(out string? error);
        if (error is not null)
        {
            StatusText = $"No se pudieron guardar todos los documentos: {error}";
            return false;
        }

        Editor.MarkSaved(Editor.CurrentText);
        PublishWorkspaceProjects();
        UpdateProjectPresentation();
        StatusText = "Documentos guardados. Cerrando el IDE.";
        return true;
    }

    private void CaptureActiveWorkspaceDocument()
    {
        if (!_workspaceService.IsWorkspaceOpen)
        {
            return;
        }

        EditorDocumentState? state = Editor.CaptureDocumentState();
        _workspaceService.CaptureActiveDocument(
            state?.Text ?? DocumentText.Normalize(Editor.CurrentText),
            state);
    }

    private void ActivateActiveWorkspaceDocument()
    {
        WorkspaceDocumentSession? session = _workspaceService.ActiveDocument;
        if (session is null)
        {
            return;
        }

        bool wasDirty = session.IsDirty;
        Editor.OpenDocument(session.Text, session.FullPath);
        Editor.RestoreDocumentState(session.EditorState);

        // Sincroniza la sesión con el texto realmente cargado. Si la sesión
        // estaba limpia, la línea base también se actualiza: una diferencia de
        // normalización al abrir no es un cambio del usuario. Si estaba sucia,
        // se conserva su línea base para no perder la edición pendiente.
        EditorDocumentState? loadedState = Editor.CaptureDocumentState();
        string loadedText = loadedState?.Text ?? Editor.CurrentText;
        Editor.UpdateCurrentText(loadedText);
        session.Text = loadedText;
        if (!wasDirty)
        {
            session.SavedText = loadedText;
        }

        if (loadedState is not null)
        {
            session.EditorState = loadedState;
        }

        Editor.MarkSaved(session.SavedText);
        SourceFilePath = session.FullPath;
        ProjectName = _workspaceService.ActiveProject?.Project.Name ?? string.Empty;
        ApplyPublicationDiagnostics();
        UpdateProjectPresentation();
        PublishWorkspaceProjects();
    }

    private void ApplyPublicationDiagnostics()
    {
        if (_workspaceService.Publication.Diagnostics.Count == 0)
        {
            Editor.ClearBuildDiagnostics();
            return;
        }

        Editor.ApplyBuildDiagnostics(
            _workspaceService.Publication.Diagnostics,
            _workspaceService.Publication.SourceSnapshots);
    }

    private void PublishWorkspaceProjects()
    {
        if (!_workspaceService.IsWorkspaceOpen)
        {
            Messenger.Send(new WorkspaceProjectsChangedMessage(
                IsWorkspace: false,
                ActiveProjectName: string.Empty,
                Projects: [],
                Sources: []));
            return;
        }

        WorkspaceProjectState? activeProject = _workspaceService.ActiveProject;
        var projects = _workspaceService.Projects
            .Select(project => new WorkspaceProjectItem(
                project.Name,
                project.Project.IsPart ? "part" : "application",
                ReferenceEquals(project, activeProject),
                IsProjectDirty(project)))
            .ToList();

        var sources = activeProject?.Documents
            .Select(document => new WorkspaceSourceItem(
                document.FileName,
                document.FullPath,
                document == _workspaceService.ActiveDocument,
                IsDocumentDirty(document)))
            .ToList() ?? [];

        Messenger.Send(new WorkspaceProjectsChangedMessage(
            IsWorkspace: true,
            ActiveProjectName: activeProject?.Name ?? string.Empty,
            Projects: projects,
            Sources: sources));
    }

    private bool IsProjectDirty(WorkspaceProjectState project) =>
        project.Documents.Any(IsDocumentDirty);

    private bool IsDocumentDirty(WorkspaceDocumentSession document) =>
        ReferenceEquals(document, _workspaceService.ActiveDocument)
            ? Editor.IsDirty
            : document.IsDirty;

    /// <summary>
    /// Compila el proyecto abierto (Ctrl+B / <c>/build</c>): formatea el
    /// documento completo, guarda los cambios pendientes y ejecuta el motor
    /// compartido en segundo plano.
    /// </summary>
    [RelayCommand]
    public Task BuildProjectAsync() => CompileProjectAsync(launch: false);

    /// <summary>
    /// Compila y ejecuta el proyecto abierto en QEMU (F5 / <c>/run</c>).
    /// </summary>
    public Task RunProjectAsync() => CompileProjectAsync(launch: true);

    /// <summary>
    /// Núcleo compartido por compilación y ejecución. La puerta de operación
    /// cubre formateo, guardado, <c>.x64</c>, <c>.img</c> y lanzamiento para que
    /// dos solicitudes nunca se solapen.
    /// </summary>
    private async Task CompileProjectAsync(bool launch)
    {
        if (!IsProjectOpen || GetCurrentPublicationId() is not { } publicationId)
        {
            if (launch)
            {
                Execution = ExecutionState.NotRun;
            }

            StatusText = launch
                ? "Ejecución no disponible: abre un proyecto FluentASM."
                : "Compilación no disponible: abre un proyecto FluentASM.";
            return;
        }

        // Una parte abierta fuera de su workspace se puede editar, pero no
        // publica ni lanza QEMU por sí misma.
        if (!_workspaceService.IsWorkspaceOpen && _projectService.IsPart)
        {
            if (launch)
            {
                Execution = ExecutionState.NotRun;
            }

            StatusText = launch
                ? "Ejecución no disponible: una parte solo se publica desde su workspace."
                : "Compilación no disponible: una parte solo se publica desde su workspace.";
            return;
        }

        if (string.IsNullOrWhiteSpace(Editor.CurrentText))
        {
            if (launch)
            {
                Execution = ExecutionState.NotRun;
            }

            StatusText = launch
                ? "Ejecución no disponible: escribe código antes de ejecutar."
                : "Compilación no disponible: escribe código antes de compilar.";
            return;
        }

        if (_operationInProgress)
        {
            StatusText = launch
                ? "Ya hay una compilación o ejecución en proceso."
                : "Ya hay una compilación en proceso.";
            return;
        }

        _operationInProgress = true;
        int operationId = ++_operationSequence;
        string capturedPublication = publicationId;
        FluentWorkspace? workspace = _workspaceService.IsWorkspaceOpen
            ? _workspaceService.Workspace
            : null;

        try
        {
            if (launch)
            {
                Execution = ExecutionState.Running;
            }

            Compilation = BuildState.Running;
            Editor.ClearBuildDiagnostics();

            if (!Editor.RequestFormatForBuild())
            {
                Compilation = BuildState.Failed;
                if (launch)
                {
                    Execution = ExecutionState.Failed;
                }

                StatusText = launch
                    ? "No se pudo formatear el documento; no se ejecutó."
                    : "No se pudo formatear el documento; no se compiló.";
                return;
            }

            string capturedText = Editor.CurrentText;
            if (workspace is not null)
            {
                CaptureActiveWorkspaceDocument();
                if (Editor.IsDirty)
                {
                    if (!_workspaceService.SaveActiveDocument(capturedText, out string? saveError))
                    {
                        Compilation = BuildState.Failed;
                        if (launch)
                        {
                            Execution = ExecutionState.Failed;
                        }

                        StatusText = launch
                            ? $"No se pudo guardar el archivo; no se ejecutó: {saveError}"
                            : $"No se pudo guardar el archivo; no se compiló: {saveError}";
                        return;
                    }

                    Editor.MarkSaved(capturedText);
                }

                _workspaceService.SaveDirtyDocuments(out string? workspaceError);
                if (workspaceError is not null)
                {
                    Compilation = BuildState.Failed;
                    if (launch)
                    {
                        Execution = ExecutionState.Failed;
                    }

                    StatusText = launch
                        ? $"No se pudo guardar el workspace; no se ejecutó: {workspaceError}"
                        : $"No se pudo guardar el workspace; no se compiló: {workspaceError}";
                    return;
                }

                PublishWorkspaceProjects();
            }
            else if (Editor.IsDirty)
            {
                if (!_projectService.SaveSource(capturedText))
                {
                    Compilation = BuildState.Failed;
                    if (launch)
                    {
                        Execution = ExecutionState.Failed;
                    }

                    StatusText = launch
                        ? "No se pudo guardar el archivo; no se ejecutó."
                        : "No se pudo guardar el archivo; no se compiló.";
                    return;
                }

                Editor.MarkSaved(capturedText);
            }

            IdeBuildResult result = workspace is not null
                ? await _buildService.PublishAsync(workspace)
                : await _buildService.BuildAsync(capturedPublication);
            if (operationId != _operationSequence)
            {
                return;
            }

            ApplyBuildResult(result, capturedPublication, capturedText, workspace is not null);
            if (!launch)
            {
                return;
            }

            if (result.Outcome != BuildOutcome.Succeeded)
            {
                Execution = ExecutionState.Failed;
                return;
            }

            LaunchBuiltImage(result, capturedPublication, operationId);
        }
        catch (OperationCanceledException)
        {
            Compilation = BuildState.Failed;
            if (launch)
            {
                Execution = ExecutionState.Failed;
            }

            StatusText = launch ? "Ejecución cancelada." : "Compilación cancelada.";
        }
        catch (Exception ex)
        {
            _incidentRecorder.RecordException(
                ex,
                "MainPageViewModel.CompileProjectAsync",
                capturedPublication);
            Compilation = BuildState.Failed;
            if (launch)
            {
                Execution = ExecutionState.Failed;
            }

            StatusText = launch
                ? $"Error inesperado al ejecutar: {ex.Message}"
                : $"Error inesperado al compilar: {ex.Message}";
        }
        finally
        {
            _operationInProgress = false;
        }
    }

    /// <summary>
    /// Empaqueta los bytes del build recién terminado y lanza QEMU. Solo se
    /// llama desde una operación de ejecución que todavía posee la puerta.
    /// </summary>
    private void LaunchBuiltImage(
        IdeBuildResult result,
        string publicationId,
        int operationId)
    {
        if (operationId != _operationSequence
            || !IsProjectOpen
            || !IsCurrentPublication(publicationId))
        {
            return;
        }

        string? outputPath = result.OutputPath;
        if (string.IsNullOrWhiteSpace(outputPath)
            || result.ImageBytes is not { Length: > 0 } imageBytes)
        {
            Execution = ExecutionState.Failed;
            StatusText =
                "No se pudo empaquetar la imagen de arranque: el build no conservó los bytes compilados.";
            _incidentRecorder.RecordInfo(
                "IDE-RUN",
                "El build exitoso no devolvió los bytes de la imagen .x64.",
                "MainPageViewModel.LaunchBuiltImage",
                publicationId);
            return;
        }

        string imagePath;
        try
        {
            imagePath = Path.ChangeExtension(outputPath, ".img");
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or NotSupportedException
            or PathTooLongException)
        {
            Execution = ExecutionState.Failed;
            StatusText =
                $"No se pudo derivar la ruta de la imagen de arranque: {exception.Message}";
            _incidentRecorder.RecordInfo(
                "IDE-RUN",
                $"No se pudo derivar la ruta .img de '{outputPath}': {exception.Message}",
                "MainPageViewModel.LaunchBuiltImage",
                publicationId);
            return;
        }

        if (!TryWriteBootImage(imageBytes, imagePath, out string imageError))
        {
            Execution = ExecutionState.Failed;
            StatusText = $"No se pudo generar la imagen de arranque: {imageError}";
            _incidentRecorder.RecordInfo(
                "IDE-RUN",
                $"No se pudo generar '{imagePath}': {imageError}",
                "MainPageViewModel.LaunchBuiltImage",
                publicationId);
            return;
        }

        _lastImagePath = imagePath;
        PublishPublicationArtifacts();

        QemuLaunchResult launch = _qemuRunner.Launch(imagePath);
        switch (launch.Outcome)
        {
            case QemuLaunchOutcome.Succeeded:
                Execution = ExecutionState.Launched;
                StatusText = $"QEMU iniciado: {imagePath}";
                break;

            case QemuLaunchOutcome.NotFound:
                Execution = ExecutionState.Failed;
                StatusText =
                    $"No se encontró qemu-system-x86_64.exe. La imagen quedó generada en: {imagePath}";
                _incidentRecorder.RecordInfo(
                    "IDE-RUN",
                    "No se encontró qemu-system-x86_64.exe en PATH ni en las rutas estándar.",
                    "MainPageViewModel.LaunchBuiltImage",
                    imagePath);
                break;

            default:
                Execution = ExecutionState.Failed;
                StatusText = $"No se pudo iniciar QEMU: {launch.ErrorMessage}";
                _incidentRecorder.RecordInfo(
                    "IDE-RUN",
                    $"No se pudo iniciar QEMU: {launch.ErrorMessage}",
                    "MainPageViewModel.LaunchBuiltImage",
                    imagePath);
                break;
        }
    }

    /// <summary>
    /// Empaqueta el kernel con el generador de <c>FluentASM.Core</c> y escribe
    /// la <c>.img</c> mediante un temporal en el mismo directorio.
    /// </summary>
    private static bool TryWriteBootImage(
        byte[] kernel,
        string imagePath,
        out string error)
    {
        error = string.Empty;

        BootImageResult boot = BareMetalBootImageBuilder.Build(kernel);
        if (!boot.Success)
        {
            error = boot.Error ?? "El empaquetado de la imagen de arranque falló.";
            return false;
        }

        string temporaryPath = imagePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temporaryPath, boot.Image);
            File.Move(temporaryPath, imagePath, overwrite: true);
            return true;
        }
        catch (Exception exception) when (
            exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException)
        {
            TryDeleteFile(temporaryPath);
            error = exception.Message;
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            // El temporal se deja para que el sistema lo limpie; el fallo real
            // ya se comunica al usuario.
        }
    }

    private void ApplyBuildResult(
        IdeBuildResult result,
        string publicationId,
        string capturedText,
        bool isWorkspace)
    {
        bool samePublication = IsCurrentPublication(publicationId);
        bool sameText = string.Equals(Editor.CurrentText, capturedText, StringComparison.Ordinal);

        // En un workspace la compilación abarca varios documentos: los
        // diagnósticos se filtran por URI en el editor, así que basta con que
        // siga abierta la misma publicación.
        if (samePublication && (isWorkspace || sameText))
        {
            Editor.ApplyBuildDiagnostics(result.Diagnostics, result.SourceSnapshots);
        }

        if (isWorkspace)
        {
            _workspaceService.Publication.Diagnostics = result.Diagnostics;
            _workspaceService.Publication.SourceSnapshots = result.SourceSnapshots;
        }

        int errors = result.Diagnostics.Count(diagnostic => diagnostic.Severity is CoreSeverity.Error);
        int warnings = result.Diagnostics.Count(diagnostic => diagnostic.Severity is CoreSeverity.Warning);

        switch (result.Outcome)
        {
            case BuildOutcome.Succeeded:
                Compilation = BuildState.Succeeded;
                StatusText = FormatSuccessStatus(result);
                _lastOutputPath = result.OutputPath;
                _lastOutputSize = TryGetFileSize(result.OutputPath);
                _lastImagePath = null;
                PublishPublicationArtifacts();
                break;

            case BuildOutcome.FailedDiagnostics:
                Compilation = BuildState.Failed;
                StatusText = samePublication && (isWorkspace || sameText)
                    ? $"Compilación fallida: {errors} error(es), {warnings} advertencia(s)."
                    : $"Compilación fallida: {errors} error(es), {warnings} advertencia(s). "
                      + "Los diagnósticos corresponden a la captura guardada.";
                break;

            case BuildOutcome.FailedInfrastructure:
                Compilation = BuildState.Failed;
                StatusText = $"No se pudo escribir la imagen: {result.ErrorMessage}";
                break;

            default:
                Compilation = BuildState.Failed;
                StatusText = "La compilación terminó en un estado desconocido.";
                break;
        }
    }

    /// <summary>
    /// Identifica la publicación vigente: el <c>.fproj</c> en modo simple o el
    /// <c>.fworkspace</c> en modo multi-proyecto.
    /// </summary>
    private string? GetCurrentPublicationId() => _workspaceService.IsWorkspaceOpen
        ? _workspaceService.Workspace?.WorkspaceFilePath
        : _projectService.ProjectFilePath;

    private bool IsCurrentPublication(string publicationId) =>
        IsProjectOpen
        && string.Equals(
            GetCurrentPublicationId(),
            publicationId,
            StringComparison.OrdinalIgnoreCase);

    private void ResetPublicationArtifacts()
    {
        _lastOutputPath = null;
        _lastOutputSize = null;
        _lastImagePath = null;
        PublishPublicationArtifacts();
    }

    private void PublishPublicationArtifacts() =>
        Messenger.Send(new PublicationArtifactsChangedMessage(
            _lastOutputPath,
            _lastOutputSize,
            _lastImagePath));

    private static long? TryGetFileSize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception exception) when (
            exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException)
        {
            return null;
        }
    }

    private static string FormatSuccessStatus(IdeBuildResult result)
    {
        if (string.IsNullOrWhiteSpace(result.OutputPath))
        {
            return "Compilación exitosa.";
        }

        long size = 0;
        try
        {
            size = new FileInfo(result.OutputPath).Length;
        }
        catch (Exception exception) when (
            exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException)
        {
            // El tamaño es informativo; la ruta ya se muestra.
        }

        return $"Compilación exitosa: {result.OutputPath} ({size} byte(s)).";
    }

    void IRecipient<PaletteCommandExecutedMessage>.Receive(PaletteCommandExecutedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => ExecutePaletteCommand(message.Item));
    }

    void IRecipient<DocumentDirtyChangedMessage>.Receive(DocumentDirtyChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(UpdateProjectPresentation);
    }

    void IRecipient<OpenIncidentsPaletteMessage>.Receive(OpenIncidentsPaletteMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => OpenIncidentsPalette(message.Section));
    }

    void IRecipient<ActivateWorkspaceProjectMessage>.Receive(
        ActivateWorkspaceProjectMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => ActivateWorkspaceProject(message.ProjectName));
    }

    void IRecipient<ActivateWorkspaceDocumentMessage>.Receive(
        ActivateWorkspaceDocumentMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => ActivateWorkspaceDocument(message.FullPath));
    }

    /// <summary>
    /// Resuelve los comandos globales que llegan desde el editor (atajos de
    /// teclado) o desde la propia paleta.
    /// </summary>
    private void OnShellCommandRequested(string command)
    {
        switch (command)
        {
            case ShellCommands.Open:
                OpenProjectRequested?.Invoke();
                break;

            case ShellCommands.Save:
                if (CommandPalette.TryGetUnavailableMessage(ShellCommands.Save, out string? unavailable))
                {
                    StatusText = unavailable!;
                    break;
                }

                SaveRequested?.Invoke();
                break;

            default:
                // El resto de comandos (por ejemplo /run, /build o /symbols)
                // se resuelven con el catálogo de la paleta de comandos.
                CommandPalette.ExecuteCommand(command);
                break;
        }
    }

    private void ExecutePaletteCommand(CommandPaletteItem item)
    {
        switch (item.Command)
        {
            case "/revalidate":
                Editor.RequestRevalidate();
                break;

            case ShellCommands.Open:
                OpenProjectRequested?.Invoke();
                break;

            case ShellCommands.Save:
                SaveRequested?.Invoke();
                break;

            case "/format":
                Editor.RequestFormat();
                break;

            case "/statusdock-view":
                StatusDock.ToggleViewMode();
                break;

            case "/outline":
            case ShellCommands.Symbols:
                Editor.RequestOutline();
                break;

            case ShellCommands.GenerateRoutineFromReference:
                Editor.GenerateRoutineFromReference();
                break;

            case ShellCommands.ToggleComment:
                Editor.RequestToggleComment();
                break;

            case "/events":
                if (!CommandPalette.ShowEventsLog(out bool unavailable))
                {
                    StatusText = unavailable
                        ? "No se pudo leer el registro de sucesos."
                        : "Registro de sucesos vacío.";
                }
                break;

            case ShellCommands.Build:
                _ = BuildProjectAsync();
                break;

            case ShellCommands.Run:
                _ = RunProjectAsync();
                break;

            default:
                // Las entradas de referencia y los sucesos no ejecutan nada:
                // su contenido informative se muestra en el estado.
                StatusText = item.IsCommand
                    ? $"Referencia: {item.Command}"
                    : item.Description;
                break;
        }
    }

    /// <summary>
    /// Publica la presentación del proyecto o workspace activo: título real,
    /// ToolTip con rutas y rol, y número de documentos con cambios pendientes.
    /// El título nunca es un nombre de archivo <c>.fasm</c>.
    /// </summary>
    private void UpdateProjectPresentation()
    {
        bool hasProject = IsProjectOpen || _workspaceService.HasProject;
        if (!hasProject)
        {
            Messenger.Send(new ProjectPresentationChangedMessage(
                HasProject: false,
                IsWorkspace: false,
                DisplayTitle: string.Empty,
                ToolTip: string.Empty,
                HasPendingChanges: false,
                DirtyDocumentCount: 0));
            return;
        }

        bool isWorkspace = _workspaceService.IsWorkspaceOpen;
        int dirtyCount = isWorkspace
            ? _workspaceService.Projects.Sum(
                project => project.Documents.Count(IsDocumentDirty))
            : (Editor.IsDirty ? 1 : 0);
        bool hasPendingChanges = dirtyCount > 0;

        string displayTitle;
        string toolTip;
        if (isWorkspace)
        {
            string workspaceName = _workspaceService.Workspace?.Name ?? string.Empty;
            string projectName = _workspaceService.ActiveProject?.Project.Name ?? string.Empty;
            displayTitle = $"{workspaceName} › {projectName}";

            string role = _workspaceService.ActiveProject?.Project.IsPart == true
                ? "part"
                : "application";
            toolTip = string.Join(
                Environment.NewLine,
                $"Workspace: {workspaceName} › {projectName}",
                $"Archivo del workspace: {_workspaceService.Workspace?.WorkspaceFilePath ?? "(sin ruta)"}",
                $"Rol: {role}",
                $"Proyecto: {_workspaceService.ProjectFilePath ?? "(sin ruta)"}",
                $"Fuente activa: {_workspaceService.SourceFilePath ?? "(sin ruta)"}",
                FormatDirtyToolTip(dirtyCount));
        }
        else
        {
            displayTitle = ProjectName;
            string role = _projectService.IsPart ? "part" : "application";
            toolTip = string.Join(
                Environment.NewLine,
                $"Proyecto: {ProjectName}",
                $"Rol: {role}",
                $"Archivo del proyecto: {_projectService.ProjectFilePath ?? "(sin ruta)"}",
                $"Fuente activa: {SourceFilePath}",
                FormatDirtyToolTip(dirtyCount));
        }

        Messenger.Send(new ProjectPresentationChangedMessage(
            HasProject: true,
            IsWorkspace: isWorkspace,
            DisplayTitle: displayTitle,
            ToolTip: toolTip,
            HasPendingChanges: hasPendingChanges,
            DirtyDocumentCount: dirtyCount));
    }

    private static string FormatDirtyToolTip(int dirtyCount) => dirtyCount switch
    {
        0 => "Sin cambios pendientes",
        1 => "1 documento con cambios sin guardar",
        _ => $"{dirtyCount} documentos con cambios sin guardar"
    };
}
