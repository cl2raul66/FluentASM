using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FluentASM.Lsp.Diagnostics;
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
    IRecipient<OpenIncidentsPaletteMessage>
{
    public const string WindowTitle = "FluentASM IDE";

    private readonly ProjectService _projectService;
    private readonly IBuildService _buildService;
    private readonly IncidentRecorder _incidentRecorder;
    private bool _buildInProgress;
    private int _buildSequence;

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

    public string StatusText
    {
        get => StatusDock.StatusText;
        set => StatusDock.StatusText = value;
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
            Messenger.Send(new BuildStateChangedMessage(value));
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

    /// <summary>Indica si hay cambios sin guardar en el archivo fuente abierto.</summary>
    public bool HasUnsavedChanges => Editor.IsDirty;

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
        IBuildService buildService,
        IncidentRecorder incidentRecorder,
        IMessenger messenger,
        EditorViewModel editor,
        StatusDockViewModel statusDock,
        CommandPaletteViewModel commandPalette,
        IncidentsPaletteViewModel incidentsPalette)
        : base(messenger)
    {
        ArgumentNullException.ThrowIfNull(projectService);
        ArgumentNullException.ThrowIfNull(buildService);
        ArgumentNullException.ThrowIfNull(incidentRecorder);
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(statusDock);
        ArgumentNullException.ThrowIfNull(commandPalette);
        ArgumentNullException.ThrowIfNull(incidentsPalette);

        _projectService = projectService;
        _buildService = buildService;
        _incidentRecorder = incidentRecorder;
        Editor = editor;
        StatusDock = statusDock;
        CommandPalette = commandPalette;
        IncidentsPalette = incidentsPalette;

        Editor.ShellCommandRequested += OnShellCommandRequested;

        IsActive = true;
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
    public void OpenIncidentsPalette()
    {
        CommandPalette.Close();
        IncidentsPalette.Open();
        IncidentsPaletteOpened?.Invoke();
    }

    /// <summary>
    /// Abre la paleta de incidencias filtrada por una de sus dos listas. La
    /// usan los contadores del dock de estado.
    /// </summary>
    public void OpenIncidentsPalette(IncidentSection section)
    {
        CommandPalette.Close();
        IncidentsPalette.Open(section);
        IncidentsPaletteOpened?.Invoke();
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
    /// Abre un proyecto o archivo fuente, lo carga en el componente de edición
    /// y sincroniza el título y el estado del shell.
    /// </summary>
    public void OpenProject(string sourcePath, string? projectFilePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        var fullSourcePath = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullSourcePath))
        {
            throw new FileNotFoundException($"No se encontró el archivo fuente '{fullSourcePath}'.");
        }

        // Si se proporciona un .fproj, abrir el proyecto completo; si no, se
        // intenta asociar con un .fproj de la misma carpeta o abrir suelto.
        ProjectOpenResult openResult = projectFilePath is not null
            ? _projectService.OpenFproj(projectFilePath)
            : _projectService.OpenSourceFile(fullSourcePath);

        if (!openResult.Success)
        {
            StatusText = projectFilePath is not null
                ? $"Error al abrir proyecto: {openResult.Error}"
                : $"Error al abrir archivo: {openResult.Error}";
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

        IsProjectOpen = _projectService.HasProject;
        ProjectName = _projectService.ProjectName ?? string.Empty;
        SourceFilePath = _projectService.SourceFilePath ?? string.Empty;

        // El editor es el dueño del documento: abre el archivo en el LSP y
        // publica el texto normalizado para que la vista lo muestre.
        Editor.OpenDocument(DocumentText.Normalize(sourceText), SourceFilePath);
        Editor.ClearBuildDiagnostics();
        Compilation = BuildState.NotCompiled;

        UpdateDocumentTitle();
        StatusText = IsProjectOpen
            ? $"Proyecto abierto: {ProjectName} ({SourceFilePath})"
            : $"Archivo abierto: {SourceFilePath}";
    }

    /// <summary>
    /// Guarda el documento vigente en el archivo fuente abierto. El formateo
    /// al guardar es el comportamiento predeterminado del editor.
    /// </summary>
    public bool SaveSource()
    {
        if (!string.IsNullOrWhiteSpace(Editor.CurrentText))
        {
            Editor.RequestFormatForSave();
        }

        string text = Editor.CurrentText;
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
    /// Compila el proyecto abierto: formatea el documento completo, guarda los
    /// cambios pendientes y ejecuta el motor compartido en segundo plano.
    /// </summary>
    [RelayCommand]
    public async Task BuildProjectAsync()
    {
        if (!IsProjectOpen || _projectService.ProjectFilePath is not { } projectFilePath)
        {
            StatusText = "Compilación no disponible: abre un proyecto FluentASM.";
            return;
        }

        if (string.IsNullOrWhiteSpace(Editor.CurrentText))
        {
            StatusText = "Compilación no disponible: escribe código antes de compilar.";
            return;
        }

        if (_buildInProgress)
        {
            StatusText = "Ya hay una compilación en proceso.";
            return;
        }

        _buildInProgress = true;
        int buildId = ++_buildSequence;
        string capturedProject = projectFilePath;

        try
        {
            Compilation = BuildState.Running;
            Editor.ClearBuildDiagnostics();

            if (!Editor.RequestFormatForBuild())
            {
                Compilation = BuildState.Failed;
                StatusText = "No se pudo formatear el documento; no se compiló.";
                return;
            }

            string capturedText = Editor.CurrentText;
            if (Editor.IsDirty)
            {
                if (!_projectService.SaveSource(capturedText))
                {
                    Compilation = BuildState.Failed;
                    StatusText = "No se pudo guardar el archivo; no se compiló.";
                    return;
                }

                Editor.MarkSaved(capturedText);
            }

            IdeBuildResult result = await _buildService.BuildAsync(capturedProject);
            if (buildId != _buildSequence)
            {
                return;
            }

            ApplyBuildResult(result, capturedProject, capturedText);
        }
        catch (OperationCanceledException)
        {
            Compilation = BuildState.Failed;
            StatusText = "Compilación cancelada.";
        }
        catch (Exception ex)
        {
            _incidentRecorder.RecordException(ex, "MainPageViewModel.BuildProjectAsync", capturedProject);
            Compilation = BuildState.Failed;
            StatusText = $"Error inesperado al compilar: {ex.Message}";
        }
        finally
        {
            _buildInProgress = false;
        }
    }

    private void ApplyBuildResult(
        IdeBuildResult result,
        string projectPath,
        string capturedText)
    {
        bool sameProject = IsProjectOpen
            && string.Equals(
                _projectService.ProjectFilePath,
                projectPath,
                StringComparison.OrdinalIgnoreCase);
        bool sameText = string.Equals(Editor.CurrentText, capturedText, StringComparison.Ordinal);

        if (sameProject && sameText)
        {
            Editor.ApplyBuildDiagnostics(result.Diagnostics, result.SourceSnapshots);
        }

        int errors = result.Diagnostics.Count(diagnostic => diagnostic.Severity is CoreSeverity.Error);
        int warnings = result.Diagnostics.Count(diagnostic => diagnostic.Severity is CoreSeverity.Warning);

        switch (result.Outcome)
        {
            case BuildOutcome.Succeeded:
                Compilation = BuildState.Succeeded;
                StatusText = FormatSuccessStatus(result);
                break;

            case BuildOutcome.FailedDiagnostics:
                Compilation = BuildState.Failed;
                StatusText = sameProject && sameText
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
        RunOnUiThread(UpdateDocumentTitle);
    }

    void IRecipient<OpenIncidentsPaletteMessage>.Receive(OpenIncidentsPaletteMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => OpenIncidentsPalette(message.Section));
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

            case "/outline":
            case ShellCommands.Symbols:
                Editor.RequestOutline();
                break;

            case "/events":
                if (!CommandPalette.ShowEventsLog())
                {
                    StatusText = "Registro de sucesos vacío.";
                }
                break;

            case ShellCommands.Build:
                _ = BuildProjectAsync();
                break;

            case ShellCommands.Run:
                StatusText = "La ejecución real estará disponible en Fase 2.";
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
    /// Publica el título visible del documento, incluyendo el indicador de
    /// cambios pendientes.
    /// </summary>
    private void UpdateDocumentTitle()
    {
        var suffix = Editor.IsDirty ? " *" : string.Empty;
        string title = WindowTitle;
        if (IsProjectOpen && !string.IsNullOrEmpty(ProjectName))
        {
            title = $"{ProjectName}.fasm{suffix}";
        }
        else if (!string.IsNullOrEmpty(SourceFilePath))
        {
            title = Path.GetFileName(SourceFilePath) + suffix;
        }

        Messenger.Send(new DocumentTitleChangedMessage(title));
    }
}
