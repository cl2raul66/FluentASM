using FluentASM_IDE.Helpers;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.Models;

/// <summary>
/// Recurso visual compartido por los elementos de las paletas (comandos e
/// incidencias). Todos los pinceles se resuelven desde los recursos de tema de
/// <c>App.xaml</c>, de modo que sigan el tema activo de Windows.
/// </summary>
internal static class PaletteItemTheme
{
    /// <summary>Fondo de la fila activa.</summary>
    public static SolidColorBrush ItemBackground(bool isActive) =>
        isActive ? ThemeResources.Brush("PaletteActiveItemBrush") : ThemeResources.Brush("TransparentBrush");

    /// <summary>
    /// Color de la etiqueta de una sección (pestaña). La activa usa el color
    /// de acento de la aplicación; la inerte, el color de superficie atenuado.
    /// </summary>
    public static SolidColorBrush TabForeground(bool isActive) =>
        ThemeResources.Brush(isActive ? "PaletteActiveTabBrush" : "PaletteInactiveTabBrush");

    /// <summary>Pincel de un recurso de color del tema.</summary>
    public static SolidColorBrush IconBrush(string resourceKey) =>
        ThemeResources.Brush(resourceKey);
}
