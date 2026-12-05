namespace FluentASM_IDE.Models;

/// <summary>
/// Estado persistente de la compilación que muestra el <c>StatusDock</c>.
/// </summary>
public enum BuildState
{
    /// <summary>No se ha compilado el proyecto actual en esta sesión.</summary>
    NotCompiled,

    /// <summary>Hay una compilación en curso.</summary>
    Running,

    /// <summary>La última compilación escribió la imagen <c>.x64</c>.</summary>
    Succeeded,

    /// <summary>La última compilación terminó con errores o con un fallo de escritura.</summary>
    Failed
}
