using System;
using FluentASM.Lsp.Diagnostics;
using FluentASM_IDE.Helpers;
using FluentASM_IDE.Models;
using FluentASM_IDE.Services;
using FluentASM_IDE.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;
using Windows.UI.Core;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;

namespace FluentASM_IDE;

/// <summary>
/// Página del <em>shell</em>. Coordina los atajos globales, la gestión de
/// proyecto y los paneles externos (dock de estado y paleta de comandos).
/// <para>
/// El documento, el cursor, el resaltado, los adornos y el IntelliSense viven
/// en el componente de edición <see cref="Controls.CodeEditorControl"/>, que
/// es independiente del shell.
/// </para>
/// </summary>
public sealed partial class MainPage : Page
{
    /// <summary>ViewModel del shell.</summary>
    public MainPageViewModel ViewModel { get; } =
        App.Services.GetRequiredService<MainPageViewModel>();

    /// <summary>Logotipo de la aplicación para el estado de bienvenida.</summary>
    public BitmapImage AppLogoSource { get; } = ApplicationAssets.CreateTitleBarLogo();

    private readonly ProjectService _projectService;
    private readonly ProjectResolver _projectResolver;
    private readonly IncidentRecorder _incidentRecorder;
    private readonly ISettingsService _settingsService;
    private readonly IFolderPickerService _folderPickerService;
    private readonly IDialogService _dialogService;

    public MainPage()
    {
        InitializeComponent();

        _projectService = ViewModel.ProjectService;
        _projectResolver = App.Services.GetRequiredService<ProjectResolver>();
        _incidentRecorder = App.Services.GetRequiredService<IncidentRecorder>();
        _settingsService = App.Services.GetRequiredService<ISettingsService>();
        _folderPickerService = App.Services.GetRequiredService<IFolderPickerService>();
        _dialogService = App.Services.GetRequiredService<IDialogService>();

        ViewModel.OpenProjectRequested += OnOpenProjectRequested;
        ViewModel.SaveRequested += OnSaveRequested;
        ViewModel.PaletteOpened += OnPaletteOpened;
        ViewModel.IncidentsPaletteOpened += OnIncidentsPaletteOpened;

        EditorControl.SafeZoneAnchorInversionRequested += OnSafeZoneAnchorInversionRequested;
        IncidentsPaletteControl.CoveredBandChanged += OnIncidentsPaletteBandChanged;

        ActualThemeChanged += OnActualThemeChanged;
        Loaded += MainPage_Loaded;
    }

    #region Startup

    private void MainPage_Loaded(object sender, RoutedEventArgs e)
    {
        bool isDark = ActualTheme is not ElementTheme.Light;
        ViewModel.UpdateTheme(isDark);

        // Procesar argumentos de lanzamiento y activación por archivo.
        ProcessLaunchArguments();

        // Asegurar foco para atajos de teclado de página (Ctrl+O, Ctrl+S, etc.).
        this.Focus(FocusState.Programmatic);
        this.GotFocus += (_, e) =>
        {
            // GotFocus se propaga desde cualquier descendiente. El foco de las
            // paletas, del dock y de su menú pertenece a esos controles: si se
            // devolviera al editor, el menú del selector se cerraría al abrirse.
            if (ViewModel.IsAnyPaletteOpen
                || StatusDockControl.IsProjectMenuOpen
                || IsDescendantOf(e.OriginalSource as DependencyObject, StatusDockControl))
            {
                return;
            }

            // Sin documento no hay editor visible: el foco se queda en la
            // página para que los atajos globales sigan funcionando.
            if (ViewModel.Editor.HasOpenDocument)
            {
                ViewModel.Editor.RequestFocus();
            }
        };
    }

    private void OnActualThemeChanged(FrameworkElement sender, object _)
        => ViewModel.UpdateTheme(sender.ActualTheme != ElementTheme.Light);

