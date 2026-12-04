namespace FluentASM.Projects;

/// <summary>
/// Códigos de diagnóstico propios de la lectura de un archivo
/// <c>.fworkspace</c> (<c>CONTRIBUTING.md</c>, Decisión 0019).
/// </summary>
public static class WorkspaceDiagnosticIds
{
    /// <summary>El archivo <c>.fworkspace</c> no existe o no se puede leer.</summary>
    public const string WorkspaceFileNotFound = "FASM2101";

    /// <summary>Línea mal formada, valor vacío o clave desconocida.</summary>
    public const string WorkspaceSyntaxError = "FASM2102";

    /// <summary>Falta <c>name</c> o no se declara ningún <c>project</c>.</summary>
    public const string WorkspaceFieldMissing = "FASM2103";

    /// <summary>El nombre declarado no coincide con el nombre del archivo.</summary>
    public const string WorkspaceNameMismatch = "FASM2104";

    /// <summary>Ruta de proyecto absoluta, fuera del workspace, fuera de <c>src/</c> o sin <c>.fproj</c>.</summary>
    public const string WorkspaceProjectPathInvalid = "FASM2105";

    /// <summary>El mismo proyecto aparece más de una vez en el workspace.</summary>
    public const string WorkspaceProjectDuplicated = "FASM2106";

    /// <summary>El workspace no declara exactamente una aplicación.</summary>
    public const string WorkspaceApplicationCountInvalid = "FASM2107";

    /// <summary>La aplicación y sus partes no comparten arquitectura.</summary>
    public const string WorkspaceArchitectureMismatch = "FASM2108";

    /// <summary>Un workspace multi-proyecto no declara ninguna parte.</summary>
    public const string WorkspacePartMissing = "FASM2109";
}
