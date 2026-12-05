using FluentASM_IDE.Models;
using FluentASM_IDE.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.Controls;

/// <summary>
/// Icono vectorial del IDE.
/// <para>
/// Deriva de <see cref="PathIcon"/> para heredar el color
/// (<c>Foreground</c>) y el comportamiento de los iconos de WinUI. La
/// geometría se construye por instancia porque WinUI 3 no admite que dos
/// elementos compartan la misma instancia de <see cref="Geometry"/>.
/// </para>
/// <para>
/// El trazo oficial se escala al tamaño indicado, de modo que el icono
/// ocupa exactamente el mismo sitio tanto en MSIX como en las publicaciones
/// desempaquetadas.
/// </para>
/// </summary>
public sealed class FluentIconView : PathIcon
{
    /// <summary>Lado por defecto del icono, en DIP.</summary>
    private const double DefaultSize = 16d;

    /// <summary>Identificador del icono dibujado.</summary>
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon),
        typeof(FluentIconKind),
        typeof(FluentIconView),
        new PropertyMetadata(FluentIconKind.None, OnIconChanged));

    /// <summary>Lado del icono, en DIP.</summary>
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size),
        typeof(double),
        typeof(FluentIconView),
        new PropertyMetadata(DefaultSize, OnSizeChanged));

    /// <summary>
    /// Icono dibujado. El trazo procede del catálogo central
    /// <see cref="FluentIcon"/>.
    /// </summary>
    public FluentIconKind Icon
    {
        get => (FluentIconKind)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>
    /// Lado del icono, en DIP. El control ocupa una caja cuadrada de ese
    /// tamaño y dibuja el trazo oficial escalado dentro.
    /// </summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public FluentIconView()
    {
        Width = DefaultSize;
        Height = DefaultSize;
        UpdateGeometry();
    }

    private static bool IsValidSize(double value) => value > 0d;

    private static void OnIconChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        => ((FluentIconView)sender).UpdateGeometry();

    private static void OnSizeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var view = (FluentIconView)sender;
        view.Width = view.Size;
        view.Height = view.Size;
        view.UpdateGeometry();
    }

    /// <summary>
    /// Reconstruye la geometría del icono. Cada elemento recibe la suya: una
    /// geometría compartida solo se dibujaría en el primer elemento que la
    /// usara.
    /// </summary>
    private void UpdateGeometry()
    {
        Data = Icon == FluentIconKind.None
            ? new PathGeometry()
            : FluentIconGeometry.Create(Icon, Size);
    }
}
