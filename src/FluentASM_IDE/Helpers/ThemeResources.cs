using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentASM_IDE.Helpers;

/// <summary>
/// Acceso tipado a los recursos de tema definidos en <c>App.xaml</c>.
/// Los <c>ThemeDictionaries</c> de la aplicación se fusionan según el tema
/// activo de Windows, por lo que estos métodos devuelven siempre el color o
/// pincel correspondiente al tema claro/oscuro vigente sin hardcodear valores.
/// </summary>
public static class ThemeResources
{
    /// <summary>Obtiene un <see cref="SolidColorBrush"/> del tema activo.</summary>
    public static SolidColorBrush Brush(string key) =>
        (SolidColorBrush)Application.Current.Resources[key];

    /// <summary>Obtiene un <see cref="Color"/> del tema activo.</summary>
    public static Color Color(string key) =>
        (Color)Application.Current.Resources[key];
}