    private void ProcessLaunchArguments()
    {
        // Activación por archivo (clic derecho → Abrir con FluentASM).
        if (App.ActivatedFilePath is { } activatedPath)
        {
            if (TryGetExistingPath(activatedPath, out string activatedFullPath))
            {
                OpenProjectOrFolder(activatedFullPath);
            }
            else
            {
                ViewModel.StatusText = $"No se encontró la ruta activada: {activatedPath}";
                ViewModel.ShowWelcomeWithoutProject(
                    $"No se encontró la ruta activada «{activatedPath}».");
            }

            return;
        }

        // Argumentos de línea de comandos. Los flags del sistema y los argumentos
        // que no correspondan a una ruta existente se ignoran sin interrumpir el arranque.
        foreach (var arg in App.LaunchArguments)
        {
            if (!TryGetExistingPath(arg, out string fullPath))
            {
                continue;
            }

            if (Directory.Exists(fullPath))
            {
                OpenProjectOrFolder(fullPath);
                return;
            }

            var extension = Path.GetExtension(fullPath).ToLowerInvariant();
            if (extension == ".fworkspace" || extension == ".fproj" || extension == ".fasm")
            {
                OpenProjectOrFolder(fullPath);
                return;
            }
        }
    }

    #endregion

    #region Project management

    private void OnOpenProjectRequested() => OpenFolderPickerAsync();

    /// <summary>
    /// El estado vacío del dock reutiliza el mismo flujo que <c>Ctrl+O</c> y
    /// <c>/open</c>: no existe un modo de documento suelto.
    /// </summary>
    private void OnStatusDockOpenProjectRequested(object sender, EventArgs e)
        => OpenFolderPickerAsync();

    private void OnSaveRequested() => SaveCurrentFile();

    private async void OpenProjectOrFolder(string path)
    {
        try
        {
            await OpenProjectOrFolderCoreAsync(path);
        }
        catch (Exception ex)
        {
            _incidentRecorder.RecordException(ex, "MainPage.OpenProjectOrFolder", path);
            ViewModel.StatusText = $"No se pudo abrir: {path}";
        }
    }

    private async Task OpenProjectOrFolderCoreAsync(string path)
    {
        // Si hay cambios no guardados, pedir confirmación antes de abrir otro proyecto.
        if (ViewModel.HasUnsavedChanges)
        {
            bool discardChanges = await _dialogService.ConfirmAsync(
                "Cambios sin guardar",
                "Hay cambios sin guardar en el archivo fuente. ¿Descartarlos y abrir otro proyecto?",
                "Descartar",
                "Cancelar");

            if (!discardChanges)
            {
                return;
            }
        }

        if (!TryGetFullPath(path, out string fullPath))
        {
            ViewModel.StatusText = $"Ruta no válida: {path}";
            return;
        }

        if (Directory.Exists(fullPath))
        {
            string? workspaceFile = WorkspaceService.FindWorkspaceFile(fullPath);
            if (workspaceFile is not null)
            {
                OpenWorkspaceFile(workspaceFile);
                return;
            }

            var result = _projectService.OpenFolder(fullPath);
            ApplyProjectOpenResult(result, fullPath);
        }
        else if (File.Exists(fullPath))
        {
            var extension = Path.GetExtension(fullPath).ToLowerInvariant();
            if (extension == ".fworkspace")
            {
                OpenWorkspaceFile(fullPath);
            }
            else if (extension == ".fproj")
            {
                var result = _projectService.OpenFproj(fullPath);
                ApplyProjectOpenResult(result, Path.GetDirectoryName(fullPath));
            }
            else if (extension == ".fasm")
            {
                await OpenSourceWithProjectAsync(fullPath);
            }
            else
            {
                ViewModel.StatusText = $"Tipo de archivo no compatible: {extension}";
            }
        }
        else
        {
            ViewModel.StatusText = $"No se encontró la ruta: {fullPath}";
        }
    }

