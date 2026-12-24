namespace FluentASM.Lsp.Protocol;

/// <summary>
/// Capacidades que el servidor de lenguaje declara al cliente (IDE/LSP host).
/// Los caracteres de disparo son sintaxis del lenguaje, no listas locales de UI.
/// </summary>
/// <param name="CompletionTriggerCharacters">Caracteres que pueden iniciar el completado automático.</param>
public sealed record LanguageCapabilities(
    IReadOnlyList<char> CompletionTriggerCharacters);
