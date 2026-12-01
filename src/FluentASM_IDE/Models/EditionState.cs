namespace FluentASM_IDE.Models;

/// <summary>
/// Estado de edición del documento activo que muestra el <c>StatusDock</c>.
/// </summary>
public enum EditionState
{
    /// <summary>El documento no tiene cambios pendientes de guardar.</summary>
    Clean,

    /// <summary>El documento tiene cambios pendientes de guardar.</summary>
    Dirty
}
