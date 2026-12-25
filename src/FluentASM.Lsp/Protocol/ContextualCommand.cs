namespace FluentASM.Lsp.Protocol;

/// <summary>
/// Comando que solo aplica al contexto LSP solicitado (por ejemplo, el símbolo
/// situado bajo el caret), separado de las correcciones rápidas de diagnósticos.
/// </summary>
/// <param name="Name">Identificador estable del comando, como <c>/generate-routine-from-reference</c>.</param>
/// <param name="Title">Texto visible para ejecutar la acción.</param>
/// <param name="Edit">Edición exacta calculada para el snapshot vigente.</param>
/// <param name="SnapshotVersion">Versión sobre la que se calculó la edición.</param>
public sealed record ContextualCommand(
    string Name,
    string Title,
    LspTextEdit Edit,
    int SnapshotVersion);
