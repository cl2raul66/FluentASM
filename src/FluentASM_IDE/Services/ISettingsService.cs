using FluentASM_IDE.Models;

namespace FluentASM_IDE.Services;

/// <summary>
/// Persiste y recupera las preferencias de aplicación del IDE.
/// </summary>
/// <remarks>
/// El alcance es deliberadamente mínimo: se guarda la última carpeta abierta
/// para inicializar el selector de carpetas y la vista del dock de estado. No
/// se reabren proyectos automáticamente al iniciar.
/// </remarks>
public interface ISettingsService
{
    /// <summary>
    /// Vista del dock de estado elegida por el usuario. Es <see cref="StatusDockViewMode.Normal"/>
    /// cuando no hay ninguna guardada o no se pudo leer.
    /// </summary>
    StatusDockViewMode StatusDockViewMode { get; }

    /// <summary>
    /// Guarda la vista del dock de estado para restaurarla en el próximo
    /// arranque.
    /// </summary>
    /// <param name="mode">Vista Normal o Compacta.</param>
    void SaveStatusDockViewMode(StatusDockViewMode mode);

    /// <summary>
    /// Última carpeta abierta por el usuario, o <c>null</c> si no hay ninguna
    /// guardada o no se pudo leer.
    /// </summary>
    string? LastOpenedFolder { get; }

    /// <summary>
    /// Devuelve la carpeta inicial del selector: la última abierta si todavía
    /// existe en disco; en su defecto, la carpeta Documentos del usuario.
    /// </summary>
    string GetInitialFolder();

    /// <summary>
    /// Guarda la carpeta del proyecto abierto más recientemente.
    /// </summary>
    /// <param name="folderPath">Ruta absoluta de la carpeta abierta.</param>
    void SaveLastOpenedFolder(string folderPath);
}
