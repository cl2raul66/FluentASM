namespace FluentASM_IDE.Models;

/// <summary>
/// Decisión del usuario ante documentos con cambios pendientes cuando se
/// intenta cerrar el IDE.
/// </summary>
public enum SaveChangesChoice
{
    /// <summary>Guardar todos los documentos sucios y cerrar.</summary>
    SaveAll,

    /// <summary>Cerrar descartando los cambios pendientes.</summary>
    Discard,

    /// <summary>Mantener el IDE abierto y conservar las sesiones.</summary>
    Cancel
}