    private void ApplyProjectOpenResult(ProjectOpenResult result, string? openedFolder)
    {
        if (!result.Success
            || result.SourcePath is null
            || result.Project?.ProjectFilePath is null)
        {
            string error = result.Error ?? "El proyecto no declara una fuente abrible.";
            ViewModel.StatusText = $"Error al abrir: {error}";

            // El estado vacío solo se actualiza si no hay nada abierto: un
            // fallo al abrir otro proyecto no debe borrar el actual.
            if (!ViewModel.IsProjectOpen && !ViewModel.IsWorkspaceOpen)
            {
                ViewModel.ShowWelcomeWithoutProject(error);
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(openedFolder))
        {
            _settingsService.SaveLastOpenedFolder(openedFolder);
        }

        ViewModel.OpenProject(result.SourcePath, result.Project.ProjectFilePath);
        FocusEditorOrPage();
    }

    /// <summary>
    /// Resuelve el proyecto (y, si procede, el workspace) al que pertenece un
    /// <c>.fasm</c> y lo abre activando esa fuente concreta. Un archivo suelto
    /// sin proyecto no se abre: el IDE trabaja con proyectos.
    /// </summary>
    private async Task OpenSourceWithProjectAsync(string sourcePath)
    {
        SourceProjectResolution resolution = _projectResolver.Resolve(sourcePath);
        if (!resolution.Success)
        {
            await ReportUnresolvedSourceAsync(resolution);
            return;
        }

        if (resolution.Kind is SourceProjectKind.Workspace
            && resolution.WorkspaceFilePath is { } workspacePath)
        {
            OpenWorkspaceFile(workspacePath, resolution.SourceFilePath);
            return;
        }

        if (resolution.ProjectFilePath is { } projectPath)
        {
            ProjectOpenResult result = _projectService.OpenFproj(projectPath, resolution.SourceFilePath);
            ApplyProjectOpenResult(result, Path.GetDirectoryName(projectPath));
            return;
        }

        await ReportUnresolvedSourceAsync(SourceProjectResolution.None(
            sourcePath,
            $"No se pudo resolver el proyecto de «{Path.GetFileName(sourcePath)}»."));
    }

    private async Task ReportUnresolvedSourceAsync(SourceProjectResolution resolution)
    {
        string message = resolution.Error
            ?? "No se pudo abrir el archivo fuente porque no pertenece a un proyecto.";

        ViewModel.StatusText = message;

        if (ViewModel.IsProjectOpen || ViewModel.IsWorkspaceOpen)
        {
            await _dialogService.ShowMessageAsync("Abrir archivo fuente", message);
            return;
        }

        ViewModel.ShowWelcomeWithoutProject(message);
    }

    private void OpenWorkspaceFile(string workspaceFilePath, string? initialSourcePath = null)
    {
        if (!ViewModel.OpenWorkspace(workspaceFilePath, initialSourcePath))
        {
            if (!ViewModel.IsProjectOpen && !ViewModel.IsWorkspaceOpen)
            {
                ViewModel.ShowWelcomeWithoutProject(ViewModel.StatusText);
            }

            return;
        }

        string? folder = Path.GetDirectoryName(workspaceFilePath);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            _settingsService.SaveLastOpenedFolder(folder);
        }

        FocusEditorOrPage();
    }

    private async void OpenFolderPickerAsync()
    {
        try
        {
            if (ViewModel.HasUnsavedChanges)
            {
                bool discardChanges = await _dialogService.ConfirmAsync(
                    "Cambios sin guardar",
                    "Hay cambios sin guardar en el archivo fuente. ¿Descartarlos y abrir otro proyecto?",
                    "Descartar",
                    "Cancelar");

                if (!discardChanges)
                {
                    return;
                }
            }

            // Selector nativo Win32 a través del servicio: funciona con
            // identidad de paquete (MSIX) y en despliegues unpackaged o
            // elevados, donde Windows.Storage.Pickers.FolderPicker falla.
            string? folderPath = _folderPickerService.PickFolder(
                _settingsService.GetInitialFolder(),
                "Abrir carpeta de proyecto");

            if (!string.IsNullOrEmpty(folderPath))
            {
                OpenProjectOrFolder(folderPath);
            }
        }
        catch (Exception ex)
        {
            _incidentRecorder.RecordException(ex, "MainPage.OpenFolderPickerAsync");
            ViewModel.StatusText = "No se pudo abrir el selector de carpetas.";
        }
    }

    private void SaveCurrentFile()
    {
        if (ViewModel.CommandPalette.TryGetUnavailableMessage(
                ShellCommands.Save, out string? unavailable))
        {
            ViewModel.StatusText = unavailable!;
            return;
        }

        ViewModel.SaveSource();
    }

    #endregion

    #region Shell panels and global shortcuts

    /// <summary>
    /// El dock de estado solicita formatear: la acción necesita el editor y,
    /// al terminar, el foco vuelve a él.
    /// </summary>
    private void OnStatusDockFormatRequested(object sender, EventArgs e)
    {
        if (!ViewModel.Editor.HasOpenDocument)
        {
            return;
        }

        ViewModel.Editor.RequestFormat();
        ViewModel.Editor.RequestFocus();
    }

