namespace FluentASM.Projects;

/// <summary>
/// Códigos de diagnóstico propios de la creación de proyectos y workspaces
/// (<c>CONTRIBUTING.md</c>, Decisión 0035).
/// </summary>
/// <remarks>
/// El rango <c>FASM20xx</c> describe un <c>.fproj</c> y el <c>FASM21xx</c> un
/// <c>.fworkspace</c>; la creación ocupa un rango propio para no confundir un
/// archivo mal escrito con una orden mal pedida.
/// </remarks>
public static class ScaffoldDiagnosticIds
{
    /// <summary>Nombre de proyecto, parte, aplicación, workspace o entrada inválido.</summary>
    public const string InvalidName = "FASM2201";

    /// <summary>El destino ya existe y no se sobrescribe.</summary>
    public const string TargetExists = "FASM2202";

    /// <summary>El mismo nombre aparece como aplicación y parte, o repetido entre partes.</summary>
    public const string DuplicateName = "FASM2203";

    /// <summary>Un workspace multi-proyecto no declara ninguna parte.</summary>
    public const string PartMissing = "FASM2204";

    /// <summary>La arquitectura pedida no está soportada.</summary>
    public const string ArchitectureUnsupported = "FASM2205";

    /// <summary>No se pudo escribir uno de los archivos del proyecto.</summary>
    public const string WriteFailed = "FASM2206";
}
