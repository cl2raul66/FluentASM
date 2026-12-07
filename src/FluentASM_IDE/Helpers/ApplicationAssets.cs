using System;
using System.Diagnostics;
using System.IO;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FluentASM_IDE.Helpers;

/// <summary>
/// Carga los recursos visuales propios de la aplicación que no dependen del
/// tema ni del estado del IDE.
/// </summary>
internal static class ApplicationAssets
{
    private const string AssetsFolderName = "Assets";
    private const string LogoFileName = "AppTitleBarIcon.png";

    /// <summary>
    /// Carga el logotipo de la aplicación para la barra de título y la
    /// bienvenida.
    /// <para>
    /// La URI «ms-appx:///» solo vale dentro de un paquete: en las
    /// publicaciones desempaquetadas el archivo vive junto al ejecutable y se
    /// carga por su ruta real. Si no se encuentra en ninguno de los dos
    /// sitios, la imagen queda vacía en lugar de impedir el arranque.
    /// </para>
    /// </summary>
    public static BitmapImage CreateTitleBarLogo()
    {
        var image = new BitmapImage();

        try
        {
            string localPath = Path.Combine(AppContext.BaseDirectory, AssetsFolderName, LogoFileName);
            image.UriSource = File.Exists(localPath)
                ? new Uri(localPath, UriKind.Absolute)
                : new Uri($"ms-appx:///{AssetsFolderName}/{LogoFileName}", UriKind.Absolute);
        }
        catch (Exception exception)
        {
            Trace.WriteLine($"No se pudo cargar el logotipo de la aplicación: {exception.Message}");
        }

        return image;
    }
}
