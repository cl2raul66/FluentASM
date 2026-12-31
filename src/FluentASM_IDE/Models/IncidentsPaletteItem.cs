using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.Models;

/// <summary>
/// Fila de la paleta de incidencias: un error o una advertencia del documento
/// activo con su ubicación y, si existe, su corrección rápida.
/// </summary>
public sealed partial class IncidentsPaletteItem : ObservableObject
{
    /// <summary>Código del diagnóstico (por ejemplo, «FASM1101»).</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Descripción del diagnóstico.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Ubicación visible: «archivo:línea:columna».</summary>
    public string Location { get; set; } = string.Empty;

    /// <summary>Icono vectorial de la incidencia.</summary>
    public FluentIconKind Icon { get; set; } = FluentIconKind.Error;

    /// <summary>Color hexadecimal del icono.</summary>
    public string IconColorKey { get; set; } = "SeverityErrorBrush";

    /// <summary>Indica si la incidencia es un error.</summary>
    public bool IsError { get; set; }

    /// <summary>
    /// Indica si la incidencia puede abrirse en el documento activo. Las que
    /// pertenecen a otro archivo se muestran, pero no se navegan.
    /// </summary>
    public bool CanNavigate { get; set; } = true;

    /// <summary>
    /// Indica si la incidencia dispone de una corrección rápida aplicable.
    /// </summary>
    public bool HasQuickFix { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ItemBackground))]
    [NotifyPropertyChangedFor(nameof(ActiveIndicatorVisibility))]
    public partial bool IsActive { get; set; }

    public SolidColorBrush ItemBackground => PaletteItemTheme.ItemBackground(IsActive);

    public Visibility ActiveIndicatorVisibility => IsActive ? Visibility.Visible : Visibility.Collapsed;

    public Visibility QuickFixVisibility => HasQuickFix ? Visibility.Visible : Visibility.Collapsed;

    public SolidColorBrush IconBrush => PaletteItemTheme.IconBrush(IconColorKey);

    public void RefreshTheme() => OnPropertyChanged(nameof(ItemBackground));
}
