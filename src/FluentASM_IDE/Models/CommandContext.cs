namespace FluentASM_IDE.Models;

/// <summary>
/// Contexto mínimo que necesita un comando de la paleta para poder ejecutarse.
/// </summary>
public enum CommandContext
{
    /// <summary>No necesita proyecto ni documento.</summary>
    Always,

    /// <summary>Necesita un documento activo en el editor.</summary>
    Document,

    /// <summary>Necesita un proyecto o workspace abierto.</summary>
    Project
}
