using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using FluentASM_IDE.Messages;
using FluentASM_IDE.Models;
using FluentASM_IDE.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.ViewModels;

/// <summary>
/// Estado de la paleta de incidencias: errores y advertencias del documento
/// activo. No comparte propiedades con la paleta de comandos: son dos
/// superficies distintas con comportamientos distintos.
/// </summary>
public partial class IncidentsPaletteViewModel : UiThreadRecipient,
    IRecipient<ThemeChangedMessage>
{
    private readonly EditorViewModel _editor;
    private readonly Dictionary<IncidentsPaletteItem, DiagnosticItem> _diagnostics = [];
    private readonly Dictionary<IncidentsPaletteItem, QuickFixAction> _quickFixes = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsErrorsSelected))]
    [NotifyPropertyChangedFor(nameof(IsWarningsSelected))]
    [NotifyPropertyChangedFor(nameof(ErrorsTabForeground))]
    [NotifyPropertyChangedFor(nameof(WarningsTabForeground))]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    public partial IncidentSection ActiveSection { get; set; } = IncidentSection.Errors;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorCountText))]
    [NotifyPropertyChangedFor(nameof(ErrorsTabVisibility))]
    public partial int ErrorCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WarningCountText))]
    [NotifyPropertyChangedFor(nameof(WarningsTabVisibility))]
    public partial int WarningCount { get; set; }

    /// <summary>Incidencias visibles de la sección activa.</summary>
    public ObservableCollection<IncidentsPaletteItem> Items { get; } = [];

    /// <summary>Indica si la pestaña de errores está activa.</summary>
    public bool IsErrorsSelected => ActiveSection == IncidentSection.Errors;

    /// <summary>Indica si la pestaña de advertencias está activa.</summary>
    public bool IsWarningsSelected => ActiveSection == IncidentSection.Warnings;

    /// <summary>Color de la etiqueta «Errores»: acento si está activa.</summary>
    public SolidColorBrush ErrorsTabForeground => PaletteItemTheme.TabForeground(IsErrorsSelected);

    /// <summary>Color de la etiqueta «Advertencias»: acento si está activa.</summary>
    public SolidColorBrush WarningsTabForeground => PaletteItemTheme.TabForeground(IsWarningsSelected);

    /// <summary>Número de errores mostrado en la pestaña.</summary>
    public string ErrorCountText => ErrorCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>Número de advertencias mostrado en la pestaña.</summary>
    public string WarningCountText => WarningCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Visibilidad de la pestaña «Errores». Una lista sin contenido no se
    /// muestra: no hay nada que consultar en ella.
    /// </summary>
    public Visibility ErrorsTabVisibility => ErrorCount > 0
        ? Visibility.Visible
        : Visibility.Collapsed;

    /// <summary>
    /// Visibilidad de la pestaña «Advertencias». Una lista sin contenido no se
    /// muestra: no hay nada que consultar en ella.
    /// </summary>
    public Visibility WarningsTabVisibility => WarningCount > 0
        ? Visibility.Visible
        : Visibility.Collapsed;

    /// <summary>Mensaje mostrado cuando la sección activa no tiene incidencias.</summary>
    public string EmptyMessage => ErrorCount == 0 && WarningCount == 0
        ? "No hay incidencias en el documento activo."
        : ActiveSection == IncidentSection.Errors
            ? "No hay errores en el documento activo."
            : "No hay advertencias en el documento activo.";

    /// <summary>Visibilidad del mensaje de lista vacía.</summary>
    public Visibility EmptyMessageVisibility => Items.Count == 0
        ? Visibility.Visible
        : Visibility.Collapsed;

    public IncidentsPaletteViewModel(EditorViewModel editor, IMessenger messenger)
        : base(messenger)
    {
        ArgumentNullException.ThrowIfNull(editor);

        _editor = editor;
        _editor.DiagnosticsChanged += OnEditorDiagnosticsChanged;

        IsActive = true;
    }

    /// <summary>
    /// Abre la paleta de incidencias. Empieza en Errores si existen; en caso
    /// contrario, en Advertencias (Ctrl+.).
    /// </summary>
    public void Open()
    {
        UpdateCounts();
        RefreshSections();
        IsOpen = true;
        Messenger.Send(new PaletteOpenedMessage());
    }

    /// <summary>Cierra la paleta sin ejecutar nada.</summary>
    public void Close() => IsOpen = false;

    /// <summary>
    /// Activa una de las dos listas de incidencias. Siempre notifica el estado
    /// para que las pestañas reflejen la sección activa.
    /// <para>
    /// No se cambia a una sección sin contenido: una lista vacía no se
    /// muestra y no tiene sentido consultarla.
    /// </para>
    /// </summary>
    public void SetSection(IncidentSection section)
    {
        if (ActiveSection == section)
        {
            NotifyTabs();
            RebuildItems();
            return;
        }

        if (!HasContent(section))
        {
            return;
        }

        ActiveSection = section;
        RebuildItems();
    }

    /// <summary>
    /// Alterna entre errores y advertencias (Ctrl+Tab). Si la lista destino
    /// está vacía, se mantiene la actual.
    /// </summary>
    public void ToggleSection()
    {
        IncidentSection target = ActiveSection == IncidentSection.Errors
            ? IncidentSection.Warnings
            : IncidentSection.Errors;

        if (!HasContent(target))
        {
            return;
        }

        SetSection(target);
    }

    /// <summary>
    /// Resuelve la incidencia elegida: navega a ella si pertenece al documento
    /// activo; si está en otro archivo, muestra su información en el estado.
    /// </summary>
    public void Execute(IncidentsPaletteItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (!_diagnostics.TryGetValue(item, out DiagnosticItem? diagnostic))
        {
            return;
        }

        if (diagnostic.CanNavigate && diagnostic.HasLocation)
        {
            _editor.GoToDiagnostic(diagnostic);
        }
        else
        {
            string file = string.IsNullOrWhiteSpace(diagnostic.SourceFilePath)
                ? "otro archivo"
                : Path.GetFileName(diagnostic.SourceFilePath);
            _editor.SetStatusText($"{diagnostic.Code} en {file}: {diagnostic.Message}");
        }

        IsOpen = false;
    }

    /// <summary>
    /// Aplica la corrección rápida asociada a una incidencia. Si la incidencia
    /// no tiene corrección, solo informa en el estado.
    /// </summary>
    public void ApplyQuickFix(IncidentsPaletteItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!_quickFixes.TryGetValue(item, out QuickFixAction? quickFix))
        {
            _editor.SetStatusText("Esta incidencia no tiene corrección rápida disponible.");
            return;
        }

        _editor.ApplyQuickFix(quickFix);
        IsOpen = false;
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (!value)
        {
            Messenger.Send(new PaletteClosedMessage());
        }
    }

    void IRecipient<ThemeChangedMessage>.Receive(ThemeChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            PaletteItemTheme.IsDark = message.IsDark;
            OnPropertyChanged(nameof(ErrorsTabForeground));
            OnPropertyChanged(nameof(WarningsTabForeground));
            foreach (IncidentsPaletteItem item in Items)
            {
                item.RefreshTheme();
            }
        });
    }

    private void UpdateCounts()
    {
        ErrorCount = _editor.Diagnostics.Count(diagnostic => diagnostic.IsError);
        WarningCount = _editor.Diagnostics.Count(diagnostic => diagnostic.IsWarning);
    }

    /// <summary>Indica si una sección tiene alguna incidencia que mostrar.</summary>
    private bool HasContent(IncidentSection section) => section == IncidentSection.Errors
        ? ErrorCount > 0
        : WarningCount > 0;

    /// <summary>
    /// Recalcula la lista visible tras un cambio de los diagnósticos. Si la
    /// sección activa se ha quedado vacía (por ejemplo, porque el usuario
    /// corrigió el último error), salta a la otra sección si tiene contenido.
    /// </summary>
    private void RefreshSections()
    {
        if (HasContent(ActiveSection))
        {
            RebuildItems();
            return;
        }

        if (HasContent(IncidentSection.Errors))
        {
            SetSection(IncidentSection.Errors);
            return;
        }

        if (HasContent(IncidentSection.Warnings))
        {
            SetSection(IncidentSection.Warnings);
            return;
        }

        // Sin incidencias de ningún tipo: la lista queda vacía.
        RebuildItems();
    }

    /// <summary>Notifica el estado de las pestañas al enlace de la interfaz.</summary>
    private void NotifyTabs()
    {
        OnPropertyChanged(nameof(IsErrorsSelected));
        OnPropertyChanged(nameof(IsWarningsSelected));
        OnPropertyChanged(nameof(ErrorsTabForeground));
        OnPropertyChanged(nameof(WarningsTabForeground));
    }

    /// <summary>
    /// Reconstruye la lista de la sección activa, ordenada por archivo, línea y
    /// columna.
    /// </summary>
    private void RebuildItems()
    {
        Items.Clear();
        _diagnostics.Clear();
        _quickFixes.Clear();

        IEnumerable<DiagnosticItem> diagnostics = _editor.Diagnostics
            .Where(diagnostic => ActiveSection == IncidentSection.Errors
                ? diagnostic.IsError
                : diagnostic.IsWarning)
            .OrderBy(
                diagnostic => diagnostic.SourceFilePath ?? string.Empty,
                StringComparer.OrdinalIgnoreCase)
            .ThenBy(diagnostic => diagnostic.HasLocation ? 0 : 1)
            .ThenBy(diagnostic => diagnostic.Line)
            .ThenBy(diagnostic => diagnostic.Column);

        foreach (DiagnosticItem diagnostic in diagnostics)
        {
            QuickFixAction? quickFix = FindQuickFix(diagnostic);
            var item = new IncidentsPaletteItem
            {
                Code = diagnostic.Code,
                Message = diagnostic.Message,
                Location = BuildLocation(diagnostic),
                IconGlyph = diagnostic.IsError ? "\uE783" : "\uE7BA",
                IconColorHex = diagnostic.IsError ? "#FFB4AB" : "#FFD4BE",
                IsError = diagnostic.IsError,
                CanNavigate = diagnostic.CanNavigate && diagnostic.HasLocation,
                HasQuickFix = quickFix is not null
            };

            _diagnostics[item] = diagnostic;
            if (quickFix is not null)
            {
                _quickFixes[item] = quickFix;
            }

            Items.Add(item);
        }

        ResetActiveItem();
        OnPropertyChanged(nameof(EmptyMessageVisibility));
    }

    private QuickFixAction? FindQuickFix(DiagnosticItem diagnostic)
    {
        QuickFixAction? sameLine = null;
        foreach (QuickFixAction quickFix in _editor.QuickFixActions)
        {
            if (!string.Equals(
                    quickFix.DiagnosticId,
                    diagnostic.Code,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (quickFix.StartLine == diagnostic.Line &&
                quickFix.StartColumn == diagnostic.Column)
            {
                return quickFix;
            }

            if (quickFix.StartLine == diagnostic.Line && sameLine is null)
            {
                sameLine = quickFix;
            }
        }

        return sameLine;
    }

    private string BuildLocation(DiagnosticItem diagnostic)
    {
        string position = diagnostic.HasLocation
            ? $"{diagnostic.Line}:{diagnostic.Column}"
            : "proyecto";

        bool sameFile = string.IsNullOrWhiteSpace(diagnostic.SourceFilePath) ||
            string.Equals(
                diagnostic.SourceFilePath,
                _editor.SourceFilePath,
                StringComparison.OrdinalIgnoreCase);

        return sameFile
            ? position
            : $"{Path.GetFileName(diagnostic.SourceFilePath)}:{position}";
    }

    private void ResetActiveItem()
    {
        foreach (IncidentsPaletteItem item in Items)
        {
            item.IsActive = false;
        }

        IncidentsPaletteItem? first = Items.FirstOrDefault();
        if (first is not null)
        {
            first.IsActive = true;
        }
    }

    private void OnEditorDiagnosticsChanged()
    {
        RunOnUiThread(() =>
        {
            if (!IsOpen)
            {
                return;
            }

            UpdateCounts();
            RefreshSections();
        });
    }
}
