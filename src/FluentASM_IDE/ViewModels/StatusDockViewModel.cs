using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FluentASM_IDE.Messages;
using FluentASM_IDE.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentASM_IDE.ViewModels;

/// <summary>
/// Estado de presentación del dock de estado inferior. Recibe las variaciones
/// del documento por mensajería y expone los comandos de navegación a
/// diagnósticos.
/// </summary>
public partial class StatusDockViewModel : UiThreadRecipient,
    IRecipient<CursorPositionChangedMessage>,
    IRecipient<DiagnosticsSummaryChangedMessage>,
    IRecipient<DocumentTitleChangedMessage>,
    IRecipient<DocumentDirtyChangedMessage>,
    IRecipient<BuildStateChangedMessage>,
    IRecipient<ExecutionStateChangedMessage>,
    IRecipient<StatusTextChangedMessage>,
    IRecipient<ThemeChangedMessage>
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

    private bool _isDarkTheme = true;

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Listo";

    [ObservableProperty]
    public partial string DocumentTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Encoding { get; set; } = "UTF-8";

    [ObservableProperty]
    public partial string LineEnding { get; set; } = "LF";

    [ObservableProperty]
    public partial string Architecture { get; set; } = "x64 Fluent";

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
    public partial int CurrentLine { get; set; } = 13;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CursorPositionFormatted))]
    public partial int CurrentCol { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditionIcon))]
    [NotifyPropertyChangedFor(nameof(EditionText))]
    [NotifyPropertyChangedFor(nameof(EditionBrush))]
    public partial EditionState Edition { get; set; } = EditionState.Clean;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompilationIcon))]
    [NotifyPropertyChangedFor(nameof(CompilationText))]
    [NotifyPropertyChangedFor(nameof(CompilationBrush))]
    public partial BuildState Compilation { get; set; } = BuildState.NotCompiled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExecuteIcon))]
    [NotifyPropertyChangedFor(nameof(ExecuteText))]
    [NotifyPropertyChangedFor(nameof(ExecuteBrush))]
    public partial ExecutionState Execution { get; set; } = ExecutionState.NotRun;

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

    /// <summary>
    /// Visibilidad del contador de errores: una lista vacía no ocupa sitio en
    /// el dock.
    /// </summary>
    public Visibility DiagnosticErrorVisibility => HasErrors ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Visibilidad del contador de advertencias: una lista vacía no ocupa
    /// sitio en el dock.
    /// </summary>
    public Visibility DiagnosticWarningVisibility => HasWarnings ? Visibility.Visible : Visibility.Collapsed;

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

    public SolidColorBrush DiagnosticErrorBrush => _isDarkTheme ? ErrorCountBrushDark : ErrorCountBrushLight;

    public SolidColorBrush DiagnosticWarningBrush => _isDarkTheme ? WarningCountBrushDark : WarningCountBrushLight;

    private SolidColorBrush SuccessBrush => _isDarkTheme ? SuccessBrushDark : SuccessBrushLight;

    private SolidColorBrush MutedBrush => _isDarkTheme ? MutedBrushDark : MutedBrushLight;

    public StatusDockViewModel(IMessenger messenger)
        : base(messenger)
    {
        IsActive = true;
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
        });
    }

    void IRecipient<DocumentTitleChangedMessage>.Receive(DocumentTitleChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => DocumentTitle = message.Title);
    }

    void IRecipient<DocumentDirtyChangedMessage>.Receive(DocumentDirtyChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => Edition = message.IsDirty ? EditionState.Dirty : EditionState.Clean);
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
}
