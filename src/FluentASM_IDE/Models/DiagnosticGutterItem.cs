using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.Models;

/// <summary>
/// Fila del gutter de diagnósticos. Hay una por línea del documento: las
/// líneas sin incidencias no muestran ningún icono.
/// <para>
/// La prioridad es <c>Error > Warning</c>: si una línea tiene más de una
/// incidencia, solo se dibuja la de mayor severidad.
/// </para>
/// </summary>
public sealed partial class DiagnosticGutterItem : ObservableObject
{
    /// <summary>Línea base 1 del documento.</summary>
    [ObservableProperty]
    public partial int Line { get; set; }

    /// <summary>
    /// Icono vectorial de la incidencia. Permanece vacío cuando la línea no
    /// tiene incidencias.
    /// </summary>
    [ObservableProperty]
    public partial FluentIconKind Icon { get; set; } = FluentIconKind.None;

    /// <summary>Color hexadecimal del icono.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconBrush))]
    public partial string ColorHex { get; set; } = string.Empty;

    /// <summary>
    /// Descripción de la incidencia: línea, severidad, código y resumen. Es
    /// el texto que se muestra como aviso emergente y como nombre accesible.
    /// </summary>
    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    /// <summary>Indica que la línea tiene una incidencia.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconVisibility))]
    public partial bool HasDiagnostic { get; set; }

    /// <summary>Altura de la fila, en DIP.</summary>
    [ObservableProperty]
    public partial double RowHeight { get; set; }

    /// <summary>
    /// Altura del bloque que ocupa la fila en el carril, en DIP. Incluye la
    /// línea de la incidencia y las líneas sin incidencias que la separan de
    /// la siguiente, de modo que el alto total del carril coincide con el del
    /// documento.
    /// </summary>
    [ObservableProperty]
    public partial double BlockHeight { get; set; }

    /// <summary>Tamaño del icono, en DIP.</summary>
    [ObservableProperty]
    public partial double IconSize { get; set; }

    /// <summary>Visibilidad del icono: solo las filas con incidencia lo muestran.</summary>
    public Visibility IconVisibility => HasDiagnostic ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Pincel del icono.</summary>
    public SolidColorBrush IconBrush => PaletteItemTheme.IconBrush(ColorHex);
}
