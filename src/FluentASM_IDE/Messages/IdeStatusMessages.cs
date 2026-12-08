namespace FluentASM_IDE.Messages;

/// <summary>
/// Mensajes de estado compartidos por el shell y las paletas. Se mantienen en
/// un único lugar para que el mismo estado se comunique siempre con el mismo
/// texto.
/// </summary>
public static class IdeStatusMessages
{
    /// <summary>No hay un documento activo en el editor.</summary>
    public const string NoActiveDocument = "No hay documento activo.";

    /// <summary>El documento activo no tiene errores ni advertencias.</summary>
    public const string NoActiveIncidents = "No hay incidencias en el documento activo.";
}
