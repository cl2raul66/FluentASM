namespace FluentASM_IDE.Models;

/// <summary>
/// Resultado final de una compilación solicitada desde el IDE.
/// </summary>
public enum BuildOutcome
{
    /// <summary>La imagen <c>.x64</c> se generó y se escribió correctamente.</summary>
    Succeeded,

    /// <summary>El proyecto o el compilador emitieron errores; no se escribió imagen.</summary>
    FailedDiagnostics,

    /// <summary>La compilación fue correcta pero la escritura de la imagen falló.</summary>
    FailedInfrastructure
}
