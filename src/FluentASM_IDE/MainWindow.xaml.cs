using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using FluentASM.Lsp.Diagnostics;
using FluentASM_IDE.Models;
using FluentASM_IDE.Services;
using FluentASM_IDE.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace FluentASM_IDE;

public sealed partial class MainWindow : Window
{
    /// <summary>Nombre del archivo del icono propio del IDE.</summary>
    private const string ApplicationIconFileName = "AppIcon.ico";

    /// <summary>Nombre del archivo del logotipo de la barra de título.</summary>
    private const string ApplicationLogoFileName = "AppTitleBarIcon.png";

    /// <summary>Carpeta de recursos del IDE, relativa al ejecutable.</summary>
    private const string AssetsFolderName = "Assets";

    private readonly WindowGeometryService _geometryService;

    /// <summary>Evita que el cierre confirmado vuelva a abrir el diálogo.</summary>
    private bool _allowClose;

    /// <summary>Evita reentrar en el diálogo mientras ya está abierto.</summary>
    private bool _closePromptOpen;

    public string WindowTitle => MainPageViewModel.WindowTitle;

    /// <summary>
    /// Logotipo de la aplicación, mostrado en la barra de título.
    /// </summary>
    public BitmapImage AppLogoSource { get; } = CreateApplicationLogo();

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        if (Content is FrameworkElement fe)
        {
            fe.ActualThemeChanged += (s, e) => UpdateTitleBarTheme(s.ActualTheme);
            UpdateTitleBarTheme(fe.ActualTheme);
        }

        ApplyApplicationIcon();

        AppWindow.Title = MainPageViewModel.WindowTitle;

        // Colocar la ventana antes de mostrarla evita el parpadeo inicial.
        _geometryService = new WindowGeometryService(
            this,
            App.Services.GetRequiredService<IncidentRecorder>());
        _geometryService.ApplyStartupPlacement();
        Closed += (_, _) => _geometryService.Dispose();

        AppWindow.Closing += OnAppWindowClosing;

        RootFrame.Navigate(typeof(MainPage));
    }

    /// <summary>
    /// Intercepta el cierre para no perder documentos inactivos sucios del
    /// workspace. El diálogo ofrece Guardar todo, No guardar y Cancelar; si el
    /// guardado falla, la ventana permanece abierta.
    /// </summary>
    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose)
        {
            return;
        }

        MainPage? page = RootFrame.Content as MainPage;
        int unsavedCount = page?.ViewModel.UnsavedDocumentCount ?? 0;
        if (unsavedCount == 0)
        {
            return;
        }

        // El cierre se decide después del diálogo: se cancela este intento y,
        // si procede, se solicita uno nuevo con _allowClose ya activo.
        args.Cancel = true;
        if (_closePromptOpen)
        {
            return;
        }

        _closePromptOpen = true;
        try
        {
            IDialogService dialogs = App.Services.GetRequiredService<IDialogService>();
            SaveChangesChoice choice = await dialogs.ShowSaveChangesAsync(unsavedCount);
            if (choice == SaveChangesChoice.Cancel)
            {
                return;
            }

            if (choice == SaveChangesChoice.SaveAll
                && page?.ViewModel.SaveAllForClose() != true)
            {
                return;
            }

            _allowClose = true;
            Close();
        }
        finally
        {
            _closePromptOpen = false;
        }
    }

    /// <summary>
    /// Carga el logotipo de la barra de título.
    /// <para>
    /// La URI «ms-appx:///» solo vale dentro de un paquete: en las
    /// publicaciones desempaquetadas el archivo vive junto al ejecutable y se
    /// carga por su ruta real. Si no se encuentra en ninguno de los dos
    /// sitios, la barra de título se queda sin imagen en lugar de impedir el
    /// arranque.
    /// </para>
    /// </summary>
    /// <returns>La imagen del logotipo, lista para enlazar.</returns>
    private static BitmapImage CreateApplicationLogo()
    {
        var image = new BitmapImage();

        try
        {
            string localPath = Path.Combine(AppContext.BaseDirectory, AssetsFolderName, ApplicationLogoFileName);
            image.UriSource = File.Exists(localPath)
                ? new Uri(localPath, UriKind.Absolute)
                : new Uri($"ms-appx:///{AssetsFolderName}/{ApplicationLogoFileName}", UriKind.Absolute);
        }
        catch (Exception exception)
        {
            Trace.WriteLine($"No se pudo cargar el logotipo de la barra de título: {exception.Message}");
        }

        return image;
    }

    /// <summary>
    /// Aplica el icono propio del IDE a la ventana: título, barra de tareas
    /// y lista de aplicaciones.
    /// <para>
    /// <c>AppWindow.SetIcon</c> exige la ruta completa de un archivo «.ico».
    /// En las publicaciones desempaquetadas el icono se copia junto al
    /// ejecutable; en MSIX forma parte del paquete y se resuelve desde él.
    /// </para>
    /// </summary>
    private void ApplyApplicationIcon()
    {
        string localPath = Path.Combine(AppContext.BaseDirectory, AssetsFolderName, ApplicationIconFileName);
        if (File.Exists(localPath))
        {
            SetWindowIcon(localPath);
            return;
        }

        // Empaquetado (MSIX): el icono vive en el paquete, no junto al
        // ejecutable.
        _ = ApplyPackagedApplicationIconAsync();
    }

    /// <summary>
    /// Resuelve el icono propio del IDE desde el paquete MSIX y lo aplica a
    /// la ventana.
    /// </summary>
    private async Task ApplyPackagedApplicationIconAsync()
    {
        try
        {
            StorageFile file = await StorageFile.GetFileFromApplicationUriAsync(
                new Uri($"ms-appx:///{AssetsFolderName}/{ApplicationIconFileName}"));
            SetWindowIcon(file.Path);
        }
        catch (Exception exception)
        {
            Trace.WriteLine($"No se pudo aplicar el icono del paquete: {exception.Message}");
        }
    }

    /// <summary>
    /// Aplica el icono a la ventana. El icono propio es un refuerzo: si
    /// Windows lo rechaza, la ventana conserva el icono por defecto.
    /// </summary>
    /// <param name="path">Ruta completa del archivo «.ico».</param>
    private void SetWindowIcon(string path)
    {
        try
        {
            AppWindow.SetIcon(path);
        }
        catch (Exception exception)
        {
            Trace.WriteLine($"No se pudo aplicar el icono de la ventana: {exception.Message}");
        }
    }

    private void UpdateTitleBarTheme(ElementTheme theme)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;

        var titleBar = AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
        titleBar.ButtonInactiveBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);

        if (theme == ElementTheme.Light)
        {
            titleBar.ButtonForegroundColor = Windows.UI.Color.FromArgb(255, 25, 28, 30);
            titleBar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(20, 0, 0, 0);
            titleBar.ButtonHoverForegroundColor = Windows.UI.Color.FromArgb(255, 0, 0, 0);
            titleBar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(35, 0, 0, 0);
            titleBar.ButtonPressedForegroundColor = Windows.UI.Color.FromArgb(255, 0, 0, 0);
        }
        else
        {
            titleBar.ButtonForegroundColor = Windows.UI.Color.FromArgb(255, 189, 200, 207);
            titleBar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(40, 255, 255, 255);
            titleBar.ButtonHoverForegroundColor = Windows.UI.Color.FromArgb(255, 229, 226, 225);
            titleBar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(60, 255, 255, 255);
            titleBar.ButtonPressedForegroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255);
        }
    }
}