    /// <summary>
    /// La parte principal del selector avanza al siguiente proyecto; la flecha
    /// sigue abriendo la lista para elegir proyecto o fuente directamente.
    /// </summary>
    private void OnStatusDockNextProjectRequested(object sender, EventArgs e)
    {
        if (!ViewModel.IsWorkspaceOpen)
        {
            return;
        }

        ViewModel.CycleWorkspaceProject(1);
        FocusEditorOrPage();
    }

    /// <summary>
    /// Al cerrarse la paleta el foco vuelve al editor, con independencia de
    /// cómo se haya cerrado (Escape, clic en el backdrop, badge o comando).
    /// </summary>
    private void OnPaletteClosed(object sender, EventArgs e)
    {
        ViewModel.CloseCommandPalette();
        FocusEditorOrPage();
    }

    /// <summary>
    /// Al cerrarse la paleta de incidencias el foco vuelve al editor y la
    /// banda reservada se libera.
    /// </summary>
    private void OnIncidentsPaletteClosed(object sender, EventArgs e)
    {
        ViewModel.CloseIncidentsPalette();
        ApplyIncidentsPaletteBand();
        FocusEditorOrPage();
    }

    private void OnPaletteOpened() => CommandPaletteControl.FocusInput();

    private void OnIncidentsPaletteOpened()
    {
        ApplyIncidentsPaletteBand();
        IncidentsPaletteControl.FocusInput();
    }

    /// <summary>
    /// La banda que cubre la caja flotante de la paleta de incidencias se
    /// reserva en el editor: las líneas inspeccionadas nunca deben quedar
    /// debajo.
    /// </summary>
    private void ApplyIncidentsPaletteBand()
    {
        EditorControl.ReservedTopHeight = IncidentsPaletteControl.CoveredTopHeight;
        EditorControl.ReservedBottomHeight = IncidentsPaletteControl.CoveredBottomHeight;
    }

    private void OnIncidentsPaletteBandChanged(object? sender, EventArgs e)
        => ApplyIncidentsPaletteBand();

    /// <summary>
    /// El editor no ha podido colocar la línea inspeccionada en la zona
    /// segura: la paleta de incidencias invierte su anclaje (de arriba abajo o
    /// al revés) y la línea se revela de nuevo con la banda nueva.
    /// </summary>
    private void OnSafeZoneAnchorInversionRequested(DiagnosticItem diagnostic)
    {
        if (!IncidentsPaletteControl.InvertAnchor())
        {
            return;
        }

        ApplyIncidentsPaletteBand();

        DispatcherQueue? queue = DispatcherQueue;
        if (queue is null)
        {
            EditorControl.RevealDiagnostic(diagnostic);
            return;
        }

        queue.TryEnqueue(() => EditorControl.RevealDiagnostic(diagnostic));
    }

    /// <summary>
    /// Atiende los atajos que deben ganar al control con foco. <c>Ctrl+B</c>
    /// se intercepta aquí porque el <see cref="RichEditBox"/> lo consume como
    /// negrita antes de que llegue al <c>KeyDown</c> burbujeante de la página.
    /// </summary>
    private void OnPagePreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Solo se suprime la auto-repetición de acciones que lanzan procesos o
        // navegan. Las paletas son idempotentes y su atajo debe seguir siendo
        // fiable aunque el control con foco cambie el estado de la tecla.
        if (e.KeyStatus.WasKeyDown
            && (e.Key == VirtualKey.F5 || e.Key == VirtualKey.B || e.Key == VirtualKey.Tab))
        {
            return;
        }

        // F5 se centraliza aquí para que funcione con el foco dentro o fuera
        // del editor y para que la auto-repetición no abra varias consolas.
        if (e.Key == VirtualKey.F5)
        {
            e.Handled = true;

            if (!ViewModel.IsAnyPaletteOpen)
            {
                _ = ViewModel.RunProjectAsync();
            }

            return;
        }

