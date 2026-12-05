namespace FluentASM_IDE.Models;

/// <summary>
/// Origen de un diagnóstico visible en el editor.
/// </summary>
public enum DiagnosticOrigin
{
    /// <summary>Diagnóstico del análisis en vivo del servicio de lenguaje.</summary>
    LanguageService,

    /// <summary>Diagnóstico de la última compilación aplicable.</summary>
    Build,

    /// <summary>El mismo diagnóstico aparece en el LSP y en el build.</summary>
    Both
}
