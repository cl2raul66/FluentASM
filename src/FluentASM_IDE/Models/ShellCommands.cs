namespace FluentASM_IDE.Models;

/// <summary>
/// Catálogo de comandos globales que el componente de editor puede solicitar al
/// <em>shell</em>. Los comandos que coinciden con el catálogo de la paleta de
/// comandos se resuelven a través de ella; el resto se resuelve directamente en
/// el shell.
/// <para>
/// Los nombres de los comandos están en inglés; la descripción visible de cada
/// uno va en español.
/// </para>
/// </summary>
public static class ShellCommands
{
    /// <summary>Abre una carpeta de proyecto o un archivo (Ctrl+O).</summary>
    public const string Open = "/open";

    /// <summary>Guarda el archivo fuente actual (Ctrl+S).</summary>
    public const string Save = "/save";

    /// <summary>Ejecuta el documento (F5).</summary>
    public const string Run = "/run";

    /// <summary>Compila el documento (Ctrl+B).</summary>
    public const string Build = "/build";

    /// <summary>Muestra el outline de símbolos (Ctrl+Shift+O).</summary>
    public const string Symbols = "/symbols";

    /// <summary>Genera la rutina faltante referenciada bajo el cursor.</summary>
    public const string GenerateRoutineFromReference = "/generate-routine-from-reference";

    /// <summary>Comenta o descomenta la línea o selección actual.</summary>
    public const string ToggleComment = "/toggle-comment";
}
