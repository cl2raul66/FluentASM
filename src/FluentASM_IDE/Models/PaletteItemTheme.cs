using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentASM_IDE.Models;

/// <summary>
/// Recurso visual compartido por los elementos de las paletas (comandos e
/// incidencias). Centraliza los pinceles y el fondo activo para que ambos
/// controles mantengan el mismo estilo sin duplicar código.
/// </summary>
internal static class PaletteItemTheme
{
    private static readonly Dictionary<string, SolidColorBrush> BrushCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SolidColorBrush ActiveItemBrushDark = new(Color.FromArgb(180, 53, 53, 53));
    private static readonly SolidColorBrush ActiveItemBrushLight = new(Color.FromArgb(180, 224, 226, 230));
    private static readonly SolidColorBrush TransparentBrush = new(Color.FromArgb(0, 0, 0, 0));
    private static readonly SolidColorBrush ActiveTabBrushDark = new(Color.FromArgb(255, 96, 205, 255));
    private static readonly SolidColorBrush ActiveTabBrushLight = new(Color.FromArgb(255, 0, 103, 192));
    private static readonly SolidColorBrush InactiveTabBrushDark = new(Color.FromArgb(255, 189, 196, 199));
    private static readonly SolidColorBrush InactiveTabBrushLight = new(Color.FromArgb(255, 74, 79, 87));

    /// <summary>Indica si el tema efectivo es el oscuro.</summary>
    public static bool IsDark { get; set; } = true;

    /// <summary>Fondo de la fila activa.</summary>
    public static SolidColorBrush ItemBackground(bool isActive) =>
        isActive ? (IsDark ? ActiveItemBrushDark : ActiveItemBrushLight) : TransparentBrush;

    /// <summary>
    /// Color de la etiqueta de una sección (pestaña). La activa usa el color
    /// de acento de la aplicación; la inerte, el color de superficie atenuado.
    /// </summary>
    public static SolidColorBrush TabForeground(bool isActive) =>
        isActive
            ? (IsDark ? ActiveTabBrushDark : ActiveTabBrushLight)
            : (IsDark ? InactiveTabBrushDark : InactiveTabBrushLight);

    /// <summary>Pincel del icono a partir de su color hexadecimal.</summary>
    public static SolidColorBrush IconBrush(string iconColorHex)
    {
        if (BrushCache.TryGetValue(iconColorHex, out SolidColorBrush? cached))
        {
            return cached;
        }

        string hex = iconColorHex.TrimStart('#');
        byte a = 255;
        byte r = 96, g = 205, b = 255;
        try
        {
            if (hex.Length == 6)
            {
                r = Convert.ToByte(hex.Substring(0, 2), 16);
                g = Convert.ToByte(hex.Substring(2, 2), 16);
                b = Convert.ToByte(hex.Substring(4, 2), 16);
            }
        }
        catch (FormatException)
        {
        }
        catch (OverflowException)
        {
        }

        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        BrushCache[iconColorHex] = brush;
        return brush;
    }
}
