namespace FluentASM_IDE.Models;

/// <summary>
/// Iconos vectoriales disponibles en el IDE. Cada valor tiene un trazo oficial
/// asociado en <see cref="FluentIcon"/>.
/// </summary>
public enum FluentIconKind
{
    /// <summary>Sin icono.</summary>
    None,

    /// <summary>Error genérico: círculo con exclamación.</summary>
    Error,

    /// <summary>Advertencia: triángulo con exclamación.</summary>
    Warning,

    /// <summary>Información.</summary>
    Info,

    /// <summary>Formato de texto.</summary>
    TextFormat,

    /// <summary>Densidad de texto: activar la vista compacta.</summary>
    TextDensity,

    /// <summary>Descripción de texto: activar la vista normal.</summary>
    TextDescription,

    /// <summary>Código fuente.</summary>
    Code,

    /// <summary>Carpeta abierta: acción «abrir».</summary>
    FolderOpen,

    /// <summary>Carpeta con documento: proyecto o workspace limpio.</summary>
    FolderDocument,

    /// <summary>Asterisco: proyecto, workspace o entrada con cambios pendientes.</summary>
    Asterisk,

    /// <summary>Guardar.</summary>
    Save,

    /// <summary>Ejecutar.</summary>
    Play,

    /// <summary>Documento sin cambios.</summary>
    Document,

    /// <summary>Documento con cambios pendientes.</summary>
    DocumentEdit,

    /// <summary>Lista con viñetas: esquema o estructura.</summary>
    Outline,

    /// <summary>Símbolos del documento.</summary>
    Symbols,

    /// <summary>Clave: palabra clave del lenguaje.</summary>
    Keyword,

    /// <summary>Referencia a otro símbolo.</summary>
    Reference,

    /// <summary>Variable entre llaves.</summary>
    Variable,

    /// <summary>Campo de texto.</summary>
    Field,

    /// <summary>Sincronización: revalidar el documento.</summary>
    Sync,

    /// <summary>Registro de sucesos.</summary>
    Timeline,

    /// <summary>Banderas de condición.</summary>
    Flag,

    /// <summary>Control de flujo estructurado.</summary>
    Branch,

    /// <summary>Declaración de datos.</summary>
    Database,

    /// <summary>Registro unificado de propósito general.</summary>
    Register,

    /// <summary>Compilación correcta.</summary>
    CheckmarkCircle,

    /// <summary>Puerto de E/S: categoría de puertos.</summary>
    Plug,

    /// <summary>Flujo estructurado: categoría de flujo.</summary>
    Flow,

    /// <summary>Símbolo numérico: categoría de magnitudes.</summary>
    NumberSymbol,

    /// <summary>Engranaje: categoría de directivas.</summary>
    Settings,

    /// <summary>Prohibido: categoría de nombres legacy.</summary>
    Blocked,
}