        bool isCtrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) &
                       CoreVirtualKeyStates.Down) != 0;
        if (!isCtrl)
        {
            return;
        }

        bool isShift = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) &
                        CoreVirtualKeyStates.Down) != 0;

        // Ctrl+Tab / Ctrl+Shift+Tab recorren los proyectos del workspace con
        // wrap. En modo proyecto simple no hay nada que recorrer.
        if (e.Key == VirtualKey.Tab && ViewModel.IsWorkspaceOpen && !ViewModel.IsAnyPaletteOpen)
        {
            e.Handled = true;
            ViewModel.CycleWorkspaceProject(isShift ? -1 : 1);
            return;
        }

        if (e.Key == VirtualKey.B)
        {
            e.Handled = true;

            if (!ViewModel.IsAnyPaletteOpen)
            {
                _ = ViewModel.BuildProjectAsync();
            }

            return;
        }

        // Ctrl+. abre la paleta de incidencias (errores y advertencias).
        if (e.Key == VirtualKey.Decimal || (int)e.Key == 190)
        {
            e.Handled = true;
            ViewModel.OpenIncidentsPalette();
            return;
        }

        // Ctrl+/ abre la paleta de comandos y ayuda. Se acepta OEM_2 y, en
        // teclados donde «/» exige Mayús (por ejemplo el español, Shift+7),
        // esa combinación.
        if (IsCommandPaletteShortcut(e, isShift))
        {
            e.Handled = true;
            ViewModel.OpenCommandPalette();
        }
    }

    private void OnPageKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool isCtrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) &
                       CoreVirtualKeyStates.Down) != 0;
        bool isShift = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) &
                        CoreVirtualKeyStates.Down) != 0;

        if (e.Key == VirtualKey.Escape)
        {
            if (ViewModel.IsCommandPaletteOpen)
            {
                ViewModel.CloseCommandPalette();
                e.Handled = true;
            }
            else if (ViewModel.IncidentsPalette.IsOpen)
            {
                ViewModel.CloseIncidentsPalette();
                e.Handled = true;
            }
        }
        else if (isCtrl && IsCommandPaletteShortcut(e, isShift))
        {
            // Respaldo para controles que no propagan PreviewKeyDown: el
            // atajo de la paleta nunca depende del foco del editor.
            ViewModel.OpenCommandPalette();
            e.Handled = true;
        }
        else if (isCtrl && e.Key == VirtualKey.O)
        {
            OpenFolderPickerAsync();
            e.Handled = true;
        }
        else if (isCtrl && e.Key == VirtualKey.S)
        {
            SaveCurrentFile();
            e.Handled = true;
        }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Devuelve el foco a la superficie que está visible: al editor cuando hay
    /// documento y a la página cuando no lo hay. Pedir foco a un editor
    /// colapsado dejaría los atajos globales sin destinatario. La entrega se
    /// aplaza un ciclo para que una visibilidad recién cambiada ya esté
    /// aplicada en el árbol visual.
    /// </summary>
    private void FocusEditorOrPage()
    {
        DispatcherQueue? queue = DispatcherQueue;
        if (queue is null)
        {
            ApplyFocus();
            return;
        }

        queue.TryEnqueue(ApplyFocus);
    }

    private void ApplyFocus()
    {
        if (ViewModel.Editor.HasOpenDocument)
        {
            ViewModel.Editor.RequestFocus();
            return;
        }

        Focus(FocusState.Programmatic);
    }

    private static bool IsCommandPaletteShortcut(KeyRoutedEventArgs e, bool isShift) =>
        e.Key == VirtualKey.Divide
        || (int)e.Key == 191
        || (isShift && e.Key == VirtualKey.Number7);

    private static bool IsDescendantOf(DependencyObject? element, DependencyObject ancestor)
    {
        while (element is not null)
        {
            if (ReferenceEquals(element, ancestor))
            {
                return true;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return false;
    }

    private static bool TryGetExistingPath(string? argument, out string fullPath)
    {
        if (!TryGetFullPath(argument, out fullPath))
        {
            return false;
        }

        return Directory.Exists(fullPath) || File.Exists(fullPath);
    }

    private static bool TryGetFullPath(string? argument, out string fullPath)
    {
        fullPath = string.Empty;
        string candidate = (argument ?? string.Empty).Trim().Trim('"');
        if (candidate.Length == 0)
        {
            return false;
        }

        try
        {
            fullPath = Path.GetFullPath(candidate);
            return true;
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or NotSupportedException
            or IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException)
        {
            fullPath = string.Empty;
            return false;
        }
    }

    #endregion
}
