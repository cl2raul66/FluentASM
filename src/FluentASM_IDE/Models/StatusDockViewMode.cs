namespace FluentASM_IDE.Models;

/// <summary>
/// Vista de presentación del dock de estado inferior.
/// <para>
/// La vista <see cref="Normal"/> muestra icono y texto; la vista
/// <see cref="Compact"/> conserva los iconos, los contadores y los datos de
/// sesión, y deja el detalle textual en los ToolTips.
/// </para>
/// </summary>
public enum StatusDockViewMode
{
    /// <summary>Icono y texto; vista de aprendizaje y predeterminada.</summary>
    Normal,

    /// <summary>Solo iconos; el detalle se consulta en el ToolTip.</summary>
    Compact
}
