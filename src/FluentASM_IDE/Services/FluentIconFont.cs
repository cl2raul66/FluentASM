using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.Services;

/// <summary>
/// Resuelve la familia tipográfica de los iconos de Fluent System Icons.
/// <para>
/// La fuente se empaqueta con licencia MIT. En una aplicación empaquetada
/// (MSIX) se referencia con el esquema <c>ms-appx:///</c>, que apunta al
/// contenido del paquete. En una aplicación desempaquetada
/// (<c>WindowsPackageType=None</c>) ese esquema no existe, así que se usa la
/// ruta real del archivo, que la compilación deja junto al ejecutable.
/// </para>
/// <para>
/// «Segoe Fluent Icons» queda como familia de respaldo: si la fuente MIT no
/// estuviera disponible en tiempo de ejecución, los glifos seguirían
/// dibujándose con la fuente de iconos del sistema.
/// </para>
/// </summary>
public static class FluentIconFont
{
    /// <summary>Nombre del archivo de la fuente empaquetada.</summary>
    public const string FontFileName = "FluentSystemIcons-Regular.ttf";

    /// <summary>Nombre interno de la familia tipográfica.</summary>
    public const string FamilyName = "FluentSystemIcons-Regular";

    /// <summary>Familia de respaldo del sistema.</summary>
    public const string FallbackFamilyName = "Segoe Fluent Icons";

    /// <summary>Clave del recurso XAML con la familia de iconos.</summary>
    public const string ResourceKey = "FluentIconFontFamily";

    /// <summary>Error devuelto por Windows cuando el proceso no tiene identidad de paquete.</summary>
    private const int AppModelErrorNoPackage = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(
        out int packageFullNameLength,
        StringBuilder? packageFullName);

    /// <summary>
    /// Familia efectiva: la fuente empaquetada con «Segoe Fluent Icons» como
    /// respaldo.
    /// </summary>
    public static FontFamily Family { get; private set; } = new(FallbackFamilyName);

    /// <summary>
    /// Indica si la aplicación se está ejecutando con identidad de paquete
    /// (MSIX). En caso contrario la fuente se resuelve por ruta de archivo.
    /// </summary>
    public static bool IsPackaged { get; private set; }

    /// <summary>
    /// Calcula la familia efectiva y la publica en los recursos de la
    /// aplicación. Debe ejecutarse antes de que se cargue el XAML que usa los
    /// iconos.
    /// </summary>
    public static void Register()
    {
        IsPackaged = DetectPackageIdentity();

        string source = IsPackaged
            ? $"ms-appx:///Assets/Fonts/{FontFileName}#{FamilyName}"
            : BuildFileUri();

        Family = new FontFamily($"{source}, {FallbackFamilyName}");

        // El recurso declarado en App.xaml vale para el paquete MSIX; aquí se
        // sustituye por la familia efectiva antes de que se cargue el XAML
        // que la consume.
        if (Application.Current?.Resources is { } resources)
        {
            resources[ResourceKey] = Family;
        }
    }

    /// <summary>
    /// Construye la URI del archivo de la fuente para las aplicaciones
    /// desempaquetadas, donde la fuente vive junto al ejecutable.
    /// </summary>
    private static string BuildFileUri()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", FontFileName);
        return new Uri(path, UriKind.Absolute).AbsoluteUri + "#" + FamilyName;
    }

    /// <summary>
    /// Detecta la identidad de paquete del proceso. Windows devuelve
    /// <c>APPMODEL_ERROR_NO_PACKAGE</c> cuando la aplicación se ejecuta
    /// desempaquetada.
    /// </summary>
    private static bool DetectPackageIdentity()
    {
        try
        {
            var buffer = new StringBuilder(512);
            int result = GetCurrentPackageFullName(out _, buffer);
            return result != AppModelErrorNoPackage;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }
}
