using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FluentASM_IDE.Messages;
using FluentASM_IDE.Models;
using FluentASM_IDE.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentASM_IDE.ViewModels;

/// <summary>
/// Estado de presentación del dock de estado inferior. Recibe las variaciones
/// del proyecto y del documento por mensajería y expone los comandos de
/// navegación a diagnósticos.
/// <para>
/// El dock distingue tres estados de contenido —vacío, proyecto simple y
/// workspace— y dos vistas persistidas —Normal y Compacta—. La unidad de
/// trabajo es el proyecto, no el archivo: el título nunca muestra un
/// <c>.fasm</c> ficticio.
/// </para>
/// </summary>
public partial class StatusDockViewModel : UiThreadRecipient,
    IRecipient<CursorPositionChangedMessage>,
    IRecipient<DiagnosticsSummaryChangedMessage>,
    IRecipient<ProjectPresentationChangedMessage>,
    IRecipient<DocumentDirtyChangedMessage>,
    IRecipient<BuildStateChangedMessage>,
    IRecipient<ExecutionStateChangedMessage>,
    IRecipient<PublicationArtifactsChangedMessage>,
    IRecipient<StatusTextChangedMessage>,
    IRecipient<ThemeChangedMessage>,
    IRecipient<WorkspaceProjectsChangedMessage>
{
    private static readonly SolidColorBrush ErrorCountBrushDark = new(Color.FromArgb(255, 255, 180, 171));
    private static readonly SolidColorBrush ErrorCountBrushLight = new(Color.FromArgb(255, 186, 26, 26));
    private static readonly SolidColorBrush WarningCountBrushDark = new(Color.FromArgb(255, 255, 212, 190));
    private static readonly SolidColorBrush WarningCountBrushLight = new(Color.FromArgb(255, 168, 83, 0));
    private static readonly SolidColorBrush SuccessBrushDark = new(Color.FromArgb(255, 108, 203, 95));
    private static readonly SolidColorBrush SuccessBrushLight = new(Color.FromArgb(255, 14, 112, 14));
    private static readonly SolidColorBrush MutedBrushDark = new(Color.FromArgb(255, 189, 196, 199));
    private static readonly SolidColorBrush MutedBrushLight = new(Color.FromArgb(255, 74, 79, 87));
    private static readonly SolidColorBrush AccentBrush = new(Color.FromArgb(255, 0, 103, 192));

    private readonly ISettingsService _settingsService;

    private bool _isDarkTheme = true;
    private string? _buildOutputPath;
    private long? _buildOutputSize;
    private string? _imagePath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusTextVisibility))]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>
    /// Título visible del proyecto o workspace: <c>fSample</c> o
    /// <c>myCalculator › core</c>. Nunca incluye extensión ni indicador de
    /// cambios; la suciedad se comunica con el icono y el ToolTip.
    /// </summary>
    [ObservableProperty]
    public partial string ProjectDisplayTitle { get; set; } = string.Empty;

    /// <summary>ToolTip completo del proyecto o workspace activo.</summary>
    [ObservableProperty]
    public partial string ProjectToolTip { get; set; } = string.Empty;

    /// <summary>Indica si hay un proyecto o workspace abierto.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SimpleProjectIdentityVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkspaceProjectSelectorVisibility))]
    [NotifyPropertyChangedFor(nameof(EmptyStateVisibility))]
    [NotifyPropertyChangedFor(nameof(ProjectContentVisibility))]
    [NotifyPropertyChangedFor(nameof(DiagnosticErrorVisibility))]
    [NotifyPropertyChangedFor(nameof(DiagnosticWarningVisibility))]
    [NotifyPropertyChangedFor(nameof(EditionToolTip))]
    [NotifyPropertyChangedFor(nameof(CompilationToolTip))]
    [NotifyPropertyChangedFor(nameof(ExecutionToolTip))]
    public partial bool HasProject { get; set; }

    /// <summary>Indica si algún documento de la publicación tiene cambios pendientes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProjectSelectorIcon))]
    public partial bool HasPendingChanges { get; set; }

    /// <summary>Número real de documentos con cambios pendientes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditionToolTip))]
    public partial int DirtyDocumentCount { get; set; }

    /// <summary>Vista Normal o Compacta del dock.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLabels))]
    [NotifyPropertyChangedFor(nameof(LabelsVisibility))]
    [NotifyPropertyChangedFor(nameof(EditionTextVisibility))]
    [NotifyPropertyChangedFor(nameof(CompilationTextVisibility))]
    [NotifyPropertyChangedFor(nameof(ExecuteTextVisibility))]
    [NotifyPropertyChangedFor(nameof(FormatTextVisibility))]
    [NotifyPropertyChangedFor(nameof(EditionMinWidth))]
    [NotifyPropertyChangedFor(nameof(CompilationMinWidth))]
    [NotifyPropertyChangedFor(nameof(ExecuteMinWidth))]
    public partial StatusDockViewMode ViewMode { get; set; } = StatusDockViewMode.Normal;

    [ObservableProperty]
    public partial string Encoding { get; set; } = "UTF-8";

    [ObservableProperty]
    public partial string LineEnding { get; set; } = "LF";

    [ObservableProperty]
    public partial string BinaryFile { get; set; } = "x64";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DiagnosticErrorSummary))]
    [NotifyPropertyChangedFor(nameof(HasErrors))]
    [NotifyPropertyChangedFor(nameof(DiagnosticErrorVisibility))]
    public partial int DiagnosticErrorCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DiagnosticWarningSummary))]
    [NotifyPropertyChangedFor(nameof(HasWarnings))]
    [NotifyPropertyChangedFor(nameof(DiagnosticWarningVisibility))]
    public partial int DiagnosticWarningCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CursorPositionFormatted))]
    public partial int CurrentLine { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CursorPositionFormatted))]
    public partial int CurrentCol { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditionIcon))]
    [NotifyPropertyChangedFor(nameof(EditionText))]
    [NotifyPropertyChangedFor(nameof(EditionBrush))]
    [NotifyPropertyChangedFor(nameof(EditionToolTip))]
    public partial EditionState Edition { get; set; } = EditionState.Clean;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompilationIcon))]
    [NotifyPropertyChangedFor(nameof(CompilationText))]
    [NotifyPropertyChangedFor(nameof(CompilationBrush))]
    [NotifyPropertyChangedFor(nameof(CompilationToolTip))]
    public partial BuildState Compilation { get; set; } = BuildState.NotCompiled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExecuteIcon))]
    [NotifyPropertyChangedFor(nameof(ExecuteText))]
    [NotifyPropertyChangedFor(nameof(ExecuteBrush))]
    [NotifyPropertyChangedFor(nameof(ExecutionToolTip))]
    public partial ExecutionState Execution { get; set; } = ExecutionState.NotRun;

    /// <summary>Indica si el selector del dock representa un workspace.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SimpleProjectIdentityVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkspaceProjectSelectorVisibility))]
    public partial bool IsWorkspace { get; set; }

    /// <summary>Proyectos del workspace en orden de publicación.</summary>
    public ObservableCollection<WorkspaceProjectItem> WorkspaceProjects { get; } = [];

    /// <summary>Fuentes del proyecto activo del workspace.</summary>
    public ObservableCollection<WorkspaceSourceItem> WorkspaceSources { get; } = [];

    /// <summary>Icono del selector de proyecto del dock.</summary>
    public FluentIconKind ProjectSelectorIcon => HasPendingChanges
        ? FluentIconKind.Asterisk
        : FluentIconKind.FolderDocument;

    /// <summary>Icono del estado vacío: abrir un proyecto.</summary>
    public FluentIconKind OpenProjectIcon => FluentIconKind.FolderOpen;

    /// <summary>Proyecto simple: identidad estática, sin selector de proyectos.</summary>
    public Visibility SimpleProjectIdentityVisibility =>
        HasProject && !IsWorkspace ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Workspace: el selector permite recorrer proyectos y fuentes.</summary>
    public Visibility WorkspaceProjectSelectorVisibility =>
        HasProject && IsWorkspace ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>El estado vacío solo ofrece abrir un proyecto.</summary>
    public Visibility EmptyStateVisibility =>
        HasProject ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Las zonas de estado y sesión solo existen con un proyecto.</summary>
    public Visibility ProjectContentVisibility =>
        HasProject ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Visibilidad del estado: sin mensaje, el centro del dock queda libre en
    /// lugar de mostrar un texto vacío o un «Listo» fuera de contexto.
    /// </summary>
    public Visibility StatusTextVisibility =>
        string.IsNullOrWhiteSpace(StatusText) ? Visibility.Collapsed : Visibility.Visible;

    public string CursorPositionFormatted => $"Ln {CurrentLine}, Col {CurrentCol}";

    public string DiagnosticErrorSummary => DiagnosticErrorCount == 1
        ? "1 error"
        : $"{DiagnosticErrorCount} errores";

    public string DiagnosticWarningSummary => DiagnosticWarningCount == 1
        ? "1 advertencia"
        : $"{DiagnosticWarningCount} advertencias";

    /// <summary>Indica que hay errores que consultar.</summary>
    public bool HasErrors => DiagnosticErrorCount > 0;

    /// <summary>Indica que hay advertencias que consultar.</summary>
    public bool HasWarnings => DiagnosticWarningCount > 0;

    /// <summary>Vista Normal: las etiquetas textuales están visibles.</summary>
    public bool ShowLabels => ViewMode == StatusDockViewMode.Normal;

    /// <summary>
    /// Visibilidad del contador de errores: una lista vacía o un dock sin
    /// proyecto no ocupan sitio.
    /// </summary>
    public Visibility DiagnosticErrorVisibility =>
        HasProject && HasErrors ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Visibilidad del contador de advertencias: una lista vacía o un dock sin
    /// proyecto no ocupan sitio.
    /// </summary>
    public Visibility DiagnosticWarningVisibility =>
        HasProject && HasWarnings ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Visibilidad de cualquier etiqueta textual del dock.</summary>
    public Visibility LabelsVisibility => TextVisibility;

    public Visibility EditionTextVisibility => TextVisibility;
    public Visibility CompilationTextVisibility => TextVisibility;
    public Visibility ExecuteTextVisibility => TextVisibility;
    public Visibility FormatTextVisibility => TextVisibility;

    private Visibility TextVisibility => ShowLabels ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Ancho mínimo estable de Edition en vista Normal.</summary>
    public double EditionMinWidth => ShowLabels ? 92d : 0d;

    /// <summary>Ancho mínimo estable de Compilation en vista Normal.</summary>
    public double CompilationMinWidth => ShowLabels ? 112d : 0d;

    /// <summary>Ancho mínimo estable de Execute en vista Normal.</summary>
    public double ExecuteMinWidth => ShowLabels ? 112d : 0d;

    /// <summary>Icono del estado de edición.</summary>
    public FluentIconKind EditionIcon => Edition == EditionState.Dirty
        ? FluentIconKind.DocumentEdit
        : FluentIconKind.Document;

    /// <summary>Texto visible del estado de edición.</summary>
    public string EditionText => Edition == EditionState.Dirty ? "Modificado" : "Sin cambios";

    /// <summary>Color del icono del estado de edición.</summary>
    public SolidColorBrush EditionBrush => Edition == EditionState.Dirty
        ? AccentBrush
        : MutedBrush;

    /// <summary>Icono del estado de compilación.</summary>
    public FluentIconKind CompilationIcon => Compilation switch
    {
        BuildState.Running => FluentIconKind.Sync,
        BuildState.Succeeded => FluentIconKind.CheckmarkCircle,
        BuildState.Failed => FluentIconKind.Error,
        _ => FluentIconKind.Code
    };

    /// <summary>Texto visible del estado de compilación.</summary>
    public string CompilationText => Compilation switch
    {
        BuildState.Running => "En proceso",
        BuildState.Succeeded => "Exitosa",
        BuildState.Failed => "Fallida",
        _ => "Sin compilar"
    };

    /// <summary>Color del icono del estado de compilación.</summary>
    public SolidColorBrush CompilationBrush => Compilation switch
    {
        BuildState.Running => AccentBrush,
        BuildState.Succeeded => SuccessBrush,
        BuildState.Failed => DiagnosticErrorBrush,
        _ => MutedBrush
    };

    /// <summary>Icono del estado del intento de ejecución.</summary>
    public FluentIconKind ExecuteIcon => Execution switch
    {
        ExecutionState.Running => FluentIconKind.Sync,
        ExecutionState.Launched => FluentIconKind.CheckmarkCircle,
        ExecutionState.Failed => FluentIconKind.Error,
        _ => FluentIconKind.Play
    };

    /// <summary>Texto visible del estado del intento de ejecución.</summary>
    public string ExecuteText => Execution switch
    {
        ExecutionState.Running => "En proceso",
        ExecutionState.Launched => "Iniciada",
        ExecutionState.Failed => "Fallida",
        _ => "Sin ejecutar"
    };

    /// <summary>Color del icono del estado del intento de ejecución.</summary>
    public SolidColorBrush ExecuteBrush => Execution switch
    {
        ExecutionState.Running => AccentBrush,
        ExecutionState.Launched => SuccessBrush,
        ExecutionState.Failed => DiagnosticErrorBrush,
        _ => MutedBrush
    };

    /// <summary>Icono del contador de errores.</summary>
    public FluentIconKind DiagnosticErrorIcon => FluentIconKind.Error;

    /// <summary>Icono del contador de advertencias.</summary>
    public FluentIconKind DiagnosticWarningIcon => FluentIconKind.Warning;

    /// <summary>Icono de la acción de formatear.</summary>
    public FluentIconKind FormatIcon => FluentIconKind.TextFormat;

    /// <summary>ToolTip del estado de edición con el número real de documentos sucios.</summary>
    public string EditionToolTip
    {
        get
        {
            if (!HasProject)
            {
                return string.Empty;
            }

            string state = Edition == EditionState.Dirty ? "Modificado" : "Sin cambios";
            if (DirtyDocumentCount > 0)
            {
                string documents = DirtyDocumentCount == 1
                    ? "1 documento sin guardar"
                    : $"{DirtyDocumentCount} documentos sin guardar";
                return $"Edición: {state} · {documents}";
            }

            return $"Edición: {state}";
        }
    }

    /// <summary>ToolTip de la compilación con la ruta y el tamaño reales del último artefacto.</summary>
    public string CompilationToolTip
    {
        get
        {
            string state = Compilation switch
            {
                BuildState.Running => "En proceso",
                BuildState.Succeeded => "Exitosa",
                BuildState.Failed => "Fallida",
                _ => "Sin compilar"
            };

            string artifact = string.Empty;
            if (!string.IsNullOrWhiteSpace(_buildOutputPath))
            {
                artifact = $" · {_buildOutputPath}";
                if (_buildOutputSize is { } size)
                {
                    artifact += $" ({FormatSize(size)})";
                }
            }

            return $"Compilación: {state}{artifact} · Ctrl+B";
        }
    }

    /// <summary>ToolTip de la ejecución con la ruta real de la última imagen.</summary>
    public string ExecutionToolTip
    {
        get
        {
            string state = Execution switch
            {
                ExecutionState.Running => "En proceso",
                ExecutionState.Launched => "Iniciada",
                ExecutionState.Failed => "Fallida",
                _ => "Sin ejecutar"
            };

            string image = string.IsNullOrWhiteSpace(_imagePath)
                ? string.Empty
                : $" · {_imagePath}";
            return $"Ejecución: {state}{image} · F5";
        }
    }

    /// <summary>ToolTip de la acción de formatear.</summary>
    public string FormatToolTip =>
        "Formatear documento o selección · Ctrl+K, Ctrl+D / Shift+Alt+F";

    /// <summary>ToolTip del badge de arquitectura.</summary>
    public string ArchitectureToolTip => "Arquitectura de destino: x64";

    /// <summary>ToolTip de la posición del cursor.</summary>
    public string CursorToolTip => "Posición del cursor en el documento activo";

    /// <summary>ToolTip de la codificación.</summary>
    public string EncodingToolTip => "Codificación del documento activo";

    /// <summary>ToolTip del fin de línea.</summary>
    public string LineEndingToolTip => "Fin de línea del documento activo";

    public SolidColorBrush DiagnosticErrorBrush => _isDarkTheme ? ErrorCountBrushDark : ErrorCountBrushLight;

    public SolidColorBrush DiagnosticWarningBrush => _isDarkTheme ? WarningCountBrushDark : WarningCountBrushLight;

    private SolidColorBrush SuccessBrush => _isDarkTheme ? SuccessBrushDark : SuccessBrushLight;

    private SolidColorBrush MutedBrush => _isDarkTheme ? MutedBrushDark : MutedBrushLight;

    public StatusDockViewModel(IMessenger messenger, ISettingsService settingsService)
        : base(messenger)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        _settingsService = settingsService;

        // La vista guardada se aplica antes de componer la vista enlazada.
        ViewMode = settingsService.StatusDockViewMode;
        IsActive = true;
    }

    /// <summary>Alterna entre la vista Normal y la vista Compacta.</summary>
    public void ToggleViewMode() => ViewMode = ViewMode == StatusDockViewMode.Normal
        ? StatusDockViewMode.Compact
        : StatusDockViewMode.Normal;

    /// <summary>Publica la vista vigente para que la paleta actualice su comando.</summary>
    public void PublishViewMode() =>
        Messenger.Send(new StatusDockViewModeChangedMessage(ViewMode));

    partial void OnViewModeChanged(StatusDockViewMode value)
    {
        _settingsService.SaveStatusDockViewMode(value);
        Messenger.Send(new StatusDockViewModeChangedMessage(value));
    }

    /// <summary>
    /// Abre la paleta de incidencias filtrada por errores.
    /// </summary>
    [RelayCommand]
    private void ShowErrors()
        => Messenger.Send(new OpenIncidentsPaletteMessage(IncidentSection.Errors));

    /// <summary>
    /// Abre la paleta de incidencias filtrada por advertencias.
    /// </summary>
    [RelayCommand]
    private void ShowWarnings()
        => Messenger.Send(new OpenIncidentsPaletteMessage(IncidentSection.Warnings));

    void IRecipient<CursorPositionChangedMessage>.Receive(CursorPositionChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            CurrentLine = Math.Max(1, message.Line);
            CurrentCol = Math.Max(1, message.Column);
        });
    }

    void IRecipient<DiagnosticsSummaryChangedMessage>.Receive(DiagnosticsSummaryChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            DiagnosticErrorCount = Math.Max(0, message.ErrorCount);
            DiagnosticWarningCount = Math.Max(0, message.WarningCount);

            // Si aparecen incidencias, el aviso de documento limpio deja de ser
            // cierto y no debe convivir con los contadores.
            if ((DiagnosticErrorCount > 0 || DiagnosticWarningCount > 0) &&
                string.Equals(
                    StatusText,
                    IdeStatusMessages.NoActiveIncidents,
                    StringComparison.Ordinal))
            {
                StatusText = string.Empty;
            }
        });
    }

    void IRecipient<ProjectPresentationChangedMessage>.Receive(ProjectPresentationChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            HasProject = message.HasProject;
            IsWorkspace = message.IsWorkspace;
            ProjectDisplayTitle = message.DisplayTitle;
            ProjectToolTip = message.ToolTip;
            HasPendingChanges = message.HasPendingChanges;
            DirtyDocumentCount = message.DirtyDocumentCount;
            Edition = message.HasPendingChanges ? EditionState.Dirty : EditionState.Clean;
        });
    }

    void IRecipient<DocumentDirtyChangedMessage>.Receive(DocumentDirtyChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            // El estado limpio lo decide la presentación del proyecto: en un
            // workspace puede quedar sucio un documento inactivo aunque el
            // editor activo acabe de guardarse.
            if (message.IsDirty)
            {
                Edition = EditionState.Dirty;
            }
        });
    }

    void IRecipient<BuildStateChangedMessage>.Receive(BuildStateChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => Compilation = message.State);
    }

    void IRecipient<ExecutionStateChangedMessage>.Receive(ExecutionStateChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => Execution = message.State);
    }

    void IRecipient<PublicationArtifactsChangedMessage>.Receive(PublicationArtifactsChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            _buildOutputPath = message.OutputPath;
            _buildOutputSize = message.OutputSize;
            _imagePath = message.ImagePath;
            OnPropertyChanged(nameof(CompilationToolTip));
            OnPropertyChanged(nameof(ExecutionToolTip));
        });
    }

    void IRecipient<StatusTextChangedMessage>.Receive(StatusTextChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => StatusText = message.Text);
    }

    void IRecipient<ThemeChangedMessage>.Receive(ThemeChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            _isDarkTheme = message.IsDark;
            OnPropertyChanged(nameof(DiagnosticErrorBrush));
            OnPropertyChanged(nameof(DiagnosticWarningBrush));
            OnPropertyChanged(nameof(EditionBrush));
            OnPropertyChanged(nameof(CompilationBrush));
            OnPropertyChanged(nameof(ExecuteBrush));
        });
    }

    void IRecipient<WorkspaceProjectsChangedMessage>.Receive(WorkspaceProjectsChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            IsWorkspace = message.IsWorkspace;
            WorkspaceProjects.Clear();
            foreach (WorkspaceProjectItem project in message.Projects)
            {
                WorkspaceProjects.Add(project);
            }

            WorkspaceSources.Clear();
            foreach (WorkspaceSourceItem source in message.Sources)
            {
                WorkspaceSources.Add(source);
            }
        });
    }

    /// <summary>Solicita activar un proyecto del workspace desde el dock.</summary>
    /// <param name="projectName">Nombre declarado del proyecto.</param>
    public void RequestProjectActivation(string projectName) =>
        Messenger.Send(new ActivateWorkspaceProjectMessage(projectName));

    /// <summary>Solicita activar una fuente del workspace desde el dock.</summary>
    /// <param name="fullPath">Ruta absoluta de la fuente.</param>
    public void RequestDocumentActivation(string fullPath) =>
        Messenger.Send(new ActivateWorkspaceDocumentMessage(fullPath));

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KB",
        _ => $"{bytes / (1024d * 1024d):0.#} MB"
    };
}
