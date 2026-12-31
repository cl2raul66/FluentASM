namespace FluentASM.Lsp.Protocol;

/// <summary>
/// Documentación estructurada de una clave canónica de <c>fdoc.json</c>.
/// Los campos vacíos son <c>null</c> o listas vacías: el cliente omite la
/// sección correspondiente sin textos de relleno (Decisión 0033).
/// Las etiquetas de sección viajan localizadas desde el LSP, de modo que la
/// IDE no contiene textos del lenguaje ni interpreta Markdown.
/// </summary>
public sealed record FdocCard(
    string Key,
    string Category,
    string Summary,
    string? Physics = null,
    string? Syntax = null,
    IReadOnlyList<string>? Examples = null,
    IReadOnlyList<string>? SeeAlso = null,
    string? PhysicsLabel = null,
    string? SyntaxLabel = null,
    string? ExamplesLabel = null,
    string? SeeAlsoLabel = null,
    LspIconVisual? Visual = null);
