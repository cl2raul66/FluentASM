using FluentASM_IDE.Models;

namespace FluentASM_IDE.Services;

/// <summary>
/// Abstrae los diálogos modales del IDE para que los comandos de los
/// ViewModels no dependan de <c>ContentDialog</c> ni del <em>code-behind</em>.
/// </summary>
public interface IDialogService
{
    /// <summary>
    /// Muestra el diálogo de cierre con documentos sin guardar y devuelve la
    /// acción elegida por el usuario.
    /// </summary>
    /// <param name="documentCount">Número real de documentos con cambios pendientes.</param>
    Task<SaveChangesChoice> ShowSaveChangesAsync(int documentCount);

    /// <summary>
    /// Muestra una confirmación modal y devuelve <c>true</c> solo si el
    /// usuario elige el botón principal.
    /// </summary>
    Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmButtonText,
        string cancelButtonText);

    /// <summary>
    /// Muestra un aviso modal de una sola acción. Se usa para informar de que
    /// una activación no puede aplicarse sin cerrar el proyecto actual.
    /// </summary>
    Task ShowMessageAsync(string title, string message);
}
